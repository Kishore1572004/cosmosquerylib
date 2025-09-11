//using CosmosDb.Query.Engine.Binder;
//using CosmosDb.Query.Engine.Executor;
//using System;
//using System.Collections.Generic;

//namespace CosmosDb.Query.Engine.Optimizer
//{
//    /// <summary>
//    /// A rule that pushes parts of the WHERE clause down to the data sources,
//    /// transforming BoundTableSource nodes into PushedDownBoundDataSource nodes.
//    /// </summary>
//    public sealed class PredicatePushdownRule
//    {
//        public BoundQuery Apply(BoundQuery query)
//        {
//            // First, apply the optimization recursively to any subqueries.
//            if (query.From is BoundSubquerySource subquerySource)
//            {
//                subquerySource.Subquery = new Optimizer().Optimize(subquerySource.Subquery);
//            }
//            foreach (var join in query.Joins)
//            {
//                if (join is BoundStandardJoin { DataSource: BoundSubquerySource joinSubquerySource })
//                {
//                    joinSubquerySource.Subquery = new Optimizer().Optimize(joinSubquerySource.Subquery);
//                }
//            }

//            // If there's no WHERE clause, there's nothing to push down.
//            if (query.Where == null)
//            {
//                return query;
//            }

//            var remainingWhere = query.Where;

//            // Attempt to push filters to the main FROM source.
//            if (query.From is BoundTableSource tableSource)
//            {
//                var (pushedDown, stillRemaining) = AliasFinder.ExtractFiltersForAlias(tableSource.Alias, remainingWhere);
//                if (pushedDown != null)
//                {
//                    query.From = new PushedDownBoundDataSource(tableSource, pushedDown);
//                    remainingWhere = stillRemaining; // THE FIX: Update the remaining WHERE clause.
//                }
//            }

//            // Attempt to push filters to any JOIN sources.
//            foreach (var join in query.Joins)
//            {
//                // We can only push down filters to inner/cross joins. Pushing to a LEFT join would change the query's meaning.
//                if (join is BoundStandardJoin { JoinType: not "LEFT", DataSource: BoundTableSource joinTableSource } standardJoin)
//                {
//                    var (pushedDown, stillRemaining) = AliasFinder.ExtractFiltersForAlias(joinTableSource.Alias, remainingWhere);
//                    if (pushedDown != null)
//                    {
//                        standardJoin.DataSource = new PushedDownBoundDataSource(joinTableSource, pushedDown);
//                        remainingWhere = stillRemaining; // THE FIX: Update the remaining WHERE clause.
//                    }
//                }
//            }

//            // Update the query's main WHERE clause to whatever is left over.
//            query.Where = remainingWhere;
//            return query;
//        }
//    }
//}