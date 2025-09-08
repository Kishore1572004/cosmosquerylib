using CosmosDb.Query.Engine.Binder;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Executor.Operators;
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
        var rowsWithSortKeys = new List<(Row Row, object[] Keys)>();
        await foreach (var row in _input.ExecuteAsync(context))
        {
            var keys = new object[_orderBy.Columns.Count];
            for (int i = 0; i < _orderBy.Columns.Count; i++)
            {
                var evaluator = new ExpressionEvaluator(row, context);
                keys[i] = await evaluator.EvaluateAsync(_orderBy.Columns[i].Expression);
            }
            rowsWithSortKeys.Add((row, keys));
        }

        rowsWithSortKeys.Sort(new RowComparer(_orderBy));

        foreach (var item in rowsWithSortKeys)
        {
            yield return item.Row;
        }
    }

    // MODIFICATION START: The entire RowComparer has been replaced with a self-contained and robust implementation.
    private class RowComparer : IComparer<(Row Row, object[] Keys)>
    {
        private readonly BoundOrderByClause _orderBy;
        public RowComparer(BoundOrderByClause o) => _orderBy = o;

        private static bool IsNumber(object value) =>
            value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;

        public int Compare((Row Row, object[] Keys) x, (Row Row, object[] Keys) y)
        {
            for (int i = 0; i < _orderBy.Columns.Count; i++)
            {
                var orderByExpr = _orderBy.Columns[i];
                var valX = x.Keys[i];
                var valY = y.Keys[i];

                if (valX == null && valY == null) continue;
                if (valX == null) return -1; // SQL standard: NULLs come first in ASC order
                if (valY == null) return 1;

                int comp;
                // If both values are numbers, promote them to decimal for a reliable comparison.
                if (IsNumber(valX) && IsNumber(valY))
                {
                    try
                    {
                        comp = Convert.ToDecimal(valX).CompareTo(Convert.ToDecimal(valY));
                    }
                    catch
                    {
                        // Fallback in case of a very unusual numeric type that can't be converted.
                        comp = valX.ToString().CompareTo(valY.ToString());
                    }
                }
                // Otherwise, use the standard IComparable interface for strings, dates, etc.
                else if (valX is IComparable comparableX)
                {
                    try
                    {
                        // Compare directly, which works for identical types (e.g. string to string)
                        comp = comparableX.CompareTo(valY);
                    }
                    catch (ArgumentException)
                    {
                        // Fallback for non-comparable types (e.g. string to number)
                        comp = valX.ToString().CompareTo(valY.ToString());
                    }
                }
                else
                {
                    // Fallback for types that don't implement IComparable
                    comp = valX.ToString().CompareTo(valY.ToString());
                }

                if (comp != 0)
                {
                    // Invert the comparison result for DESC order
                    return orderByExpr.IsDescending ? -comp : comp;
                }
            }
            return 0;
        }
    }
    // MODIFICATION END
}