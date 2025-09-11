// CosmosQueryClient.cs
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using CosmosDb.Query.Engine.Parser;
using CosmosDb.Query.Engine.Optimizer;
using CosmosDb.Query.Engine.Executor;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;

// =========================================================================================
// THE DEFINITIVE FIX: Add the using directive for the Binder namespace.
// This allows this file to see the consolidated AST and Bound Node definitions,
// resolving the CS1503 compiler error.
// =========================================================================================
using CosmosDb.Query.Engine.Binder;

// Use a clear alias for your ExecutionContext to resolve any potential namespace conflicts.
using QueryExecutionContext = CosmosDb.Query.Engine.Executor.ExecutionContext;

namespace CosmosDb.Query.Engine
{
    public sealed class CosmosQueryClient : IDisposable
    {
        private readonly CosmosClient _client;
        private readonly string _databaseId;

        public CosmosQueryClient(string endpointUri, string primaryKey, string databaseId)
        {
            _client = new(endpointUri, primaryKey, new CosmosClientOptions { AllowBulkExecution = true });
            _databaseId = databaseId;
        }

        public async Task<JToken> ExecuteQueryAsync(string sql)
        {
            var tokens = new Tokenizer(sql).GetAllTokens();
            var parser = new SqlParser(tokens);
            var ast = parser.Parse();

            var binder = new Binder.Binder();
            // This line will now compile correctly because the compiler understands
            // that 'ast' (a SelectStatementNode) is a valid AstNode.
            var logicalPlan = binder.Bind(ast);

            var optimizer = new Optimizer.Optimizer();
            var optimizedPlan = optimizer.Optimize(logicalPlan);

            var context = new QueryExecutionContext(_client, _databaseId, ExecuteSubqueryInternal);

            var finalPlan = await PreprocessSubqueries(optimizedPlan, context);

            var planBuilder = new PhysicalPlanBuilder();
            var physicalPlan = planBuilder.Build(finalPlan);

            var results = await physicalPlan.ExecuteAsync(context).ToListAsync();

            if (finalPlan.ForJson) { return JsonPathFormatter.Format(results); }

            return new JArray(results.Select(r => r.ToJToken()));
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