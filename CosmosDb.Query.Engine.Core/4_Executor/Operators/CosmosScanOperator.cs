    // 4_Executor/Operators/CosmosScanOperator.cs
    using CosmosDb.Query.Engine.Binder;
    using Microsoft.Azure.Cosmos;
    using Newtonsoft.Json.Linq;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;

    namespace CosmosDb.Query.Engine.Executor.Operators
    {
        public sealed class CosmosScanOperator : IPhysicalOperator
        {
            public BoundTableSource DataSource { get; }
            private readonly BoundExpression _filter;

            // A safe batch size for IN clauses to avoid hitting Cosmos DB query size limits.
            private const int InClauseBatchSize = 100;

            public CosmosScanOperator(BoundTableSource dataSource, BoundExpression filter)
            {
                this.DataSource = dataSource;
                _filter = filter;
            }

            public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
            {
                // =================================================================================
                // THE DEFINITIVE FIX: Detect large IN clauses and automatically batch them.
                // =================================================================================

                // Check if the filter is an IN expression with too many values.
                if (_filter is BoundInExpression inExpr && (inExpr.Values?.Count > InClauseBatchSize))
                {
                    // Enter batching mode.
                    Console.WriteLine($"[Executor] Large IN clause detected ({inExpr.Values.Count} items). Starting batch execution.");

                    var allValues = inExpr.Values.ToList();
                    for (int i = 0; i < allValues.Count; i += InClauseBatchSize)
                    {
                        var currentBatch = allValues.Skip(i).Take(InClauseBatchSize).ToList();
                        if (!currentBatch.Any())
                        {
                            continue;
                        }

                        Console.WriteLine($"[Executor] Executing batch {i / InClauseBatchSize + 1}...");

                        // Create a new, smaller IN expression just for this batch.
                        var batchInExpression = new BoundInExpression(inExpr.TestExpression, inExpr.IsNotIn, currentBatch, null);

                        // Execute a query for the current batch.
                        await foreach (var row in ExecuteSingleQueryAsync(context, batchInExpression))
                        {
                            yield return row;
                        }
                    }
                }
                else
                {
                    // Normal execution for simple filters or small IN clauses.
                    await foreach (var row in ExecuteSingleQueryAsync(context, _filter))
                    {
                        yield return row;
                    }
                }
            }

            /// <summary>
            /// Helper method to execute a single, standard query against Cosmos DB.
            /// This is used by both the normal path and the batching path.
            /// </summary>
            private async IAsyncEnumerable<Row> ExecuteSingleQueryAsync(ExecutionContext context, BoundExpression filter)
            {
                var container = await context.GetContainerAsync(this.DataSource.TableName);
                var sqlVisitor = new SqlWhereVisitor();
                var whereClause = sqlVisitor.Translate(filter, "c");
                var sql = $"SELECT * FROM c WHERE {whereClause}";

                //Console.WriteLine($"[Executor] Optimised query on '{this.DataSource.TableName}': {sql}");

                var queryDefinition = new QueryDefinition(sql);
                using var iterator = container.GetItemQueryIterator<JObject>(queryDefinition);

                while (iterator.HasMoreResults)
                {
                    // This is the line that was throwing the exception. It will now only receive queries
                    // that are within the service limits.
                    var response = await iterator.ReadNextAsync();
                    foreach (var doc in response)
                    {
                        var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            { $"{this.DataSource.Alias}.Document", doc }
                        };
                        yield return new Row(values);
                    }
                }
            }
        }
    }