// 4_Executor/PredicateSplitter.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Parser;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Executor
{
    public static class PredicateSplitter
    {
        public static (BoundExpression? PushedDown, BoundExpression? Remaining) Split(BoundExpression? expression, HashSet<string> outerAliases)
        {
            if (expression == null)
            {
                return (null, null);
            }

            var allPredicates = Deconstruct(expression);
            var pushedDown = new List<BoundExpression>();
            var remaining = new List<BoundExpression>();

            foreach (var predicate in allPredicates)
            {
                if (CanBePushedDown(predicate))
                {
                    pushedDown.Add(predicate);
                }
                else
                {
                    remaining.Add(predicate);
                }
            }

            return (Reconstruct(pushedDown), Reconstruct(remaining));
        }

        private static bool CanBePushedDown(BoundExpression expression)
        {
            if (ContainsAnySubquery(expression))
            {
                return false;
            }

            if (!CanFunctionsBePushedDown(expression))
            {
                return false;
            }

            return true;
        }

        private static bool ContainsAnySubquery(BoundExpression? expr)
        {
            if (expr == null) return false;

            bool isSubqueryNode = expr is BoundSubqueryExpression or BoundExistsExpression ||
                                    (expr is BoundInExpression i && i.Subquery != null);

            if (isSubqueryNode)
            {
                return true;
            }

            return expr switch
            {
                BoundBinaryExpression b => ContainsAnySubquery(b.Left) || ContainsAnySubquery(b.Right),
                BoundUnaryExpression u => ContainsAnySubquery(u.Operand),
                BoundFunctionCallExpression f => f.Arguments.Any(ContainsAnySubquery),
                BoundCaseExpression c => c.WhenThenClauses.Any(wt => ContainsAnySubquery(wt.When) || ContainsAnySubquery(wt.Then)) || ContainsAnySubquery(c.ElseExpression),
                BoundMemberAccessExpression m => ContainsAnySubquery(m.Source),

                // =========================================================================
                // THE FIX: Renamed the variable from 'i' to 'inExpr' to resolve the scope conflict.
                // =========================================================================
                BoundInExpression inExpr => ContainsAnySubquery(inExpr.TestExpression) || (inExpr.Values?.Any(ContainsAnySubquery) ?? false),

                _ => false
            };
        }

        private static bool CanFunctionsBePushedDown(BoundExpression? expression)
        {
            return expression switch
            {
                null => true,
                BoundFunctionCallExpression func => !InMemoryFunctions.IsInMemoryOnly(func.FunctionName),
                BoundBinaryExpression b => CanFunctionsBePushedDown(b.Left) && CanFunctionsBePushedDown(b.Right),
                BoundUnaryExpression u => CanFunctionsBePushedDown(u.Operand),
                BoundCaseExpression c => c.WhenThenClauses.All(wt => CanFunctionsBePushedDown(wt.When) && CanFunctionsBePushedDown(wt.Then)) && CanFunctionsBePushedDown(c.ElseExpression),
                BoundMemberAccessExpression m => CanFunctionsBePushedDown(m.Source),
                _ => true
            };
        }

        private static List<BoundExpression> Deconstruct(BoundExpression e) => e is BoundBinaryExpression { Operator: TokenType.KeywordAnd } b ? Deconstruct(b.Left).Concat(Deconstruct(b.Right)).ToList() : new() { e };
        private static BoundExpression? Reconstruct(List<BoundExpression> preds) => preds.Any() ? preds.Aggregate((curr, next) => new BoundBinaryExpression(curr, TokenType.KeywordAnd, next)) : null;
    }
}