using CosmosDb.Query.Engine.Binder;
using Newtonsoft.Json.Linq;
namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class ProjectionOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly List<BoundSelectItem> _selectList;
    public ProjectionOperator(IPhysicalOperator i, List<BoundSelectItem> s) { _input = i; _selectList = s; }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        if (_selectList.Count == 1 && _selectList[0].Expression is BoundColumnExpression { Path: "*" })
        {
            await foreach (var row in _input.ExecuteAsync(context))
            {
                var finalValues = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in row.Values)
                {
                    if (kvp.Value is JObject jObject)
                    {
                        foreach (var prop in jObject.Properties())
                        {
                            finalValues.TryAdd(prop.Name, (prop.Value as JValue)?.Value ?? prop.Value);
                        }
                    }
                }
                yield return new Row(finalValues);
            }
        }
        else
        {
            await foreach (var row in _input.ExecuteAsync(context))
            {
                var projected = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                var evaluator = new ExpressionEvaluator(row, context);
                foreach (var item in _selectList)
                {
                    projected[item.Alias] = await evaluator.EvaluateAsync(item.Expression);
                }

                // MODIFIED: This is the correct logic. We yield a *new* row containing
                // ONLY the projected values. This is crucial for subqueries.
                yield return new Row(projected);
            }
        }
    }
}