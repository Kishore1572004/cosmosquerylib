using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Parser;

namespace CosmosDb.Query.Engine.Executor;

/// <summary>
/// Splits a WHERE clause into two parts:
/// 1. Predicates that can be pushed down to Cosmos DB.
/// 2. Predicates that must be evaluated in-memory (e.g., custom functions).
/// </summary>
public static class PredicateSplitter
{
    public static (BoundExpression PushedDown, BoundExpression Remaining) Split(BoundExpression expression)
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
        return expression switch
        {
            BoundFunctionCallExpression func => !InMemoryFunctions.IsInMemoryOnly(func.FunctionName),
            BoundBinaryExpression b => CanBePushedDown(b.Left) && CanBePushedDown(b.Right),
            BoundUnaryExpression u => CanBePushedDown(u.Operand),
            BoundCaseExpression c => c.WhenThenClauses.All(wt => CanBePushedDown(wt.When) && CanBePushedDown(wt.Then)) && CanBePushedDown(c.ElseExpression),
            _ => true // Literals, Columns, IN lists, etc., are considered pushable by default.
        };
    }

    private static List<BoundExpression> Deconstruct(BoundExpression e) => e is BoundBinaryExpression { Operator: TokenType.KeywordAnd } b ? Deconstruct(b.Left).Concat(Deconstruct(b.Right)).ToList() : new() { e };
    private static BoundExpression Reconstruct(List<BoundExpression> preds) => preds.Any() ? preds.Aggregate((curr, next) => new BoundBinaryExpression(curr, TokenType.KeywordAnd, next)) : null;
}