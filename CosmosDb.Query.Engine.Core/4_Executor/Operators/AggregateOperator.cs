using CosmosDb.Query.Engine.Common;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
// MODIFICATION START: Add the missing using directive.
using CosmosDb.Query.Engine.Binder;
// MODIFICATION END

namespace CosmosDb.Query.Engine.Executor.Operators;
public sealed class AggregateOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input; private readonly BoundGroupByClause _groupBy; private readonly List<BoundSelectItem> _selectList; private readonly BoundExpression _having;
    public AggregateOperator(IPhysicalOperator i, BoundGroupByClause g, List<BoundSelectItem> s, BoundExpression h) { _input = i; _groupBy = g; _selectList = s; _having = h; }
    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        var groups = new Dictionary<string, Grouping>();
        await foreach (var row in _input.ExecuteAsync(context))
        {
            var key = _groupBy != null ? await CreateGroupKeyAsync(row, _groupBy.Columns, context) : "GLOBAL";
            if (!groups.TryGetValue(key, out var grouping)) { grouping = new(row, context); groups[key] = grouping; }
            grouping.Add(row);
        }
        foreach (var grouping in groups.Values)
        {
            var resultRow = await grouping.ToResultRowAsync(_selectList, _groupBy);
            if (_having != null)
            {
                var havingEvaluator = new ExpressionEvaluator(resultRow, context);
                if (await havingEvaluator.EvaluateAsync(_having) is not true) continue;
            }
            yield return resultRow;
        }
    }
    private async Task<string> CreateGroupKeyAsync(Row row, IReadOnlyList<BoundExpression> cols, ExecutionContext context)
    {
        var keyParts = new List<string>();
        foreach (var c in cols)
        {
            var evaluator = new ExpressionEvaluator(row, context);
            var keyPartValue = await evaluator.EvaluateAsync(c);
            keyParts.Add(keyPartValue?.ToString() ?? "NULL");
        }
        return string.Join("|!|", keyParts);
    }
    private class Grouping
    {
        private readonly List<Row> _rows = new(); private readonly Row _firstRow; private readonly ExecutionContext _context;
        public Grouping(Row first, ExecutionContext context) { _firstRow = first; _context = context; }
        public void Add(Row row) => _rows.Add(row);
        public async Task<Row> ToResultRowAsync(List<BoundSelectItem> selectList, BoundGroupByClause groupBy)
        {
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var firstRowEvaluator = new ExpressionEvaluator(_firstRow, _context);
            foreach (var item in selectList)
            {
                object itemValue;
                if (item.Expression is BoundFunctionCallExpression func && BoundAggregateFunctions.TryGet(func.FunctionName, out _))
                {
                    itemValue = await CalculateAggregateAsync(func);
                }
                else
                {
                    itemValue = await firstRowEvaluator.EvaluateAsync(item.Expression);
                }
                result[item.Alias] = itemValue;
            }
            return new Row(result);
        }
        private async Task<object> CalculateAggregateAsync(BoundFunctionCallExpression func)
        {
            if (func.FunctionName.Equals("COUNT", StringComparison.OrdinalIgnoreCase)) { return _rows.Count; }
            var values = new List<object>();
            foreach (var r in _rows)
            {
                var rowEvaluator = new ExpressionEvaluator(r, _context);
                values.Add(await rowEvaluator.EvaluateAsync(func.Arguments[0]));
            }
            values = values.Where(v => v != null).ToList();
            if (!values.Any()) return null;
            return func.FunctionName.ToUpperInvariant() switch
            {
                "SUM" => values.Sum(v => Convert.ToDecimal(v)),
                "MIN" => values.Min(),
                "MAX" => values.Max(),
                "AVG" => values.Average(v => Convert.ToDouble(v)),
                _ => throw new QueryEngineException($"Aggregate '{func.FunctionName}' not implemented.")
            };
        }
    }
}