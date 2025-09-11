// 2_Binder/Binder.cs
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser; // <-- IMPORTANT: Using the parser's namespace to see the AST nodes
using System;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Binder
{
    // NOTE: All AST Node definitions (AstNode, SelectStatementNode, etc.) have been moved back to the 1_Praser.cs file,
    // where they correctly belong. This file now only contains Bound Tree definitions.

    #region --- Bound Node Definitions & Function Registries ---
    public record FunctionSignature(Type ReturnType, params Type[] ArgumentTypes);
    public static class BoundScalarFunctions
    {
        private static readonly Dictionary<string, FunctionSignature> Functions = new(StringComparer.OrdinalIgnoreCase)
        {
            { "STRINGTONUMBER", new(typeof(double), typeof(string)) }, { "STRINGTOBOOL", new(typeof(bool), typeof(string)) }, { "STRINGTOOBJECT", new(typeof(object), typeof(string)) },
            { "IS_DEFINED", new(typeof(bool), typeof(object)) }, { "IS_STRING", new(typeof(bool), typeof(object)) }, { "IS_NUMBER", new(typeof(bool), typeof(object)) },
            { "IS_NULL", new(typeof(bool), typeof(object)) }, { "IS_OBJECT", new(typeof(bool), typeof(object)) }, { "IS_ARRAY", new(typeof(bool), typeof(object)) },
            { "IS_BOOL", new(typeof(bool), typeof(object)) }, { "IS_PRIMITIVE", new(typeof(bool), typeof(object)) },
            { "CONTAINS", new(typeof(bool), typeof(string), typeof(string)) }, { "STARTSWITH", new(typeof(bool), typeof(string), typeof(string)) },
            { "ENDSWITH", new(typeof(bool), typeof(string), typeof(string)) }, { "LOWER", new(typeof(string), typeof(string)) }, { "UPPER", new(typeof(string), typeof(string)) },
            { "SUBSTR", new(typeof(string), typeof(string), typeof(int), typeof(int)) },
            { "ARRAY_CONTAINS", new(typeof(bool), typeof(object), typeof(object)) }, { "ARRAY_LENGTH", new(typeof(int), typeof(object)) }, { "ARRAY_TO_STRING", new(typeof(string), typeof(object), typeof(string)) },
            { "ST_DISTANCE", new(typeof(double), typeof(object), typeof(object)) }, { "GETCURRENTDATETIME", new(typeof(string)) },
            { "ISNULL", new(typeof(object), typeof(object), typeof(object)) }, { "JSON_QUERY", new(typeof(object), typeof(object)) },
            { "DateTimeDiff", new(typeof(long), typeof(string), typeof(string), typeof(string)) }
        };
        public static bool TryGet(string name, out FunctionSignature sig) => Functions.TryGetValue(name, out sig);
    }
    public static class BoundAggregateFunctions
    {
        private static readonly Dictionary<string, FunctionSignature> Aggs = new(StringComparer.OrdinalIgnoreCase)
        {
            { "COUNT", new(typeof(int), typeof(object)) }, { "SUM", new(typeof(long), typeof(long)) }, { "MIN", new(typeof(object), typeof(object)) },
            { "MAX", new(typeof(object), typeof(object)) }, { "AVG", new(typeof(double), typeof(double)) }, { "STRING_AGG", new(typeof(string), typeof(string), typeof(string)) }
        };
        public static bool TryGet(string name, out FunctionSignature sig) => Aggs.TryGetValue(name, out sig);
    }
    public abstract class BoundNode { }
    public sealed class BoundQuery : BoundNode { public bool IsSelectValue { get; set; } public bool IsDistinct { get; set; } public int? Top { get; set; } public List<BoundSelectItem> SelectList { get; set; } = new(); public BoundDataSource? From { get; set; } public List<BoundJoin> Joins { get; set; } = new(); public List<BoundLetClause> LetClauses { get; set; } = new(); public BoundExpression? Where { get; set; } public BoundGroupByClause? GroupBy { get; set; } public BoundExpression? Having { get; set; } public BoundOrderByClause? OrderBy { get; set; } public int? Offset { get; set; } public int? Limit { get; set; } public BoundQuery? Union { get; set; } public bool IsUnionAll { get; set; } public bool ForJson { get; set; } }
    public sealed class BoundSelectItem : BoundNode { public BoundExpression Expression { get; } public string? Alias { get; } public BoundSelectItem(BoundExpression expression, string? alias) { Expression = expression; Alias = alias; } }
    public abstract class BoundExpression : BoundNode { public Type? DataType { get; set; } }
    public sealed class BoundBinaryExpression : BoundExpression { public BoundExpression Left { get; } public TokenType Operator { get; } public BoundExpression Right { get; } public BoundBinaryExpression(BoundExpression left, TokenType op, BoundExpression right) { Left = left; Operator = op; Right = right; } }
    public sealed class BoundUnaryExpression : BoundExpression { public TokenType Operator { get; } public BoundExpression Operand { get; } public BoundUnaryExpression(TokenType op, BoundExpression operand) { Operator = op; Operand = operand; } }
    public sealed class BoundTernaryExpression : BoundExpression { public BoundExpression Condition { get; } public BoundExpression ThenExpression { get; } public BoundExpression ElseExpression { get; } public BoundTernaryExpression(BoundExpression condition, BoundExpression thenExpr, BoundExpression elseExpr) { Condition = condition; ThenExpression = thenExpr; ElseExpression = elseExpr; } }
    public sealed class BoundMemberAccessExpression : BoundExpression { public BoundExpression Source { get; } public string MemberName { get; } public BoundMemberAccessExpression(BoundExpression source, string memberName) { Source = source; MemberName = memberName; } }
    public sealed class BoundInExpression : BoundExpression { public BoundExpression TestExpression { get; } public bool IsNotIn { get; } public IReadOnlyList<BoundExpression>? Values { get; } public BoundQuery? Subquery { get; } public BoundInExpression(BoundExpression testExpression, bool isNotIn, IReadOnlyList<BoundExpression>? values, BoundQuery? subquery) { TestExpression = testExpression; IsNotIn = isNotIn; Values = values; Subquery = subquery; } }
    public sealed class BoundExistsExpression : BoundExpression { public BoundQuery Subquery { get; } public BoundExistsExpression(BoundQuery subquery) { Subquery = subquery; } }
    public sealed class BoundBetweenExpression : BoundExpression { public BoundExpression TestExpression { get; } public BoundExpression LowerBound { get; } public BoundExpression UpperBound { get; } public BoundBetweenExpression(BoundExpression test, BoundExpression lower, BoundExpression upper) { TestExpression = test; LowerBound = lower; UpperBound = upper; DataType = typeof(bool); } }
    public sealed class BoundLikeExpression : BoundExpression { public BoundExpression Left { get; } public BoundExpression Pattern { get; } public BoundLikeExpression(BoundExpression left, BoundExpression pattern) { Left = left; Pattern = pattern; DataType = typeof(bool); } }
    public sealed class BoundIsNullExpression : BoundExpression { public BoundExpression Expression { get; } public bool IsNot { get; } public BoundIsNullExpression(BoundExpression expression, bool isNot) { Expression = expression; IsNot = isNot; DataType = typeof(bool); } }
    public sealed class BoundCaseExpression : BoundExpression { public IReadOnlyList<BoundWhenThenClause> WhenThenClauses { get; } public BoundExpression? ElseExpression { get; } public BoundCaseExpression(IReadOnlyList<BoundWhenThenClause> whenThenClauses, BoundExpression? elseExpression) { WhenThenClauses = whenThenClauses; ElseExpression = elseExpression; } }
    public sealed class BoundWhenThenClause : BoundNode { public BoundExpression When { get; } public BoundExpression Then { get; } public BoundWhenThenClause(BoundExpression when, BoundExpression then) { When = when; Then = then; } }
    public sealed class BoundColumnExpression : BoundExpression { public string Path { get; } public BoundDataSource DataSource { get; } public BoundColumnExpression(string path, BoundDataSource dataSource) { Path = path; DataSource = dataSource; } }
    public sealed class BoundFunctionCallExpression : BoundExpression { public string FunctionName { get; } public IReadOnlyList<BoundExpression> Arguments { get; } public BoundFunctionCallExpression(string name, IReadOnlyList<BoundExpression> args, Type returnType) { FunctionName = name; Arguments = args; DataType = returnType; } }
    public sealed class BoundLiteralExpression : BoundExpression { public object? Value { get; } public BoundLiteralExpression(object? value) { Value = value; DataType = value?.GetType() ?? typeof(object); } }
    public sealed class BoundJsonObjectExpression : BoundExpression { public IReadOnlyDictionary<string, BoundExpression> Properties { get; } public BoundJsonObjectExpression(IReadOnlyDictionary<string, BoundExpression> properties) { Properties = properties; DataType = typeof(object); } }
    public sealed class BoundArrayExpression : BoundExpression { public IReadOnlyList<BoundExpression> Elements { get; } public BoundArrayExpression(IReadOnlyList<BoundExpression> elements) { Elements = elements; DataType = typeof(object[]); } }
    public sealed class BoundSubqueryExpression : BoundExpression { public BoundQuery Subquery { get; } public BoundSubqueryExpression(BoundQuery subquery) { Subquery = subquery; } }
    public sealed class BoundIndexExpression : BoundExpression { public BoundExpression Source { get; } public BoundExpression Index { get; } public BoundIndexExpression(BoundExpression source, BoundExpression index) { Source = source; Index = index; } }
    public sealed class BoundQuantifiedExpression : BoundExpression { public BoundExpression Left { get; } public TokenType Operator { get; } public TokenType Quantifier { get; } public BoundQuery Subquery { get; } public BoundQuantifiedExpression(BoundExpression left, TokenType op, TokenType quantifier, BoundQuery subquery) { Left = left; Operator = op; Quantifier = quantifier; Subquery = subquery; DataType = typeof(bool); } }
    public abstract class BoundDataSource : BoundNode { public string Alias { get; } protected BoundDataSource(string alias) { Alias = alias; } }
    public class BoundTableSource : BoundDataSource { public string TableName { get; } public BoundTableSource(string tableName, string alias) : base(alias) { TableName = tableName; } }
    public sealed class BoundArrayIteratorSource : BoundDataSource { public BoundExpression Source { get; set; } public BoundArrayIteratorSource(string alias, BoundExpression source) : base(alias) { Source = source; } }
    public sealed class BoundSubquerySource : BoundDataSource { public BoundQuery Subquery { get; set; } public BoundSubquerySource(BoundQuery subquery, string alias) : base(alias) { Subquery = subquery; } }
    public sealed class BoundLetDataSource : BoundDataSource { public BoundExpression Source { get; } public BoundLetDataSource(string alias, BoundExpression source) : base(alias) { Source = source; } }
    public abstract class BoundJoin : BoundNode { }
    public sealed class BoundStandardJoin : BoundJoin { public string JoinType { get; set; } public BoundDataSource DataSource { get; set; } public BoundExpression? OnExpression { get; set; } public BoundStandardJoin(string joinType, BoundDataSource dataSource, BoundExpression? onExpression) { JoinType = joinType; DataSource = dataSource; OnExpression = onExpression; } }
    public sealed class BoundArrayJoin : BoundJoin { public string IteratorAlias { get; } public BoundExpression ArraySource { get; } public BoundArrayJoin(string iteratorAlias, BoundExpression arraySource) { IteratorAlias = iteratorAlias; ArraySource = arraySource; } }
    public sealed class BoundApplyNode : BoundJoin { public string JoinType { get; } public BoundSubquerySource SubquerySource { get; } public BoundApplyNode(string joinType, BoundSubquerySource subquerySource) { JoinType = joinType; SubquerySource = subquerySource; } }
    public sealed class BoundGroupByClause : BoundNode { public IReadOnlyList<BoundExpression> Columns { get; } public BoundGroupByClause(IReadOnlyList<BoundExpression> columns) { Columns = columns; } }
    public sealed class BoundOrderByClause : BoundNode { public IReadOnlyList<BoundOrderByExpression> Columns { get; } public BoundOrderByClause(IReadOnlyList<BoundOrderByExpression> columns) { Columns = columns; } }
    public sealed class BoundOrderByExpression : BoundNode { public BoundExpression Expression { get; } public bool IsDescending { get; } public BoundOrderByExpression(BoundExpression expression, bool isDescending) { Expression = expression; IsDescending = isDescending; } }
    public sealed class BoundLetClause : BoundNode { public string Alias { get; } public BoundExpression Expression { get; } public BoundLetClause(string alias, BoundExpression expression) { Alias = alias; Expression = expression; } }
    #endregion

    #region --- Scope Class ---
    public sealed class Scope
    {
        private readonly Scope? _parent;
        private readonly Dictionary<string, BoundDataSource> _sources = new(StringComparer.OrdinalIgnoreCase);
        public int DataSourceCount => _sources.Count + (_parent?.DataSourceCount ?? 0);
        public Scope(Scope? p = null) => _parent = p;
        public IEnumerable<string> GetAllAliases()
        {
            var all = _sources.Keys.AsEnumerable();
            if (_parent != null)
            {
                all = all.Concat(_parent.GetAllAliases());
            }
            return all;
        }
        public void AddDataSource(BoundDataSource s) { if (ContainsAlias(s.Alias)) { throw new QueryEngineException($"The table alias '{s.Alias}' was specified more than once."); } _sources[s.Alias] = s; }
        public BoundDataSource ResolveDataSource(string? alias) { if (alias == null) { if (DataSourceCount == 1) { return _sources.Any() ? _sources.Values.First() : _parent.ResolveDataSource(null); } throw new QueryEngineException("Cannot resolve data source for an unqualified column because the scope does not contain exactly one source."); } if (_sources.TryGetValue(alias, out var s)) { return s; } if (_parent != null) { return _parent.ResolveDataSource(alias); } throw new QueryEngineException($"The table alias '{alias}' is not defined in the FROM clause or is out of scope."); }
        public bool ContainsAlias(string alias) => _sources.ContainsKey(alias) || (_parent?.ContainsAlias(alias) ?? false);
    }
    #endregion

    #region --- Binder Class ---
    public sealed class Binder
    {
        public BoundQuery Bind(AstNode node)
        {
            if (node is SelectStatementNode s) { return BindSelectStatement(s); }
            throw new QueryEngineException("Only SELECT statements are supported at the top level.");
        }

        private BoundQuery BindSelectStatement(SelectStatementNode ast, Scope? parentScope = null)
        {
            var query = new BoundQuery();
            var scope = new Scope(parentScope);

            if (ast.FromSource != null) { query.From = BindFromSource(ast.FromSource, scope); }

            foreach (var joinNode in ast.Joins) { query.Joins.Add(BindJoin(joinNode, scope)); }

            query.LetClauses = ast.LetClauses.Select(let => BindLetClause(let, scope)).ToList();
            foreach (var letClause in query.LetClauses) { scope.AddDataSource(new BoundLetDataSource(letClause.Alias, letClause.Expression)); }

            bool isGroupingQuery = ast.GroupBy != null || ast.SelectList.Any(s => s.Expression is FunctionCallExpressionNode f && BoundAggregateFunctions.TryGet(f.FunctionName, out _));

            query.Where = ast.Where != null ? BindExpression(ast.Where, scope, isWhereClause: true) : null;

            query.SelectList = ast.SelectList.Select(s => BindSelectItem(s, scope, isGroupingQuery, ast.IsSelectValue)).ToList();
            var selectListAliasMap = query.SelectList.Where(s => !string.IsNullOrEmpty(s.Alias)).ToDictionary(s => s.Alias!, s => s.Expression, StringComparer.OrdinalIgnoreCase);

            if (ast.GroupBy != null)
            {
                var boundGroupByColumns = new List<BoundExpression>();
                foreach (var groupByCol in ast.GroupBy.Columns)
                {
                    if (groupByCol is ColumnExpressionNode colNode && selectListAliasMap.TryGetValue(colNode.Name, out var selectExpr))
                    {
                        boundGroupByColumns.Add(selectExpr);
                    }
                    else
                    {
                        boundGroupByColumns.Add(BindExpression(groupByCol, scope, isAggregating: isGroupingQuery));
                    }
                }
                query.GroupBy = new BoundGroupByClause(boundGroupByColumns);
            }

            query.Having = ast.Having != null ? BindExpression(ast.Having, scope, allowAggregates: true, isAggregating: true) : null;

            if (ast.OrderBy != null)
            {
                var boundOrderByColumns = new List<BoundOrderByExpression>();
                foreach (var orderByCol in ast.OrderBy.Columns)
                {
                    BoundExpression boundExpr;
                    if (orderByCol.Expression is ColumnExpressionNode colNode && selectListAliasMap.TryGetValue(colNode.Name, out var selectExpr)) { boundExpr = selectExpr; }
                    else { boundExpr = BindExpression(orderByCol.Expression, scope, allowAggregates: true, isAggregating: true); }
                    boundOrderByColumns.Add(new BoundOrderByExpression(boundExpr, orderByCol.IsDescending));
                }
                query.OrderBy = new BoundOrderByClause(boundOrderByColumns);
            }

            if (ast.OffsetLimit != null) { if (ast.Top.HasValue) { throw new QueryEngineException("TOP cannot be used with OFFSET LIMIT."); } if (query.OrderBy == null) { throw new QueryEngineException("OFFSET LIMIT can only be used with an ORDER BY clause."); } var boundOffset = BindExpression(ast.OffsetLimit.Offset, scope); if (boundOffset is not BoundLiteralExpression { Value: int offsetVal } || offsetVal < 0) { throw new QueryEngineException("OFFSET value must be a non-negative integer literal."); } query.Offset = offsetVal; var boundLimit = BindExpression(ast.OffsetLimit.Limit, scope); if (boundLimit is not BoundLiteralExpression { Value: int limitVal } || limitVal < 0) { throw new QueryEngineException("LIMIT value must be a non-negative integer literal."); } query.Limit = limitVal; }

            query.IsDistinct = ast.IsDistinct; query.IsSelectValue = ast.IsSelectValue; query.Top = ast.Top; query.IsUnionAll = ast.IsUnionAll; query.ForJson = ast.ForJson;
            if (ast.Union != null) { query.Union = BindSelectStatement(ast.Union); }
            return query;
        }

        private BoundDataSource BindFromSource(AstNode fromNode, Scope currentScope)
        {
            BoundDataSource boundSource = fromNode switch
            {
                TableNode table => new BoundTableSource(table.Name, table.Alias),
                SubqueryNode subquery => new BoundSubquerySource(BindSelectStatement(subquery.SelectStatement, currentScope), subquery.Alias),
                ArrayIteratorNode iter => new BoundArrayIteratorSource(iter.Alias, BindExpression(iter.Source, currentScope)),
                _ => throw new QueryEngineException($"Unsupported FROM clause source: {fromNode.GetType().Name}")
            };
            currentScope.AddDataSource(boundSource);
            return boundSource;
        }

        private BoundJoin BindJoin(JoinNode node, Scope currentScope)
        {
            switch (node)
            {
                case StandardJoinNode sj:
                    var dataSource = BindFromSource(sj.TableSource, currentScope);
                    var onExpression = sj.OnExpression != null ? BindExpression(sj.OnExpression, currentScope) : null;
                    return new BoundStandardJoin(sj.JoinType, dataSource, onExpression);
                case ArrayJoinNode aj:
                    var arraySource = BindExpression(aj.ArraySource, currentScope);
                    currentScope.AddDataSource(new BoundTableSource(aj.IteratorAlias, aj.IteratorAlias));
                    return new BoundArrayJoin(aj.IteratorAlias, arraySource);
                case ApplyNode an:
                    var boundSubquery = BindSelectStatement(an.Subquery.SelectStatement, currentScope);
                    var subquerySource = new BoundSubquerySource(boundSubquery, an.Subquery.Alias);
                    currentScope.AddDataSource(subquerySource);
                    return new BoundApplyNode(an.JoinType, subquerySource);
                default: throw new QueryEngineException("Unsupported join type in binder.");
            }
        }

        private BoundLetClause BindLetClause(LetClauseNode node, Scope currentScope) => new(node.Alias, BindExpression(node.Expression, currentScope));
        private BoundSelectItem BindSelectItem(SelectItemNode node, Scope currentScope, bool isAggregatingContext, bool isSelectValue) { var expr = BindExpression(node.Expression, currentScope, allowAggregates: true, isAggregating: isAggregatingContext); var alias = node.Alias; if (isSelectValue) { alias = "VALUE"; } else if (string.IsNullOrEmpty(alias)) { alias = expr switch { BoundColumnExpression col => col.Path.Split('.').Last(), BoundMemberAccessExpression memberAccess => memberAccess.MemberName, _ => null }; if (alias == null && expr is not BoundSubqueryExpression && expr is not BoundLiteralExpression) { throw new QueryEngineException($"Expressions in SELECT list must have an alias (e.g., 'COUNT(p.id) AS Total')."); } } return new(expr, alias); }

        private BoundExpression BindExpression(ExpressionNode n, Scope currentScope, bool allowAggregates = false, bool isAggregating = false, bool isWhereClause = false)
        {
            return n switch
            {
                BinaryExpressionNode b => new BoundBinaryExpression(BindExpression(b.Left, currentScope, allowAggregates, isAggregating, isWhereClause), b.Operator, BindExpression(b.Right, currentScope, allowAggregates, isAggregating, isWhereClause)),
                UnaryExpressionNode u => new BoundUnaryExpression(u.Operator, BindExpression(u.Operand, currentScope, allowAggregates, isAggregating, isWhereClause)),
                TernaryExpressionNode t => new BoundTernaryExpression(BindExpression(t.Condition, currentScope, allowAggregates, isAggregating, isWhereClause), BindExpression(t.ThenExpression, currentScope, allowAggregates, isAggregating, isWhereClause), BindExpression(t.ElseExpression, currentScope, allowAggregates, isAggregating, isWhereClause)),
                ColumnExpressionNode c => BindColumn(c.Name, currentScope),
                LiteralExpressionNode l => new BoundLiteralExpression(l.Value),
                FunctionCallExpressionNode f => BindFunction(f, currentScope, allowAggregates, isWhereClause),
                MemberAccessExpressionNode m => BindMemberAccess(m, currentScope, allowAggregates, isAggregating, isWhereClause),
                SubqueryExpressionNode s => new BoundSubqueryExpression(BindSelectStatement(s.Subquery, currentScope)),
                IndexExpressionNode i => new BoundIndexExpression(BindExpression(i.Source, currentScope), BindExpression(i.Index, currentScope)),
                BetweenExpressionNode btw => new BoundBetweenExpression(BindExpression(btw.TestExpression, currentScope), BindExpression(btw.LowerBound, currentScope), BindExpression(btw.UpperBound, currentScope)),
                LikeExpressionNode l => new BoundLikeExpression(BindExpression(l.Left, currentScope), BindExpression(l.Pattern, currentScope)),
                IsNullExpressionNode i => new BoundIsNullExpression(BindExpression(i.Expression, currentScope), i.IsNot),
                InExpressionNode i => new BoundInExpression(BindExpression(i.TestExpression, currentScope), i.IsNotIn, i.Values?.Select(v => BindExpression(v, currentScope)).ToList(), i.Subquery != null ? BindSelectStatement(i.Subquery, currentScope) : null),
                ExistsExpressionNode e => new BoundExistsExpression(BindSelectStatement(e.Subquery, currentScope)),
                CaseExpressionNode c => new BoundCaseExpression(c.WhenThenClauses.Select(wt => new BoundWhenThenClause(BindExpression(wt.When, currentScope), BindExpression(wt.Then, currentScope))).ToList(), c.ElseExpression != null ? BindExpression(c.ElseExpression, currentScope) : null),
                JsonObjectExpressionNode j => new BoundJsonObjectExpression(j.Properties.ToDictionary(p => p.Name, p => BindExpression(p.Value, currentScope, allowAggregates, isAggregating, isWhereClause))),
                ArrayExpressionNode a => new BoundArrayExpression(a.Elements.Select(e => BindExpression(e, currentScope, allowAggregates, isAggregating, isWhereClause)).ToList()),
                QuantifiedExpressionNode q => new BoundQuantifiedExpression(BindExpression(q.Left, currentScope), q.Operator, q.Quantifier, BindSelectStatement(q.Subquery, currentScope)),
                _ => throw new QueryEngineException($"Unsupported expression type: {n.GetType().Name}")
            };
        }

        private BoundExpression BindMemberAccess(MemberAccessExpressionNode m, Scope currentScope, bool allowAggregates, bool isAggregating, bool isWhereClause)
        {
            var source = BindExpression(m.Source, currentScope, allowAggregates, isAggregating, isWhereClause);
            if (source is BoundColumnExpression col && col.Path == "$SELF")
            {
                return new BoundColumnExpression(m.MemberName, col.DataSource);
            }
            else if (source is BoundColumnExpression col2)
            {
                return new BoundColumnExpression($"{col2.Path}.{m.MemberName}", col2.DataSource);
            }
            return new BoundMemberAccessExpression(source, m.MemberName);
        }

        private BoundExpression BindFunction(FunctionCallExpressionNode f, Scope currentScope, bool allowAggregates, bool isWhereClause)
        {
            if (isWhereClause && BoundAggregateFunctions.TryGet(f.FunctionName, out _)) { throw new QueryEngineException($"Aggregate function '{f.FunctionName}' is not allowed in a WHERE clause."); }
            var boundArgs = f.Arguments.Select(a => BindExpression(a, currentScope)).ToList();
            if (BoundScalarFunctions.TryGet(f.FunctionName, out var func)) { return new BoundFunctionCallExpression(f.FunctionName, boundArgs, func.ReturnType); }
            if (allowAggregates && BoundAggregateFunctions.TryGet(f.FunctionName, out var agg)) { return new BoundFunctionCallExpression(f.FunctionName, boundArgs, agg.ReturnType); }
            throw new QueryEngineException($"Function '{f.FunctionName}' is not recognized.");
        }

        private BoundExpression BindColumn(string name, Scope currentScope)
        {
            if (name == "*") return new BoundColumnExpression("*", null!);

            if (currentScope.ContainsAlias(name))
            {
                var aliasDataSource = currentScope.ResolveDataSource(name);
                return new BoundColumnExpression("$SELF", aliasDataSource);
            }

            var allVisibleAliases = currentScope.GetAllAliases().ToList();
            if (allVisibleAliases.Count != 1)
            {
                BoundDataSource? targetSource = null;
                foreach (var alias in allVisibleAliases)
                {
                    var ds = currentScope.ResolveDataSource(alias);
                    if (ds is BoundTableSource || ds is BoundSubquerySource)
                    {
                        if (targetSource != null)
                        {
                            throw new QueryEngineException($"Ambiguous column: '{name}'. Qualify with a table alias (e.g., 'p.Name'). Available aliases: {string.Join(", ", allVisibleAliases)}.");
                        }
                        targetSource = ds;
                    }
                }

                if (targetSource != null)
                {
                    return new BoundColumnExpression(name, targetSource);
                }
            }

            var singleDataSource = currentScope.ResolveDataSource(null);
            return new BoundColumnExpression(name, singleDataSource);
        }
    }
    #endregion
}