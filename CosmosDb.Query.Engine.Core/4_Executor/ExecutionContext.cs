// 4_Executor/ExecutionContext.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using Microsoft.Azure.Cosmos;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class ExecutionContext
    {
        public CosmosClient Client { get; }
        public string DatabaseId { get; }

        // THE FIX: This property now holds the Caching Executor.
        public CachingSubqueryExecutor CachingSubqueryExecutor { get; }

        private readonly Dictionary<string, Container> _containerCache = new(StringComparer.OrdinalIgnoreCase);

        // The constructor now creates the CachingSubqueryExecutor wrapper.
        public ExecutionContext(CosmosClient client, string dbId, Func<BoundQuery, Task<List<Row>>> subqueryExecutor)
        {
            Client = client;
            DatabaseId = dbId;
            CachingSubqueryExecutor = new CachingSubqueryExecutor(subqueryExecutor);
        }

        public async Task<Container> GetContainerAsync(string name)
        {
            if (!_containerCache.TryGetValue(name, out var container))
            {
                container = Client.GetDatabase(DatabaseId).GetContainer(name);
                try { await container.ReadContainerAsync(); }
                catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new QueryEngineException($"The table '{name}' referenced in the query does not exist in the database '{DatabaseId}'.");
                }
                _containerCache[name] = container;
            }
            return container;
        }
    }
}