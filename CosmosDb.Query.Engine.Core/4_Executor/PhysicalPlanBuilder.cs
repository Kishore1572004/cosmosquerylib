using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Executor.Operators;
using CosmosDb.Query.Engine.Optimizer;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;

namespace CosmosDb.Query.Engine.Executor;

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
            var (pushedDownWhere, inMemoryWhere) = PredicateSplitter.Split(plan.Where);
            var (fromFilter, joinPredicates) = AliasFinder.ExtractFiltersForAlias(plan.From.Alias, pushedDownWhere);
            p = BuildDataSource(plan.From, fromFilter);

            foreach (var join in plan.Joins)
            {
                switch (join)
                {
                    case BoundStandardJoin standardJoin:
                        var right = BuildDataSource(standardJoin.DataSource);
                        if (standardJoin.OnExpression != null)
                        {
                            try { p = new HashJoinOperator(p, right, standardJoin); }
                            catch (QueryEngineException) { p = new NestedLoopJoinOperator(p, right); p = new FilterOperator(p, standardJoin.OnExpression); }
                        }
                        else { p = new NestedLoopJoinOperator(p, right); }
                        break;
                    case BoundArrayJoin arrayJoin: p = new ArrayFlattenOperator(p, arrayJoin); break;
                    case BoundApplyNode applyNode: p = new ApplyOperator(p, applyNode); break;
                }
            }

            // MODIFICATION START: After joins, build a chain of LetOperators for each LET clause.
            if (plan.LetClauses != null)
            {
                foreach (var letClause in plan.LetClauses)
                {
                    p = new LetOperator(p, letClause);
                }
            }
            // MODIFICATION END

            var finalInMemoryFilter = joinPredicates;
            if (inMemoryWhere != null)
            {
                finalInMemoryFilter = finalInMemoryFilter == null ? inMemoryWhere : new BoundBinaryExpression(finalInMemoryFilter, Parser.TokenType.KeywordAnd, inMemoryWhere);
            }

            if (finalInMemoryFilter != null) { p = new FilterOperator(p, finalInMemoryFilter); }
        }

        bool isAggregating = plan.GroupBy != null || plan.SelectList.Any(s => s.Expression is BoundFunctionCallExpression f && BoundAggregateFunctions.TryGet(f.FunctionName, out _));

        if (isAggregating) { p = new AggregateOperator(p, plan.GroupBy, plan.SelectList, plan.Having); }
        else { p = new ProjectionOperator(p, plan.SelectList); }

        if (plan.OrderBy != null) { p = new SortOperator(p, plan.OrderBy, plan.SelectList); }
        if (plan.Offset.HasValue) { p = new SkipOperator(p, plan.Offset.Value); }
        var limit = plan.Top ?? plan.Limit;
        if (limit.HasValue) { p = new LimitOperator(p, limit.Value); }
        if (plan.IsDistinct) { p = new DistinctOperator(p); }
        if (plan.Union != null)
        {
            var rightUnion = Build(plan.Union);
            p = new UnionAllOperator(p, rightUnion);
            if (!plan.IsUnionAll) { p = new DistinctOperator(p); }
        }
        return p;
    }

    private IPhysicalOperator BuildDataSource(BoundNode source, BoundExpression filter = null) => source switch
    {
        PushedDownBoundDataSource pds => new CosmosScanOperator(pds, pds.PushedDownFilter),
        BoundTableSource ds => new CosmosScanOperator(ds, filter),
        BoundArrayIteratorSource iter when iter.Source is BoundLiteralExpression literal =>
            new InMemoryScanOperator(iter.Alias, literal.Value as JArray),
        BoundArrayIteratorSource iter when iter.Source is BoundColumnExpression colExpr =>
            new CosmosScanOperator(new BoundTableSource($"{colExpr.DataSource.Alias}.{colExpr.Path}", iter.Alias), filter),
        BoundSubquerySource sds => Build(sds.Subquery),
        _ => throw new NotSupportedException($"Unsupported or un-parameterized data source for scan: {source.GetType().Name}")
    };
}