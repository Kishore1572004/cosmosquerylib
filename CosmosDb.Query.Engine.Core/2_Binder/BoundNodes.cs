//using CosmosDb.Query.Engine.Parser;
//using System;
//using System.Collections.Generic;

//namespace CosmosDb.Query.Engine.Binder
//{
//    // This file contains the definitions for all nodes in the "Bound" Abstract Syntax Tree.
//    // It has been updated to be C# null-reference-type safe.

//    public abstract class BoundNode { }

//    #region Query Structure Nodes
//    public sealed class BoundQuery : BoundNode { public bool IsSelectValue { get; set; } public bool IsDistinct { get; set; } public int? Top { get; set; } public List<BoundSelectItem> SelectList { get; set; } = new(); public BoundDataSource? From { get; set; } public List<BoundJoin> Joins { get; set; } = new(); public List<BoundLetClause> LetClauses { get; set; } = new(); public BoundExpression? Where { get; set; } public BoundGroupByClause? GroupBy { get; set; } public BoundExpression? Having { get; set; } public BoundOrderByClause? OrderBy { get; set; } public int? Offset { get; set; } public int? Limit { get; set; } public BoundQuery? Union { get; set; } public bool IsUnionAll { get; set; } public bool ForJson { get; set; } }
//    public sealed class BoundSelectItem : BoundNode { public BoundExpression Expression { get; } public string? Alias { get; } public BoundSelectItem(BoundExpression expression, string? alias) { Expression = expression; Alias = alias; } }
//    #endregion

//    #region Expression Nodes
//    public abstract class BoundExpression : BoundNode { public Type? DataType { get; set; } }
//    public sealed class BoundBinaryExpression : BoundExpression { public BoundExpression Left { get; } public TokenType Operator { get; } public BoundExpression Right { get; } public BoundBinaryExpression(BoundExpression left, TokenType op, BoundExpression right) { Left = left; Operator = op; Right = right; } }
//    public sealed class BoundUnaryExpression : BoundExpression { public TokenType Operator { get; } public BoundExpression Operand { get; } public BoundUnaryExpression(TokenType op, BoundExpression operand) { Operator = op; Operand = operand; } }
//    public sealed class BoundTernaryExpression : BoundExpression { public BoundExpression Condition { get; } public BoundExpression ThenExpression { get; } public BoundExpression ElseExpression { get; } public BoundTernaryExpression(BoundExpression condition, BoundExpression thenExpr, BoundExpression elseExpr) { Condition = condition; ThenExpression = thenExpr; ElseExpression = elseExpr; } }
//    public sealed class BoundMemberAccessExpression : BoundExpression { public BoundExpression Source { get; } public string MemberName { get; } public BoundMemberAccessExpression(BoundExpression source, string memberName) { Source = source; MemberName = memberName; } }
//    public sealed class BoundInExpression : BoundExpression { public BoundExpression TestExpression { get; } public bool IsNotIn { get; } public IReadOnlyList<BoundExpression>? Values { get; } public BoundQuery? Subquery { get; } public BoundInExpression(BoundExpression testExpression, bool isNotIn, IReadOnlyList<BoundExpression>? values, BoundQuery? subquery) { TestExpression = testExpression; IsNotIn = isNotIn; Values = values; Subquery = subquery; } }
//    public sealed class BoundExistsExpression : BoundExpression { public BoundQuery Subquery { get; } public BoundExistsExpression(BoundQuery subquery) { Subquery = subquery; } }
//    public sealed class BoundBetweenExpression : BoundExpression { public BoundExpression TestExpression { get; } public BoundExpression LowerBound { get; } public BoundExpression UpperBound { get; } public BoundBetweenExpression(BoundExpression test, BoundExpression lower, BoundExpression upper) { TestExpression = test; LowerBound = lower; UpperBound = upper; DataType = typeof(bool); } }
//    public sealed class BoundLikeExpression : BoundExpression { public BoundExpression Left { get; } public BoundExpression Pattern { get; } public BoundLikeExpression(BoundExpression left, BoundExpression pattern) { Left = left; Pattern = pattern; DataType = typeof(bool); } }
//    public sealed class BoundIsNullExpression : BoundExpression { public BoundExpression Expression { get; } public bool IsNot { get; } public BoundIsNullExpression(BoundExpression expression, bool isNot) { Expression = expression; IsNot = isNot; DataType = typeof(bool); } }
//    public sealed class BoundCaseExpression : BoundExpression { public IReadOnlyList<BoundWhenThenClause> WhenThenClauses { get; } public BoundExpression? ElseExpression { get; } public BoundCaseExpression(IReadOnlyList<BoundWhenThenClause> whenThenClauses, BoundExpression? elseExpression) { WhenThenClauses = whenThenClauses; ElseExpression = elseExpression; } }
//    public sealed class BoundWhenThenClause : BoundNode { public BoundExpression When { get; } public BoundExpression Then { get; } public BoundWhenThenClause(BoundExpression when, BoundExpression then) { When = when; Then = then; } }
//    public sealed class BoundColumnExpression : BoundExpression { public string Path { get; } public BoundDataSource DataSource { get; } public BoundColumnExpression(string path, BoundDataSource dataSource) { Path = path; DataSource = dataSource; } }
//    public sealed class BoundFunctionCallExpression : BoundExpression { public string FunctionName { get; } public IReadOnlyList<BoundExpression> Arguments { get; } public BoundFunctionCallExpression(string name, IReadOnlyList<BoundExpression> args, Type returnType) { FunctionName = name; Arguments = args; DataType = returnType; } }
//    public sealed class BoundLiteralExpression : BoundExpression { public object? Value { get; } public BoundLiteralExpression(object? value) { Value = value; DataType = value?.GetType() ?? typeof(object); } }
//    public sealed class BoundJsonObjectExpression : BoundExpression { public IReadOnlyDictionary<string, BoundExpression> Properties { get; } public BoundJsonObjectExpression(IReadOnlyDictionary<string, BoundExpression> properties) { Properties = properties; DataType = typeof(object); } }
//    public sealed class BoundArrayExpression : BoundExpression { public IReadOnlyList<BoundExpression> Elements { get; } public BoundArrayExpression(IReadOnlyList<BoundExpression> elements) { Elements = elements; DataType = typeof(object[]); } }
//    public sealed class BoundSubqueryExpression : BoundExpression { public BoundQuery Subquery { get; } public BoundSubqueryExpression(BoundQuery subquery) { Subquery = subquery; } }
//    public sealed class BoundIndexExpression : BoundExpression { public BoundExpression Source { get; } public BoundExpression Index { get; } public BoundIndexExpression(BoundExpression source, BoundExpression index) { Source = source; Index = index; } }
//    #endregion

//    #region Data Source Nodes
//    public abstract class BoundDataSource : BoundNode { public string Alias { get; } protected BoundDataSource(string alias) { Alias = alias; } }
//    public class BoundTableSource : BoundDataSource { public string TableName { get; } public BoundTableSource(string tableName, string alias) : base(alias) { TableName = tableName; } }
//    public sealed class BoundArrayIteratorSource : BoundDataSource { public BoundExpression Source { get; set; } public BoundArrayIteratorSource(string alias, BoundExpression source) : base(alias) { Source = source; } }
//    public sealed class BoundSubquerySource : BoundDataSource { public BoundQuery Subquery { get; set; } public BoundSubquerySource(BoundQuery subquery, string alias) : base(alias) { Subquery = subquery; } }
//    public sealed class BoundLetDataSource : BoundDataSource { public BoundExpression Source { get; } public BoundLetDataSource(string alias, BoundExpression source) : base(alias) { Source = source; } }
//    public sealed class PushedDownBoundDataSource : BoundTableSource { public BoundExpression PushedDownFilter { get; } public PushedDownBoundDataSource(BoundTableSource original, BoundExpression filter) : base(original.TableName, original.Alias) { PushedDownFilter = filter; } }
//    #endregion

//    #region Clause Nodes
//    public abstract class BoundJoin : BoundNode { }
//    public sealed class BoundStandardJoin : BoundJoin { public string JoinType { get; set; } public BoundDataSource DataSource { get; set; } public BoundExpression? OnExpression { get; set; } public BoundStandardJoin(string joinType, BoundDataSource dataSource, BoundExpression? onExpression) { JoinType = joinType; DataSource = dataSource; OnExpression = onExpression; } }
//    public sealed class BoundArrayJoin : BoundJoin { public string IteratorAlias { get; } public BoundExpression ArraySource { get; } public BoundArrayJoin(string iteratorAlias, BoundExpression arraySource) { IteratorAlias = iteratorAlias; ArraySource = arraySource; } }
//    public sealed class BoundApplyNode : BoundJoin { public string JoinType { get; } public BoundSubquerySource SubquerySource { get; } public BoundApplyNode(string joinType, BoundSubquerySource subquerySource) { JoinType = joinType; SubquerySource = subquerySource; } }
//    public sealed class BoundGroupByClause : BoundNode { public IReadOnlyList<BoundExpression> Columns { get; } public BoundGroupByClause(IReadOnlyList<BoundExpression> columns) { Columns = columns; } }
//    public sealed class BoundOrderByClause : BoundNode { public IReadOnlyList<BoundOrderByExpression> Columns { get; } public BoundOrderByClause(IReadOnlyList<BoundOrderByExpression> columns) { Columns = columns; } }
//    public sealed class BoundOrderByExpression : BoundNode { public BoundExpression Expression { get; } public bool IsDescending { get; } public BoundOrderByExpression(BoundExpression expression, bool isDescending) { Expression = expression; IsDescending = isDescending; } }
//    public sealed class BoundLetClause : BoundNode { public string Alias { get; } public BoundExpression Expression { get; } public BoundLetClause(string alias, BoundExpression expression) { Alias = alias; Expression = expression; } }
//    #endregion
//}