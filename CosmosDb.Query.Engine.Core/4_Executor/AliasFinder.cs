using CosmosDb.Query.Engine.Binder;

namespace CosmosDb.Query.Engine.Optimizer;

public static class AliasFinder
{
    public static (BoundExpression PushedDown, BoundExpression Remaining) ExtractFiltersForAlias(string alias, BoundExpression originalWhere)
    {
        if (originalWhere == null) { return (null, null); }
        var pushedDownPredicates = new List<BoundExpression>();
        var remainingPredicates = new List<BoundExpression>();
        var allPredicates = Deconstruct(originalWhere);
        foreach (var predicate in allPredicates)
        {
            var usedAliases = FindAliases(predicate);
            if (usedAliases.Count == 1 && string.Equals(usedAliases.First(), alias, StringComparison.OrdinalIgnoreCase)) { pushedDownPredicates.Add(predicate); }
            else { remainingPredicates.Add(predicate); }
        }
        return (Reconstruct(pushedDownPredicates), Reconstruct(remainingPredicates));
    }

    public static (BoundExpression JoinCondition, BoundExpression RemainingFilter) ExtractJoinCondition(
        HashSet<string> leftAliases,
        string rightAlias,
        BoundExpression originalWhere)
    {
        if (originalWhere == null) { return (null, null); }

        var joinPredicates = new List<BoundExpression>();
        var remainingPredicates = new List<BoundExpression>();
        var allPredicates = Deconstruct(originalWhere);

        foreach (var predicate in allPredicates)
        {
            var usedAliases = FindAliases(predicate);

            // MODIFIED: Corrected the call to .Contains(). The HashSet already knows to be case-insensitive.
            if (usedAliases.Contains(rightAlias) && usedAliases.Overlaps(leftAliases))
            {
                usedAliases.Remove(rightAlias);
                if (usedAliases.IsSubsetOf(leftAliases))
                {
                    joinPredicates.Add(predicate);
                }
                else
                {
                    remainingPredicates.Add(predicate);
                }
            }
            else
            {
                remainingPredicates.Add(predicate);
            }
        }
        return (Reconstruct(joinPredicates), Reconstruct(remainingPredicates));
    }

    private static HashSet<string> FindAliases(BoundExpression expr) { var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase); FindInternal(expr, set); return set; }

    private static void FindInQuery(BoundQuery query, HashSet<string> aliases)
    {
        if (query == null) return;
        if (query.From != null) { aliases.Add(query.From.Alias); if (query.From is BoundSubquerySource bss) { FindInQuery(bss.Subquery, aliases); } }
        foreach (var join in query.Joins)
        {
            if (join is BoundStandardJoin sj) { aliases.Add(sj.DataSource.Alias); if (sj.DataSource is BoundSubquerySource sjs) FindInQuery(sjs.Subquery, aliases); }
            if (join is BoundArrayJoin aj) { aliases.Add(aj.IteratorAlias); }
            if (join is BoundApplyNode an) { aliases.Add(an.SubquerySource.Alias); FindInQuery(an.SubquerySource.Subquery, aliases); }
        }
        FindInternal(query.Where, aliases); FindInternal(query.Having, aliases);
        if (query.GroupBy != null) foreach (var c in query.GroupBy.Columns) FindInternal(c, aliases);
        if (query.OrderBy != null) foreach (var c in query.OrderBy.Columns) FindInternal(c.Expression, aliases);
        foreach (var s in query.SelectList) FindInternal(s.Expression, aliases);
        FindInQuery(query.Union, aliases);
    }

    private static void FindInternal(BoundExpression expr, HashSet<string> aliases)
    {
        if (expr is null) return;
        switch (expr)
        {
            case BoundColumnExpression c when c.DataSource != null: aliases.Add(c.DataSource.Alias); break;
            case BoundBinaryExpression b: FindInternal(b.Left, aliases); FindInternal(b.Right, aliases); break;
            case BoundUnaryExpression u: FindInternal(u.Operand, aliases); break;
            case BoundFunctionCallExpression f: foreach (var arg in f.Arguments) { FindInternal(arg, aliases); } break;
            case BoundInExpression i: FindInternal(i.TestExpression, aliases); if (i.Values != null) { foreach (var v in i.Values) { FindInternal(v, aliases); } } if (i.Subquery != null) { FindInQuery(i.Subquery, aliases); } break;
            case BoundExistsExpression e: if (e.Subquery != null) { FindInQuery(e.Subquery, aliases); } break;
            case BoundSubqueryExpression s: if (s.Subquery != null) { FindInQuery(s.Subquery, aliases); } break;
            case BoundCaseExpression cs: foreach (var wt in cs.WhenThenClauses) { FindInternal(wt.When, aliases); FindInternal(wt.Then, aliases); } FindInternal(cs.ElseExpression, aliases); break;
        }
    }

    private static List<BoundExpression> Deconstruct(BoundExpression e) => e is BoundBinaryExpression { Operator: Parser.TokenType.KeywordAnd } b ? Deconstruct(b.Left).Concat(Deconstruct(b.Right)).ToList() : new() { e };
    private static BoundExpression Reconstruct(List<BoundExpression> preds) => preds.Any() ? preds.Aggregate((curr, next) => new BoundBinaryExpression(curr, Parser.TokenType.KeywordAnd, next)) : null;
}