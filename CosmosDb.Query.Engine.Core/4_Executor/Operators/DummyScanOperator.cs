namespace CosmosDb.Query.Engine.Executor.Operators;

/// <summary>
/// A physical operator that produces a single, empty row.
/// This is used for queries that do not have a FROM clause, like "SELECT 1".
/// </summary>
public sealed class DummyScanOperator : IPhysicalOperator
{
    private bool _hasProducedRow = false;

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        if (!_hasProducedRow)
        {
            _hasProducedRow = true;
            yield return new Row();
        }
        await Task.CompletedTask;
    }
}