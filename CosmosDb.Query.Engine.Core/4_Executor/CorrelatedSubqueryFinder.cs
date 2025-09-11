using CosmosDb.Query.Engine.Binder;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Executor
{
    internal sealed class CorrelatedSubqueryFinder
    {
        private readonly HashSet<string> _outerScopeAliases;

        public CorrelatedSubqueryFinder(HashSet<string> outerScopeAliases)
        {
            _outerScopeAliases = outerScopeAliases;
        }

        public bool IsCorrelated(BoundExpression? expression)
        {
            return expression != null && Visit(expression);
        }

        private bool Visit(BoundExpression? expr)
        {
            if (expr == null) return false;
            return expr switch
            {
                BoundBinaryExpression b => Visit(b.Left) || Visit(b.Right),
                BoundUnaryExpression u => Visit(u.Operand),
                BoundFunctionCallExpression f => f.Arguments.Any(Visit),
                BoundInExpression i => Visit(i.TestExpression) || (i.Subquery != null && IsSubqueryCorrelated(i.Subquery)) || (i.Values?.Any(Visit) ?? false),
                BoundExistsExpression e => IsSubqueryCorrelated(e.Subquery),
                BoundSubqueryExpression s => IsSubqueryCorrelated(s.Subquery),
                BoundCaseExpression c => c.WhenThenClauses.Any(wt => Visit(wt.When) || Visit(wt.Then)) || Visit(c.ElseExpression),
                BoundMemberAccessExpression m => Visit(m.Source),
                _ => false
            };
        }

        private bool IsSubqueryCorrelated(BoundQuery query)
        {
            var usedAliases = new HashSet<string>();
            FindAllAliasesInQuery(query, usedAliases);
            return usedAliases.Overlaps(_outerScopeAliases);
        }

        private void FindAllAliasesInQuery(BoundQuery? query, HashSet<string> aliases)
        {
            if (query == null) return;

            var localAliases = new HashSet<string>();
            if (query.From != null) localAliases.Add(query.From.Alias);
            foreach (var join in query.Joins)
            {
                if (join is BoundStandardJoin sj) localAliases.Add(sj.DataSource.Alias);
                if (join is BoundArrayJoin aj) localAliases.Add(aj.IteratorAlias);
                if (join is BoundApplyNode an) localAliases.Add(an.SubquerySource.Alias);
            }

            var columnFinder = new ColumnAliasFinder(aliases, localAliases);
            columnFinder.VisitQuery(query);
        }

        private class ColumnAliasFinder
        {
            private readonly HashSet<string> _foundOuterAliases;
            private readonly HashSet<string> _localScopeAliases;

            public ColumnAliasFinder(HashSet<string> foundOuterAliases, HashSet<string> localScopeAliases)
            {
                _foundOuterAliases = foundOuterAliases;
                _localScopeAliases = localScopeAliases;
            }

            public void VisitQuery(BoundQuery? query)
            {
                if (query == null) return;
                Visit(query.Where);
                Visit(query.Having);
                if (query.GroupBy != null) foreach (var c in query.GroupBy.Columns) Visit(c);
                if (query.OrderBy != null) foreach (var c in query.OrderBy.Columns) Visit(c.Expression);
                foreach (var s in query.SelectList) Visit(s.Expression);
            }

            private void Visit(BoundExpression? expr)
            {
                if (expr == null) return;
                switch (expr)
                {
                    case BoundColumnExpression c:
                        if (!_localScopeAliases.Contains(c.DataSource.Alias)) { _foundOuterAliases.Add(c.DataSource.Alias); }
                        break;
                    case BoundBinaryExpression b: Visit(b.Left); Visit(b.Right); break;
                    case BoundUnaryExpression u: Visit(u.Operand); break;
                    case BoundFunctionCallExpression f: foreach (var arg in f.Arguments) Visit(arg); break;
                    case BoundSubqueryExpression s: VisitQuery(s.Subquery); break;
                    case BoundMemberAccessExpression m: Visit(m.Source); break;
                }
            }
        }
    }
}