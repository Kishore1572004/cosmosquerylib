using CosmosDb.Query.Engine.Binder;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor
{
    /// <summary>
    /// Creates a deep copy of a Bound Tree, replacing any expression that depends
    /// on an outer row with a literal value of its evaluated result.
    /// </summary>
    public sealed class CorrelatedValueInjector
    {
        private readonly Row _outerRow;
        private readonly ExecutionContext _context;
        private readonly HashSet<string> _outerScopeAliases;

        public CorrelatedValueInjector(Row outerRow, ExecutionContext context)
        {
            _outerRow = outerRow;
            _context = context;
            // Get the aliases from the outer row (e.g., 'a' from 'a.Document').
            _outerScopeAliases = new HashSet<string>(outerRow.Values.Keys.Select(k => k.Split('.')[0]));
        }

        public async Task<BoundNode> VisitAsync(BoundNode node)
        {
            return node switch
            {
                BoundQuery q => await VisitQueryAsync(q),
                BoundExpression e => await VisitExpressionAsync(e),
                _ => node
            };
        }

        private async Task<BoundQuery> VisitQueryAsync(BoundQuery query)
        {
            BoundDataSource newFrom = query.From!;
            if (query.From is BoundArrayIteratorSource arrayIter)
            {
                var newSourceExpression = (BoundExpression)await VisitExpressionAsync(arrayIter.Source);
                newFrom = new BoundArrayIteratorSource(arrayIter.Alias, newSourceExpression);
            }

            var newJoins = new List<BoundJoin>();
            foreach (var join in query.Joins) { newJoins.Add((BoundJoin)await VisitJoinAsync(join)); }

            var newSelectListTasks = query.SelectList.Select(async item => new BoundSelectItem((BoundExpression)await VisitExpressionAsync(item.Expression), item.Alias));
            var newWhere = query.Where != null ? (BoundExpression)await VisitExpressionAsync(query.Where) : null;

            // Other clauses like GroupBy, OrderBy, etc., are less likely to be correlated in this engine's scope
            // but a full implementation would visit them too.

            return new BoundQuery
            {
                SelectList = (await Task.WhenAll(newSelectListTasks)).ToList(),
                From = newFrom,
                Joins = newJoins,
                Where = newWhere,
                LetClauses = query.LetClauses, // Assuming LETs are not correlated for now
                GroupBy = query.GroupBy,
                Having = query.Having,
                OrderBy = query.OrderBy,
                Top = query.Top,
                Limit = query.Limit,
                Offset = query.Offset,
                IsSelectValue = query.IsSelectValue,
                IsDistinct = query.IsDistinct,
                ForJson = query.ForJson,
                IsUnionAll = query.IsUnionAll,
                Union = query.Union,
            };
        }

        private async Task<BoundJoin> VisitJoinAsync(BoundJoin join)
        {
            if (join is BoundStandardJoin sj && sj.OnExpression != null)
            {
                return new BoundStandardJoin(sj.JoinType, sj.DataSource, (BoundExpression)await VisitExpressionAsync(sj.OnExpression));
            }
            return join;
        }

        private async Task<BoundNode> VisitExpressionAsync(BoundExpression expr)
        {
            // If this expression (or any part of it) depends on the outer scope,
            // evaluate it now and replace the entire expression with its literal value.
            if (IsCorrelated(expr))
            {
                var evaluator = new ExpressionEvaluator(_outerRow, _context);
                var value = await evaluator.EvaluateAsync(expr);
                return new BoundLiteralExpression(value);
            }

            // If not correlated, just reconstruct the expression tree with visited children.
            return expr switch
            {
                BoundBinaryExpression b => new BoundBinaryExpression((BoundExpression)await VisitExpressionAsync(b.Left), b.Operator, (BoundExpression)await VisitExpressionAsync(b.Right)),
                BoundUnaryExpression u => new BoundUnaryExpression(u.Operator, (BoundExpression)await VisitExpressionAsync(u.Operand)),
                BoundFunctionCallExpression f => new BoundFunctionCallExpression(f.FunctionName, (await Task.WhenAll(f.Arguments.Select(arg => VisitExpressionAsync(arg)))).Select(a => (BoundExpression)a).ToList(), f.DataType),
                BoundMemberAccessExpression m => new BoundMemberAccessExpression((BoundExpression)await VisitExpressionAsync(m.Source), m.MemberName),
                BoundSubqueryExpression s => new BoundSubqueryExpression((BoundQuery)await VisitQueryAsync(s.Subquery)),
                _ => expr // Literals, non-correlated columns, etc., remain unchanged.
            };
        }

        private bool IsCorrelated(BoundExpression expr)
        {
            var aliases = new HashSet<string>();
            FindUsedAliases(expr, aliases);
            // An expression is correlated if it uses any alias defined in the outer scope.
            return aliases.Overlaps(_outerScopeAliases);
        }

        private void FindUsedAliases(BoundExpression expr, HashSet<string> aliases)
        {
            if (expr is null) return;
            switch (expr)
            {
                case BoundColumnExpression c: aliases.Add(c.DataSource.Alias); break;
                case BoundBinaryExpression b: FindUsedAliases(b.Left, aliases); FindUsedAliases(b.Right, aliases); break;
                case BoundUnaryExpression u: FindUsedAliases(u.Operand, aliases); break;
                case BoundFunctionCallExpression f: foreach (var arg in f.Arguments) { FindUsedAliases(arg, aliases); } break;
                case BoundMemberAccessExpression m: FindUsedAliases(m.Source, aliases); break;
                    // Add other expression types as needed
            }
        }
    }
}