// CosmosQueryClient.cs
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using CosmosDb.Query.Engine.Parser;
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Optimizer;
using CosmosDb.Query.Engine.Executor;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System;
using Newtonsoft.Json;

using QueryExecutionContext = CosmosDb.Query.Engine.Executor.ExecutionContext;
using MOS.Application.Interfaces.QueryEngine;

namespace CosmosDb.Query.Engine
{
    public sealed class CosmosQueryClient : IDisposable, ICosmosQueryClient 
    {
        private readonly CosmosClient _client;
        private readonly string _databaseId;

        public CosmosQueryClient(string endpointUri, string primaryKey, string databaseId)
        {
            _client = new(endpointUri, primaryKey, new CosmosClientOptions { AllowBulkExecution = true });
            _databaseId = databaseId;
        }

        public async Task<string> ExecuteQueryAsync(string sql)
        {
            var tokens = new Tokenizer(sql).GetAllTokens();
            var parser = new SqlParser(tokens);
            var astBatch = parser.Parse();

            var binder = new Binder.Binder();
            var boundBatch = binder.Bind(astBatch);

            var finalOutput = new System.Text.StringBuilder();
            int queryNumber = 1;

            foreach (var logicalPlan in boundBatch.Queries)
            {
                if (queryNumber > 1)
                {
                    finalOutput.AppendLine();
                    finalOutput.AppendLine("----------------------------------");
                    finalOutput.AppendLine();
                }
                finalOutput.AppendLine($"-- Results for Query #{queryNumber++} --");
                finalOutput.AppendLine();

                try
                {
                    var optimizer = new Optimizer.Optimizer();
                    var optimizedPlan = optimizer.Optimize(logicalPlan);
                    var context = new QueryExecutionContext(_client, _databaseId, ExecuteSubqueryInternal);
                    var finalPlan = await PreprocessSubqueries(optimizedPlan, context);
                    var planBuilder = new PhysicalPlanBuilder();
                    var physicalPlan = planBuilder.Build(finalPlan);
                    var results = await physicalPlan.ExecuteAsync(context).ToListAsync();

                    JToken singleResult;
                    if (finalPlan.ForJson)
                    {
                        singleResult = JsonPathFormatter.Format(results);
                    }
                    else
                    {
                        singleResult = new JArray(results.Select(r => r.ToJToken()));
                    }

                    finalOutput.AppendLine(singleResult.ToString(Formatting.Indented));
                }
                catch (Exception ex)
                {
                    finalOutput.AppendLine($"An error occurred executing this query: {ex.Message}");
                    finalOutput.AppendLine(ex.StackTrace);
                }
            }
            return finalOutput.ToString();
        }

        private async Task<BoundQuery> PreprocessSubqueries(BoundQuery query, QueryExecutionContext context)
        {
            if (query.Where != null)
            {
                var outerAliases = new HashSet<string>();
                if (query.From != null) { outerAliases.Add(query.From.Alias); }
                foreach (var j in query.Joins)
                {
                    if (j is BoundStandardJoin sj) { outerAliases.Add(sj.DataSource.Alias); }
                    if (j is BoundArrayJoin aj) { outerAliases.Add(aj.IteratorAlias); }
                    if (j is BoundApplyNode an) { outerAliases.Add(an.SubquerySource.Alias); }
                }
                query.Where = await VisitAndPreprocessExpression(query.Where, context, outerAliases);
            }
            return query;
        }

        private async Task<BoundExpression> VisitAndPreprocessExpression(BoundExpression expression, QueryExecutionContext context, HashSet<string> outerAliases)
        {
            switch (expression)
            {
                case BoundBinaryExpression b:
                    var newLeft = await VisitAndPreprocessExpression(b.Left, context, outerAliases);
                    var newRight = await VisitAndPreprocessExpression(b.Right, context, outerAliases);
                    return new BoundBinaryExpression(newLeft, b.Operator, newRight);

                case BoundInExpression i when i.Subquery != null:
                    var correlationFinder = new CorrelatedSubqueryFinder(outerAliases);
                    if (!correlationFinder.IsCorrelated(new BoundSubqueryExpression(i.Subquery)))
                    {
                        var subqueryResults = await ExecuteSubqueryInternal(i.Subquery);
                        var values = subqueryResults
                            .Select(r => r.Values.ContainsKey("VALUE") ? r["VALUE"] : r.Values.Values.FirstOrDefault())
                            .Where(v => v != null)
                            .Select(v => new BoundLiteralExpression(v))
                            .ToList<BoundExpression>();
                        return new BoundInExpression(i.TestExpression, i.IsNotIn, values, null);
                    }
                    break;
            }
            return expression;
        }

        private async Task<List<Row>> ExecuteSubqueryInternal(BoundQuery subquery)
        {
            var context = new QueryExecutionContext(_client, _databaseId, ExecuteSubqueryInternal);
            var finalSubqueryPlan = await PreprocessSubqueries(subquery, context);
            var planBuilder = new PhysicalPlanBuilder();
            var physicalPlan = planBuilder.Build(finalSubqueryPlan);
            return await physicalPlan.ExecuteAsync(context).ToListAsync();
        }

        public void Dispose() => _client?.Dispose();
    }
}