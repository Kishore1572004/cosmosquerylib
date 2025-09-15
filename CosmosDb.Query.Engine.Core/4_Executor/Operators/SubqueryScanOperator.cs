    // 4_Executor/Operators/SubqueryScanOperator.cs
    using CosmosDb.Query.Engine.Binder;
    using CosmosDb.Query.Engine.Executor.Operators;
    using CosmosDb.Query.Engine.Optimizer;
    using Newtonsoft.Json.Linq;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;

    namespace CosmosDb.Query.Engine.Executor.Operators
    {
        internal sealed class SubqueryScanOperator : IPhysicalOperator
        {
            private readonly IPhysicalOperator _subqueryPlan;
            private readonly string _alias;
            private readonly BoundQuery _boundSubquery;

            public SubqueryScanOperator(IPhysicalOperator subqueryPlan, string alias, BoundQuery boundSubquery)
            {
                _subqueryPlan = subqueryPlan;
                _alias = alias;
                _boundSubquery = boundSubquery;
            }

            public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
            {
                List<Row> subqueryResult;

                // THE FIX: If the subquery has a GROUP BY, use the new Linq executor.
                // Otherwise, use the standard physical plan executor for simple subqueries.
                if (_boundSubquery.GroupBy != null)
                {
                    var linqExecutor = new LinqQueryExecutor(context);
                    subqueryResult = await linqExecutor.ExecuteAsync(_boundSubquery);
                }
                else
                {
                    subqueryResult = await _subqueryPlan.ExecuteAsync(context).ToListAsync();
                }

                foreach (var row in subqueryResult)
                {
                    var values = new Dictionary<string, object>();

                    foreach (var kvp in row.Values)
                    {
                        // Namespace the values under the subquery alias (e.g., "LatestActivities.marketingProjectId")
                        values[$"{_alias}.{kvp.Key}"] = kvp.Value;
                    }

                    yield return new Row(values);
                }
            }
        }
    }