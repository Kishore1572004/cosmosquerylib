namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class SkipOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly int _offset;

    public SkipOperator(IPhysicalOperator input, int offset)
    {
        _input = input;
        _offset = offset;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        int skipped = 0;
        await foreach (var row in _input.ExecuteAsync(context))
        {
            if (skipped < _offset)
            {
                skipped++;
                continue;
            }
            yield return row;
        }
    }
}