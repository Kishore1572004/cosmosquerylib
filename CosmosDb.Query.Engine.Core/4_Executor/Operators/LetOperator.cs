using CosmosDb.Query.Engine.Binder;
using System.Collections.Generic;

namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class LetOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly BoundLetClause _letClause;

    public LetOperator(IPhysicalOperator input, BoundLetClause letClause)
    {
        _input = input;
        _letClause = letClause;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        await foreach (var row in _input.ExecuteAsync(context))
        {
            var evaluator = new ExpressionEvaluator(row, context);
            var letResult = await evaluator.EvaluateAsync(_letClause.Expression);

            // MODIFICATION: LET variables are not documents. They are values.
            // Store the result under a ".Value" key to distinguish it from a ".Document" key from a table source.
            // This is crucial for the CorrelatedValueInjector to find and use this value correctly.
            var newValues = new Dictionary<string, object>(System.StringComparer.OrdinalIgnoreCase)
            {
                { $"{_letClause.Alias}.Value", letResult }
            };

            yield return row.MergeWith(new Row(newValues));
        }
    }
}