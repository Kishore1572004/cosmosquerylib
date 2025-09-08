using CosmosDb.Query.Engine.Binder;
namespace CosmosDb.Query.Engine.Executor.Operators;
public sealed class FilterOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input; private readonly BoundExpression _predicate;
    public FilterOperator(IPhysicalOperator i, BoundExpression p) { _input = i; _predicate = p; }
    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        await foreach (var row in _input.ExecuteAsync(context))
        {
            var evaluator = new ExpressionEvaluator(row, context);
            if (await evaluator.EvaluateAsync(_predicate) is true)
            {
                yield return row;
            }
        }
    }
}