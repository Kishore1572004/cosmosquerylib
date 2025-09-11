using CosmosDb.Query.Engine.Binder;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Optimizer
{
    public static class AliasFinder
    {
        public static (BoundExpression? PushedDown, BoundExpression? Remaining) ExtractFiltersForAlias(string alias, BoundExpression? originalWhere)
        {
            if (originalWhere == null) { return (null, null); }
            var pushedDownPredicates = new List<BoundExpression>();
            var remainingPredicates = new List<BoundExpression>();
            var allPredicates = Deconstruct(originalWhere);
            foreach (var predicate in allPredicates)
            {
                var usedAliases = FindAliases(predicate);
                if (usedAliases.Count == 1 && usedAliases.Contains(alias)) { pushedDownPredicates.Add(predicate); }
                else { remainingPredicates.Add(predicate); }
            }
            return (Reconstruct(pushedDownPredicates), Reconstruct(remainingPredicates));
        }

        private static HashSet<string> FindAliases(BoundExpression expr) { var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase); FindInternal(expr, set); return set; }

        private static void FindInternal(BoundExpression? expr, HashSet<string> aliases)
        {
            if (expr is null) return;
            switch (expr)
            {
                case BoundColumnExpression c when c.DataSource != null: aliases.Add(c.DataSource.Alias); break;
                case BoundBinaryExpression b: FindInternal(b.Left, aliases); FindInternal(b.Right, aliases); break;
                case BoundUnaryExpression u: FindInternal(u.Operand, aliases); break;
                case BoundFunctionCallExpression f: foreach (var arg in f.Arguments) { FindInternal(arg, aliases); } break;
                case BoundInExpression i: FindInternal(i.TestExpression, aliases); if (i.Values != null) { foreach (var v in i.Values) { FindInternal(v, aliases); } } break;
                case BoundMemberAccessExpression m: FindInternal(m.Source, aliases); break;
            }
        }

        private static List<BoundExpression> Deconstruct(BoundExpression e) => e is BoundBinaryExpression { Operator: Parser.TokenType.KeywordAnd } b ? Deconstruct(b.Left).Concat(Deconstruct(b.Right)).ToList() : new() { e };
        private static BoundExpression? Reconstruct(List<BoundExpression> preds) => preds.Any() ? preds.Aggregate((curr, next) => new BoundBinaryExpression(curr, Parser.TokenType.KeywordAnd, next)) : null;
    }
}