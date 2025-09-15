using CosmosDb.Query.Engine.Binder;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor.Operators
{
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
                        try
                        {
                            if (kvp.Value is JObject jObject)
                            {
                                foreach (var prop in jObject.Properties())
                                {
                                    finalValues.TryAdd(prop.Name, (prop.Value as JValue)?.Value ?? prop.Value);
                                }
                            }
                        }
                        catch (Exception ex) { Console.WriteLine(ex.Message.ToString()); }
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
                        var value = await evaluator.EvaluateAsync(item.Expression);

                        // MODIFICATION: Check if the alias is not null before adding to the dictionary.
                        // This correctly handles cases like 'SELECT 1' in an EXISTS subquery,
                        // where the item has no alias but the projection must still succeed.
                        if (item.Alias != null)
                        {
                            projected[item.Alias] = value;
                        }
                    }

                    yield return new Row(projected);
                }
            }
        }
    }
}