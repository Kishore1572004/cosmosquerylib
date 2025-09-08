using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using CosmosDb.Query.Engine.Parser;
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Optimizer;
using CosmosDb.Query.Engine.Executor;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
// MODIFICATION: Create a clear alias for your ExecutionContext to resolve namespace conflicts.
using QueryExecutionContext = CosmosDb.Query.Engine.Executor.ExecutionContext;

namespace CosmosDb.Query.Engine;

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
        var logicalPlan = binder.Bind(ast);

        var optimizer = new Optimizer.Optimizer();
        var optimizedPlan = optimizer.Optimize(logicalPlan);

        // MODIFICATION START: Replaced the entire execution logic.
        // Instead of using the limited LinqQueryExecutor, we now use the powerful
        // operator-based physical plan executor, which is designed to handle
        // complex scenarios like correlated subqueries.

        // 1. Create the execution context, which provides access to the database and a way to execute subqueries.
        var context = new QueryExecutionContext(_client, _databaseId, ExecuteSubqueryInternal);

        // 2. Build the physical plan (a tree of operators) from the optimized logical plan.
        var planBuilder = new PhysicalPlanBuilder();
        var physicalPlan = planBuilder.Build(optimizedPlan);

        // 3. Execute the plan and collect all resulting rows.
        var results = await physicalPlan.ExecuteAsync(context).ToListAsync();

        // MODIFICATION END

        if (optimizedPlan.ForJson) { return JsonPathFormatter.Format(results); }

        return new JArray(results.Select(r => r.ToJToken()));
    }

    private async Task<List<Row>> ExecuteSubqueryInternal(BoundQuery subquery)
    {
        // MODIFICATION START: Subqueries must also use the powerful physical plan executor.
        var context = new QueryExecutionContext(_client, _databaseId, ExecuteSubqueryInternal);
        var planBuilder = new PhysicalPlanBuilder();
        var physicalPlan = planBuilder.Build(subquery);
        return await physicalPlan.ExecuteAsync(context).ToListAsync();
        // MODIFICATION END
    }

    public void Dispose() => _client?.Dispose();
}