namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class LimitOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly int _limit;
    public LimitOperator(IPhysicalOperator input, int limit) { _input = input; _limit = limit; }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        int count = 0;
        await foreach (var row in _input.ExecuteAsync(context))
        {
            if (count >= _limit) { break; }
            yield return row;
            count++;
        }
    }
}