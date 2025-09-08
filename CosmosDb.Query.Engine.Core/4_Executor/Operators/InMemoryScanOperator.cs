using Newtonsoft.Json.Linq;

namespace CosmosDb.Query.Engine.Executor.Operators;

/// <summary>
/// A physical operator that "scans" an in-memory JArray.
/// This is used for correlated subqueries that iterate over a nested array from an outer document.
/// </summary>
public sealed class InMemoryScanOperator : IPhysicalOperator
{
    private readonly string _alias;
    private readonly JArray _sourceArray;

    public InMemoryScanOperator(string alias, JArray sourceArray)
    {
        _alias = alias;
        // Handle cases where the array might be null from the outer document.
        _sourceArray = sourceArray ?? new JArray();
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        foreach (var item in _sourceArray)
        {
            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (item is JObject itemObj)
            {
                // The item from the array becomes the "Document" for the new alias.
                values[$"{_alias}.Document"] = itemObj;
            }
            else if (item is JValue itemVal)
            {
                // If the array contains primitive values, the alias refers to the value itself.
                values[$"{_alias}.{_alias}"] = itemVal.Value;
            }

            yield return new Row(values);
        }

        // We need this to make the compiler happy about the async method.
        await Task.CompletedTask;
    }
}