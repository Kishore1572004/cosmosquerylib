using CosmosDb.Query.Engine.Binder;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Linq;
using Newtonsoft.Json.Linq;

namespace CosmosDb.Query.Engine.Executor;

public sealed class DataSourceProvider
{
    private readonly ExecutionContext _context;
    public DataSourceProvider(ExecutionContext context) => _context = context;

    public async Task<List<JObject>> GetDocumentsAsync(BoundTableSource dataSource, BoundExpression filter)
    {
        var container = await _context.GetContainerAsync(dataSource.TableName);
        var whereClause = new SqlWhereVisitor().Translate(filter, "c");
        var sql = $"SELECT * FROM c WHERE {whereClause}";

        Console.WriteLine($"[Executor] Optimised query on '{dataSource.TableName}': {sql}");

        var queryDefinition = new QueryDefinition(sql);
        using var iterator = container.GetItemQueryIterator<JObject>(queryDefinition);
        var results = new List<JObject>();
        while (iterator.HasMoreResults) { results.AddRange(await iterator.ReadNextAsync()); }
        return results;
    }
}