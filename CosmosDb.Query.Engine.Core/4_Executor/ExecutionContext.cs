using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using Microsoft.Azure.Cosmos;
using System.Net;

namespace CosmosDb.Query.Engine.Executor;

public sealed class ExecutionContext
{
    public CosmosClient Client { get; }
    public string DatabaseId { get; }
    public Func<BoundQuery, Task<List<Row>>> SubqueryExecutor { get; }
    private readonly Dictionary<string, Container> _containerCache = new(StringComparer.OrdinalIgnoreCase);

    public ExecutionContext(CosmosClient client, string dbId, Func<BoundQuery, Task<List<Row>>> subqueryExecutor)
    {
        Client = client; DatabaseId = dbId; SubqueryExecutor = subqueryExecutor;
    }

    public async Task<Container> GetContainerAsync(string name)
    {
        if (!_containerCache.TryGetValue(name, out var container))
        {
            container = Client.GetDatabase(DatabaseId).GetContainer(name);
            try { await container.ReadContainerAsync(); }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                throw new QueryEngineException($"The table '{name}' referenced in the query does not exist in the database '{DatabaseId}'. Please check for typos and case-sensitivity.");
            }
            _containerCache[name] = container;
        }
        return container;
    }
}