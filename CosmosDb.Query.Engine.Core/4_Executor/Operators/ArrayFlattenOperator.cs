using CosmosDb.Query.Engine.Binder;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor.Operators
{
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
                        var childValues = new Dictionary<string, object>(System.StringComparer.OrdinalIgnoreCase);

                        // If the item from the array is an object, we treat it as a "Document"
                        // for the new alias 'e'. This allows downstream access like 'e.message'.
                        if (item is JObject itemObj)
                        {
                            childValues[$"{_join.IteratorAlias}.Document"] = itemObj;
                        }
                        // If the item is a primitive value (string, number, bool), we store
                        // it directly, keyed by the alias itself (e.g., 'e.e').
                        else if (item is JValue itemVal)
                        {
                            childValues[$"{_join.IteratorAlias}.{_join.IteratorAlias}"] = itemVal.Value;
                        }
                        else
                        {
                            // Handle other JToken types if necessary, or just store the token itself.
                            childValues[$"{_join.IteratorAlias}.Document"] = item;
                        }

                        var childRow = new Row(childValues);
                        yield return parentRow.MergeWith(childRow);
                    }
                }
            }
        }
    }
}