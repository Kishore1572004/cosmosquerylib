using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor.Operators
{
    public sealed class AggregateOperator : IPhysicalOperator
    {
        private readonly IPhysicalOperator _input;
        private readonly BoundGroupByClause _groupBy;
        private readonly List<BoundSelectItem> _selectList;
        private readonly BoundExpression _having;

        public AggregateOperator(IPhysicalOperator i, BoundGroupByClause g, List<BoundSelectItem> s, BoundExpression h)
        {
            _input = i;
            _groupBy = g;
            _selectList = s;
            _having = h;
        }

        public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
        {
            var aggregateExpressions = FindAllAggregateExpressions();

            var groups = new Dictionary<string, Grouping>();
            await foreach (var row in _input.ExecuteAsync(context))
            {
                var key = _groupBy != null ? await CreateGroupKeyAsync(row, _groupBy.Columns, context) : "GLOBAL";
                if (!groups.TryGetValue(key, out var grouping))
                {
                    grouping = new Grouping(row, context);
                    groups[key] = grouping;
                }
                grouping.Add(row);
            }

            foreach (var grouping in groups.Values)
            {
                var computedAggregates = new Dictionary<string, object>();
                foreach (var aggExpr in aggregateExpressions)
                {
                    var key = BoundExpressionKeyGenerator.GenerateKey(aggExpr);
                    if (!computedAggregates.ContainsKey(key))
                    {
                        computedAggregates[key] = await grouping.CalculateAggregateAsync(aggExpr);
                    }
                }

                var groupContextRow = grouping.GetGroupContextRow();

                if (_having != null)
                {
                    var havingEvaluator = new ExpressionEvaluator(groupContextRow, context, computedAggregates);
                    if (await havingEvaluator.EvaluateAsync(_having) is not true)
                    {
                        continue;
                    }
                }

                var projectionEvaluator = new ExpressionEvaluator(groupContextRow, context, computedAggregates);
                var projectedValues = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in _selectList)
                {
                    projectedValues[item.Alias] = await projectionEvaluator.EvaluateAsync(item.Expression);
                }

                yield return new Row(projectedValues);
            }
        }

        private List<BoundFunctionCallExpression> FindAllAggregateExpressions()
        {
            var uniqueAggregates = new Dictionary<string, BoundFunctionCallExpression>();
            var visitor = new AggregateFinderVisitor();
            foreach (var item in _selectList) { visitor.Visit(item.Expression, uniqueAggregates); }
            if (_having != null) { visitor.Visit(_having, uniqueAggregates); }
            return uniqueAggregates.Values.ToList();
        }

        private async Task<string> CreateGroupKeyAsync(Row row, IReadOnlyList<BoundExpression> cols, ExecutionContext context)
        {
            var keyParts = new List<string>();
            var evaluator = new ExpressionEvaluator(row, context);
            foreach (var c in cols)
            {
                keyParts.Add((await evaluator.EvaluateAsync(c))?.ToString() ?? "NULL");
            }
            return string.Join("|!|", keyParts);
        }

        private class AggregateFinderVisitor
        {
            public void Visit(BoundExpression expression, Dictionary<string, BoundFunctionCallExpression> aggregates)
            {
                if (expression is null) return;
                if (expression is BoundFunctionCallExpression func && BoundAggregateFunctions.TryGet(func.FunctionName, out _))
                {
                    aggregates[BoundExpressionKeyGenerator.GenerateKey(func)] = func;
                    return;
                }
                if (expression is BoundBinaryExpression b) { Visit(b.Left, aggregates); Visit(b.Right, aggregates); }
                if (expression is BoundUnaryExpression u) { Visit(u.Operand, aggregates); }
                if (expression is BoundTernaryExpression t) { Visit(t.Condition, aggregates); Visit(t.ThenExpression, aggregates); Visit(t.ElseExpression, aggregates); }
                if (expression is BoundCaseExpression c)
                {
                    foreach (var wt in c.WhenThenClauses) { Visit(wt.When, aggregates); Visit(wt.Then, aggregates); }
                    Visit(c.ElseExpression, aggregates);
                }
            }
        }

        private class Grouping
        {
            private readonly List<Row> _rows = new();
            private readonly Row _firstRow;
            private readonly ExecutionContext _context;
            public Grouping(Row first, ExecutionContext context) { _firstRow = first; _context = context; }
            public void Add(Row row) => _rows.Add(row);
            public Row GetGroupContextRow() => _firstRow;

            public async Task<object> CalculateAggregateAsync(BoundFunctionCallExpression func)
            {
                if (func.FunctionName.Equals("COUNT", StringComparison.OrdinalIgnoreCase))
                {
                    return _rows.Count;
                }

                var values = new List<object>();
                var argument = func.Arguments[0];

                foreach (var r in _rows)
                {
                    var rowEvaluator = new ExpressionEvaluator(r, _context);
                    values.Add(await rowEvaluator.EvaluateAsync(argument));
                }

                values = values.Where(v => v != null).ToList();
                if (!values.Any()) return null;

                var funcName = func.FunctionName.ToUpperInvariant();

                if (funcName is "SUM" or "AVG")
                {
                    var numericValues = new List<decimal>();
                    foreach (var v in values)
                    {
                        // Use decimal.TryParse for robust conversion from numbers or strings.
                        if (decimal.TryParse(v?.ToString(), out var decValue))
                        {
                            numericValues.Add(decValue);
                        }
                    }

                    if (!numericValues.Any()) return null;
                    if (funcName == "SUM") return numericValues.Sum();
                    if (funcName == "AVG") return numericValues.Average();
                }

                if (funcName == "MIN")
                {
                    return values.Aggregate((agg, next) => TypeSafeComparer.Compare(agg, next) < 0 ? agg : next);
                }

                if (funcName == "MAX")
                {
                    return values.Aggregate((agg, next) => TypeSafeComparer.Compare(agg, next) > 0 ? agg : next);
                }

                throw new QueryEngineException($"Aggregate '{func.FunctionName}' not implemented.");
            }
        }
    }
}