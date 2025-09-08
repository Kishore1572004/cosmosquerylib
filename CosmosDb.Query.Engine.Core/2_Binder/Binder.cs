using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CosmosDb.Query.Engine.Binder;

// --- Binder Class ---
public sealed class Binder
{
    private Scope _scope;
    public BoundQuery Bind(AstNode node) { if (node is SelectStatementNode s) { return BindSelectStatement(s); } throw new QueryEngineException("Only SELECT statements are supported at the top level."); }

    private BoundQuery BindSelectStatement(SelectStatementNode ast, Scope parentScope = null)
    {
        var query = new BoundQuery(); _scope = new Scope(parentScope);
        if (ast.FromSource != null) { query.From = BindFromSource(ast.FromSource, _scope); }
        query.Joins = new List<BoundJoin>(); foreach (var joinNode in ast.Joins) { var boundJoin = BindJoin(joinNode); query.Joins.Add(boundJoin); }
        query.LetClauses = new List<BoundLetClause>();
        if (ast.LetClauses != null)
        {
            foreach (var letClause in ast.LetClauses)
            {
                var boundExpression = BindExpression(letClause.Expression);
                query.LetClauses.Add(new BoundLetClause(letClause.Alias, boundExpression));
                var letDataSource = new BoundLetDataSource(letClause.Alias, boundExpression);
                _scope.AddOrReplaceDataSource(letDataSource);
            }
        }
        bool hasAggregatesInSelect = ast.SelectList.Any(s => s.Expression is FunctionCallExpressionNode f && BoundAggregateFunctions.TryGet(f.FunctionName, out _));
        bool isGroupingQuery = ast.GroupBy != null || hasAggregatesInSelect;
        query.Where = ast.Where != null ? BindExpression(ast.Where, isWhereClause: true) : null;
        query.GroupBy = ast.GroupBy != null ? new BoundGroupByClause(ast.GroupBy.Columns.Select(c => BindExpression(c, isAggregating: isGroupingQuery)).ToList()) : null;
        query.SelectList = ast.SelectList.Select(s => BindSelectItem(s, isGroupingQuery, ast.IsSelectValue)).ToList();
        query.Having = ast.Having != null ? BindExpression(ast.Having, allowAggregates: true, isAggregating: true) : null;
        query.OrderBy = ast.OrderBy != null ? new BoundOrderByClause(ast.OrderBy.Columns.Select(c => new BoundOrderByExpression(BindExpression(c.Expression, allowAggregates: true, isAggregating: true), c.IsDescending)).ToList()) : null;
        if (ast.OffsetLimit != null) { if (ast.Top.HasValue) { throw new QueryEngineException("TOP cannot be used with OFFSET LIMIT."); } if (query.OrderBy == null) { throw new QueryEngineException("OFFSET LIMIT can only be used with an ORDER BY clause."); } var boundOffset = BindExpression(ast.OffsetLimit.Offset); if (boundOffset is not BoundLiteralExpression { Value: int offsetVal } || offsetVal < 0) { throw new QueryEngineException("OFFSET value must be a non-negative integer literal."); } query.Offset = offsetVal; var boundLimit = BindExpression(ast.OffsetLimit.Limit); if (boundLimit is not BoundLiteralExpression { Value: int limitVal } || limitVal < 0) { throw new QueryEngineException("LIMIT value must be a non-negative integer literal."); } query.Limit = limitVal; }
        query.IsDistinct = ast.IsDistinct; query.IsSelectValue = ast.IsSelectValue; query.Top = ast.Top; query.IsUnionAll = ast.IsUnionAll; query.ForJson = ast.ForJson;
        if (ast.Union != null) { query.Union = BindSelectStatement(ast.Union); }
        return query;
    }

    private BoundDataSource BindFromSource(AstNode fromNode, Scope currentScope)
    {
        BoundDataSource boundSource = fromNode switch
        {
            TableNode table => BindTable(table, currentScope),
            SubqueryNode subquery => new BoundSubquerySource(BindSelectStatement(subquery.SelectStatement, currentScope), subquery.Alias),
            ArrayIteratorNode iter => BindArrayIterator(iter, currentScope),
            _ => throw new QueryEngineException($"Unsupported FROM clause source: {fromNode.GetType().Name}")
        };
        currentScope.AddOrReplaceDataSource(boundSource);
        return boundSource;
    }

    private BoundDataSource BindTable(TableNode table, Scope currentScope)
    {
        if (table.Name.Contains('.'))
        {
            try
            {
                var boundSourceExpression = BindExpression(new ColumnExpressionNode(table.Name));
                currentScope.AddOrReplaceDataSource(new BoundTableSource(table.Alias, table.Alias));
                return new BoundArrayIteratorSource(table.Alias, boundSourceExpression);
            }
            catch (QueryEngineException) { }
        }
        return new BoundTableSource(table.Name, table.Alias);
    }

    private BoundArrayIteratorSource BindArrayIterator(ArrayIteratorNode iter, Scope currentScope) { currentScope.AddOrReplaceDataSource(new BoundTableSource(iter.Alias, iter.Alias)); var boundSourceExpression = BindExpression(iter.Source); return new BoundArrayIteratorSource(iter.Alias, boundSourceExpression); }
    private BoundJoin BindJoin(JoinNode node) => node switch { StandardJoinNode sj => BindStandardJoin(sj), ArrayJoinNode aj => BindArrayJoin(aj), ApplyNode an => BindApplyNode(an), _ => throw new QueryEngineException("Unsupported join type in binder.") };
    private BoundStandardJoin BindStandardJoin(StandardJoinNode node) { var joinDataSource = BindFromSource(node.TableSource, _scope); var onExpression = node.OnExpression != null ? BindExpression(node.OnExpression) : null; return new BoundStandardJoin(node.JoinType, joinDataSource, onExpression); }
    private BoundArrayJoin BindArrayJoin(ArrayJoinNode node) { var arraySource = BindExpression(node.ArraySource) as BoundColumnExpression ?? throw new QueryEngineException("Array source for JOIN IN must be a column."); _scope.AddOrReplaceDataSource(new BoundTableSource(node.IteratorAlias, node.IteratorAlias)); return new BoundArrayJoin(node.IteratorAlias, arraySource); }
    private BoundApplyNode BindApplyNode(ApplyNode node) { var boundSubquery = BindSelectStatement(node.Subquery.SelectStatement, _scope); var subquerySource = new BoundSubquerySource(boundSubquery, node.Subquery.Alias); _scope.AddOrReplaceDataSource(subquerySource); return new BoundApplyNode(node.JoinType, subquerySource); }

    private BoundSelectItem BindSelectItem(SelectItemNode node, bool isAggregatingContext, bool isSelectValue)
    {
        var expr = BindExpression(node.Expression, allowAggregates: true, isAggregating: isAggregatingContext);
        var alias = node.Alias;
        if (isSelectValue) { alias = "VALUE"; }
        else if (string.IsNullOrEmpty(alias))
        {
            if (expr is BoundColumnExpression col) { alias = col.Path.Split('.').Last(); }
            else if (expr is not BoundSubqueryExpression) { throw new QueryEngineException($"Expressions in SELECT list must have an alias (e.g., 'COUNT(p.id) AS Total')."); }
        }
        return new(expr, alias);
    }

    private BoundExpression BindExpression(ExpressionNode n, bool allowAggregates = false, bool isAggregating = false, bool isWhereClause = false)
    {
        return n switch
        {
            BinaryExpressionNode b => new BoundBinaryExpression(BindExpression(b.Left, allowAggregates, isAggregating, isWhereClause), b.Operator, BindExpression(b.Right, allowAggregates, isAggregating, isWhereClause)),
            UnaryExpressionNode u => new BoundUnaryExpression(u.Operator, BindExpression(u.Operand, allowAggregates, isAggregating, isWhereClause)),
            // MODIFICATION: Added case for TernaryExpressionNode
            TernaryExpressionNode t => new BoundTernaryExpression(BindExpression(t.Condition, allowAggregates, isAggregating, isWhereClause), BindExpression(t.ThenExpression, allowAggregates, isAggregating, isWhereClause), BindExpression(t.ElseExpression, allowAggregates, isAggregating, isWhereClause)),
            ColumnExpressionNode c => BindColumn(c.Name, isAggregating),
            LiteralExpressionNode l => new BoundLiteralExpression(l.Value),
            FunctionCallExpressionNode f => BindFunction(f, allowAggregates, isWhereClause),
            SubqueryExpressionNode s => new BoundSubqueryExpression(BindSelectStatement(s.Subquery, _scope)),
            IndexExpressionNode i => new BoundIndexExpression(BindExpression(i.Source), BindExpression(i.Index)),
            BetweenExpressionNode btw => new BoundBetweenExpression(BindExpression(btw.TestExpression), BindExpression(btw.LowerBound), BindExpression(btw.UpperBound)),
            LikeExpressionNode l => new BoundLikeExpression(BindExpression(l.Left), BindExpression(l.Pattern)),
            IsNullExpressionNode i => new BoundIsNullExpression(BindExpression(i.Expression), i.IsNot),
            InExpressionNode i => new BoundInExpression(BindExpression(i.TestExpression), i.IsNotIn, i.Values?.Select(v => BindExpression(v)).ToList(), i.Subquery != null ? BindSelectStatement(i.Subquery, _scope) : null),
            ExistsExpressionNode e => new BoundExistsExpression(BindSelectStatement(e.Subquery, _scope)),
            CaseExpressionNode c => BindCaseExpression(c, allowAggregates, isAggregating, isWhereClause),
            JsonObjectExpressionNode j => BindJsonObjectExpression(j, allowAggregates, isAggregating, isWhereClause),
            ArrayExpressionNode a => BindArrayExpression(a, allowAggregates, isAggregating, isWhereClause),
            _ => throw new QueryEngineException($"Unsupported expression type: {n.GetType().Name}")
        };
    }
    private BoundJsonObjectExpression BindJsonObjectExpression(JsonObjectExpressionNode node, bool allowAggregates, bool isAggregating, bool isWhereClause) { var properties = node.Properties.ToDictionary(p => p.Name, p => BindExpression(p.Value, allowAggregates, isAggregating, isWhereClause)); return new BoundJsonObjectExpression(properties); }
    private BoundArrayExpression BindArrayExpression(ArrayExpressionNode node, bool allowAggregates, bool isAggregating, bool isWhereClause) { var elements = node.Elements.Select(e => BindExpression(e, allowAggregates, isAggregating, isWhereClause)).ToList(); return new BoundArrayExpression(elements); }
    private BoundExpression BindCaseExpression(CaseExpressionNode node, bool allowAggregates, bool isAggregating, bool isWhereClause) { var whenThenClauses = node.WhenThenClauses.Select(wt => new BoundWhenThenClause(BindExpression(wt.When, allowAggregates, isAggregating, isWhereClause), BindExpression(wt.Then, allowAggregates, isAggregating, isWhereClause))).ToList(); var elseExpression = node.ElseExpression != null ? BindExpression(node.ElseExpression, allowAggregates, isAggregating, isWhereClause) : null; return new BoundCaseExpression(whenThenClauses, elseExpression); }
    private BoundExpression BindFunction(FunctionCallExpressionNode f, bool allowAggregates, bool isWhereClause) { if (isWhereClause && BoundAggregateFunctions.TryGet(f.FunctionName, out _)) { throw new QueryEngineException($"Aggregate function '{f.FunctionName}' is not allowed in a WHERE clause."); } var boundArgs = f.Arguments.Select(a => BindExpression(a)).ToList(); if (BoundScalarFunctions.TryGet(f.FunctionName, out var func)) { return new BoundFunctionCallExpression(f.FunctionName, boundArgs, func.ReturnType); } if (allowAggregates && BoundAggregateFunctions.TryGet(f.FunctionName, out var agg)) { return new BoundFunctionCallExpression(f.FunctionName, boundArgs, agg.ReturnType); } throw new QueryEngineException($"Function '{f.FunctionName}' is not recognized."); }
    private BoundColumnExpression BindColumn(string name, bool isAggregating = false) { if (name == "*") return new("*", null); BoundDataSource dataSource; string path; var parts = name.Split(new[] { '.' }, 2); if (parts.Length == 1) { try { var alias = parts[0]; dataSource = _scope.ResolveDataSource(alias); return new BoundColumnExpression("$SELF", dataSource); } catch (QueryEngineException) { } if (_scope.DataSourceCount != 1) { var available = string.Join(", ", _scope.GetAllAliases()); throw new QueryEngineException($"Ambiguous column. Qualify with a table alias (e.g., 'p.Name'). Found: '{name}'. Available aliases: {available}."); } dataSource = _scope.ResolveDataSource(null); path = name; } else { var alias = parts[0]; path = parts[1]; dataSource = _scope.ResolveDataSource(alias); } return new BoundColumnExpression(path, dataSource); }
}