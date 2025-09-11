// 4_Executor/PhysicalPlanBuilder.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Executor.Operators;
using CosmosDb.Query.Engine.Optimizer;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class PhysicalPlanBuilder
    {
        public IPhysicalOperator Build(BoundQuery plan)
        {
            IPhysicalOperator p;

            if (plan.From == null)
            {
                p = new DummyScanOperator();
            }
            else
            {
                // =================================================================================
                // THIS BLOCK IS THE NEW, INTELLIGENT PREDICATE PUSHDOWN RULE.
                // IT IS FASTER AND MORE RELIABLE THAN THE OLD FILE.
                // =================================================================================

                // Step 1: Gather all table aliases available in the current query scope.
                var allAliasesInScope = new HashSet<string> { plan.From.Alias };
                foreach (var j in plan.Joins)
                {
                    if (j is BoundStandardJoin sj) allAliasesInScope.Add(sj.DataSource.Alias);
                    if (j is BoundArrayJoin aj) allAliasesInScope.Add(aj.IteratorAlias);
                    if (j is BoundApplyNode an) allAliasesInScope.Add(an.SubquerySource.Alias);
                }

                // Step 2: Use the PredicateSplitter to intelligently divide the WHERE clause.
                // It separates simple, translatable filters from complex ones with subqueries.
                var (pushedDownWhere, inMemoryWhere) = PredicateSplitter.Split(plan.Where, allAliasesInScope);

                // Step 3: Build the FROM source. Extract ONLY its relevant filters from the
                // "pushable" set and pass them to the CosmosScanOperator. This is PUSHDOWN.
                var (fromFilter, _) = AliasFinder.ExtractFiltersForAlias(plan.From.Alias, pushedDownWhere);
                p = BuildDataSource(plan.From, fromFilter);

                // Step 4: Build the JOINs, also pushing down their specific filters.
                foreach (var join in plan.Joins)
                {
                    switch (join)
                    {
                        case BoundStandardJoin standardJoin:
                            var (joinFilter, _) = AliasFinder.ExtractFiltersForAlias(standardJoin.DataSource.Alias, pushedDownWhere);
                            var right = BuildDataSource(standardJoin.DataSource, joinFilter);
                            if (standardJoin.OnExpression != null)
                            {
                                p = new HashJoinOperator(p, right, standardJoin);
                            }
                            else
                            {
                                p = new NestedLoopJoinOperator(p, right); // CROSS JOIN
                            }
                            break;
                        case BoundArrayJoin arrayJoin: p = new ArrayFlattenOperator(p, arrayJoin); break;
                        case BoundApplyNode applyNode: p = new ApplyOperator(p, applyNode); break;
                    }
                }

                if (plan.LetClauses.Any())
                {
                    foreach (var letClause in plan.LetClauses)
                    {
                        p = new LetOperator(p, letClause);
                    }
                }

                // Step 5: If the splitter held back any part of the WHERE clause (e.g., a subquery),
                // create an in-memory FilterOperator to execute it AFTER the initial, fast filtering.
                if (inMemoryWhere != null)
                {
                    p = new FilterOperator(p, inMemoryWhere);
                }
            }

            // Step 6: Build the rest of the query plan (projection, aggregation, etc.)
            bool isAggregating = plan.GroupBy != null ||
                plan.SelectList.Any(s => s.Expression is BoundFunctionCallExpression f && BoundAggregateFunctions.TryGet(f.FunctionName, out _));

            if (isAggregating) { p = new AggregateOperator(p, plan.GroupBy, plan.SelectList, plan.Having); }
            else { p = new ProjectionOperator(p, plan.SelectList); }

            if (plan.OrderBy != null) { p = new SortOperator(p, plan.OrderBy, plan.SelectList); }
            if (plan.Offset.HasValue) { p = new SkipOperator(p, plan.Offset.Value); }

            var limit = plan.Top ?? plan.Limit;
            if (limit.HasValue) { p = new LimitOperator(p, limit.Value); }
            if (plan.IsDistinct) { p = new DistinctOperator(p); }
            if (plan.Union != null)
            {
                var rightUnion = Build(plan.Union); p = new UnionAllOperator(p, rightUnion);
                if (!plan.IsUnionAll) { p = new DistinctOperator(p); }
            }

            return p;
        }

        private IPhysicalOperator BuildDataSource(BoundNode source, BoundExpression? filter = null) => source switch
        {
            // This is now simple and correct: CosmosScanOperator receives the calculated filter.
            // There is no more PushedDownBoundDataSource.
            BoundTableSource ds => new CosmosScanOperator(ds, filter),
            BoundArrayIteratorSource iter when iter.Source is BoundLiteralExpression literal => new InMemoryScanOperator(iter.Alias, literal.Value as JArray),
            BoundSubquerySource sds => new SubqueryScanOperator(Build(sds.Subquery), sds.Alias, sds.Subquery),
            _ => throw new NotSupportedException($"Unsupported data source for scan: {source.GetType().Name}")
        };
    }
}