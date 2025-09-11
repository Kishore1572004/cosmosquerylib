// 4_Executor/CachingSubqueryExecutor.cs
using CosmosDb.Query.Engine.Binder;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor
{
    /// <summary>
    /// A wrapper that adds a cache layer to a subquery executor. It memoizes the results
    /// of subqueries based on their structure.
    /// </summary>
    public sealed class CachingSubqueryExecutor
    {
        private readonly Func<BoundQuery, Task<List<Row>>> _innerExecutor;
        // The cache stores results based on the query's structure.
        private readonly Dictionary<string, List<Row>> _cache = new();

        public CachingSubqueryExecutor(Func<BoundQuery, Task<List<Row>>> innerExecutor)
        {
            _innerExecutor = innerExecutor;
        }

        public async Task<List<Row>> ExecuteAsync(BoundQuery subquery)
        {
            // A non-correlated subquery's result depends only on its structure.
            // We generate a key that represents this structure.
            // We use the WHERE clause as the most significant part of the key.
            var key = subquery.Where != null ? BoundExpressionKeyGenerator.GenerateKey(subquery.Where) : "NO_WHERE";

            if (_cache.TryGetValue(key, out var cachedResult))
            {
                // Result found in cache, return it instantly.
                return cachedResult;
            }

            // Not in cache, so execute the query for the first time.
            var result = await _innerExecutor(subquery);

            // Store the result in the cache for subsequent calls.
            _cache[key] = result;
            return result;
        }
    }
}