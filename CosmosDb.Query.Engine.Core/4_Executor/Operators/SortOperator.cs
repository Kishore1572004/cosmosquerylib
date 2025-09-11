using CosmosDb.Query.Engine.Binder;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor.Operators
{
    public sealed class SortOperator : IPhysicalOperator
    {
        private readonly IPhysicalOperator _input;
        private readonly BoundOrderByClause _orderBy;
        private readonly List<BoundSelectItem> _selectList;

        public SortOperator(IPhysicalOperator i, BoundOrderByClause o, List<BoundSelectItem> s)
        {
            _input = i; _orderBy = o; _selectList = s;
        }

        public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
        {
            // Create a map from a SELECT expression's canonical key to its alias.
            // This allows us to find the pre-computed value in post-aggregate sorts.
            var expressionToAliasMap = new Dictionary<string, string>();
            foreach (var item in _selectList)
            {
                expressionToAliasMap[BoundExpressionKeyGenerator.GenerateKey(item.Expression)] = item.Alias;
            }

            var rowsWithSortKeys = new List<(Row Row, object[] Keys)>();
            await foreach (var row in _input.ExecuteAsync(context))
            {
                var keys = new object[_orderBy.Columns.Count];
                var evaluator = new ExpressionEvaluator(row, context);

                for (int i = 0; i < _orderBy.Columns.Count; i++)
                {
                    var orderByExpression = _orderBy.Columns[i].Expression;
                    var key = BoundExpressionKeyGenerator.GenerateKey(orderByExpression);

                    // Check if the ORDER BY expression was already computed in the SELECT list.
                    if (expressionToAliasMap.TryGetValue(key, out var alias))
                    {
                        // If yes, use the pre-computed value directly from the row.
                        keys[i] = row[alias];
                    }
                    else
                    {
                        // If no, evaluate the expression (e.g., ORDER BY a column not in SELECT).
                        keys[i] = await evaluator.EvaluateAsync(orderByExpression);
                    }
                }
                rowsWithSortKeys.Add((row, keys));
            }

            rowsWithSortKeys.Sort(new RowComparer(_orderBy));

            foreach (var item in rowsWithSortKeys)
            {
                yield return item.Row;
            }
        }

        private class RowComparer : IComparer<(Row Row, object[] Keys)>
        {
            private readonly BoundOrderByClause _orderBy;
            public RowComparer(BoundOrderByClause o) => _orderBy = o;

            public int Compare((Row Row, object[] Keys) x, (Row Row, object[] Keys) y)
            {
                for (int i = 0; i < _orderBy.Columns.Count; i++)
                {
                    int comp = TypeSafeComparer.Compare(x.Keys[i], y.Keys[i]);
                    if (comp != 0)
                    {
                        return _orderBy.Columns[i].IsDescending ? -comp : comp;
                    }
                }
                return 0;
            }
        }
    }
}