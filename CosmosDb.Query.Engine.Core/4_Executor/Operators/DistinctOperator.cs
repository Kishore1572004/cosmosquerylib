using Newtonsoft.Json;
namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class DistinctOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    public DistinctOperator(IPhysicalOperator input) => _input = input;

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        var seenKeys = new HashSet<string>();
        await foreach (var row in _input.ExecuteAsync(context))
        {
            // Serialize the row's values, ordered by key, to create a consistent, comparable key.
            var key = JsonConvert.SerializeObject(row.Values.OrderBy(kvp => kvp.Key));
            if (seenKeys.Add(key))
            {
                yield return row;
            }
        }
    }
}