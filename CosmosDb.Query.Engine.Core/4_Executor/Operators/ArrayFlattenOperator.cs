using CosmosDb.Query.Engine.Binder;
using Newtonsoft.Json.Linq;

namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class ArrayFlattenOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly BoundArrayJoin _join;

    public ArrayFlattenOperator(IPhysicalOperator input, BoundArrayJoin join)
    {
        _input = input;
        _join = join;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        await foreach (var parentRow in _input.ExecuteAsync(context))
        {
            var evaluator = new ExpressionEvaluator(parentRow, context);
            var arrayValue = await evaluator.EvaluateAsync(_join.ArraySource);

            if (arrayValue is JArray array)
            {
                foreach (var item in array)
                {
                    var childValues = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

                    if (item is JObject itemObj)
                    {
                        childValues[$"{_join.IteratorAlias}.Document"] = itemObj;
                    }
                    else if (item is JValue itemVal)
                    {
                        childValues[$"{_join.IteratorAlias}.{_join.IteratorAlias}"] = itemVal.Value;
                    }

                    var childRow = new Row(childValues);
                    yield return parentRow.MergeWith(childRow);
                }
            }
        }
    }
}