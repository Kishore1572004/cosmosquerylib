namespace CosmosDb.Query.Engine.Executor.Operators;
public sealed class UnionAllOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _left, _right;
    public UnionAllOperator(IPhysicalOperator l, IPhysicalOperator r) { _left = l; _right = r; }
    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        await foreach (var row in _left.ExecuteAsync(context)) { yield return row; }
        await foreach (var row in _right.ExecuteAsync(context)) { yield return row; }
    }
}