using CosmosDb.Query.Engine.Parser;
using System.Collections.Generic;
using CosmosDb.Query.Engine.Common;
using System;
using System.Linq;

// =================================================================================================
// AST (Abstract Syntax Tree) NODE DEFINITIONS
// =================================================================================================
public abstract record AstNode;
public record QueryBatchNode(IReadOnlyList<SelectStatementNode> Statements) : AstNode;
public record LetClauseNode(string Alias, ExpressionNode Expression) : AstNode;
public record SelectStatementNode(bool IsSelectValue, bool IsDistinct, int? Top, List<SelectItemNode> SelectList, AstNode? FromSource, List<JoinNode> Joins, IReadOnlyList<LetClauseNode> LetClauses, ExpressionNode? Where, GroupByClauseNode? GroupBy, ExpressionNode? Having, OrderByClauseNode? OrderBy, OffsetLimitClauseNode? OffsetLimit, SelectStatementNode? Union = null, bool IsUnionAll = false, bool ForJson = false) : AstNode;
public record SelectItemNode(ExpressionNode Expression, string? Alias = null) : AstNode;
public abstract record ExpressionNode : AstNode;
public record BinaryExpressionNode(ExpressionNode Left, TokenType Operator, ExpressionNode Right) : ExpressionNode;
public record UnaryExpressionNode(TokenType Operator, ExpressionNode Operand) : ExpressionNode;
public record TernaryExpressionNode(ExpressionNode Condition, ExpressionNode ThenExpression, ExpressionNode ElseExpression) : ExpressionNode;
public record MemberAccessExpressionNode(ExpressionNode Source, string MemberName) : ExpressionNode;
public record InExpressionNode(ExpressionNode TestExpression, bool IsNotIn, List<ExpressionNode>? Values, SelectStatementNode? Subquery) : ExpressionNode;
public record ExistsExpressionNode(SelectStatementNode Subquery) : ExpressionNode;
public record BetweenExpressionNode(ExpressionNode TestExpression, ExpressionNode LowerBound, ExpressionNode UpperBound) : ExpressionNode;
public record LikeExpressionNode(ExpressionNode Left, ExpressionNode Pattern) : ExpressionNode;
public record IsNullExpressionNode(ExpressionNode Expression, bool IsNot) : ExpressionNode;
public record CaseExpressionNode(IReadOnlyList<WhenThenExpressionNode> WhenThenClauses, ExpressionNode? ElseExpression) : ExpressionNode;
public record WhenThenExpressionNode(ExpressionNode When, ExpressionNode Then) : AstNode;
public record ColumnExpressionNode(string Name) : ExpressionNode;
public record FunctionCallExpressionNode(string FunctionName, IReadOnlyList<ExpressionNode> Arguments) : ExpressionNode;
public record LiteralExpressionNode(object? Value) : ExpressionNode;
public record JsonObjectExpressionNode(IReadOnlyList<JsonPropertyNode> Properties) : ExpressionNode;
public record ArrayExpressionNode(IReadOnlyList<ExpressionNode> Elements) : ExpressionNode;
public record SubqueryExpressionNode(SelectStatementNode Subquery) : ExpressionNode;
public record IndexExpressionNode(ExpressionNode Source, ExpressionNode Index) : ExpressionNode;
public record QuantifiedExpressionNode(ExpressionNode Left, TokenType Operator, TokenType Quantifier, SelectStatementNode Subquery) : ExpressionNode;
public record JsonPropertyNode(string Name, ExpressionNode Value) : AstNode;
public record OffsetLimitClauseNode(ExpressionNode Offset, ExpressionNode Limit) : AstNode;
public record TableNode(string Name, string Alias) : AstNode;
public record SubqueryNode(SelectStatementNode SelectStatement, string Alias) : AstNode;
public record ArrayIteratorNode(string Alias, ExpressionNode Source) : AstNode;
public abstract record JoinNode : AstNode;
public record StandardJoinNode(string JoinType, AstNode TableSource, ExpressionNode? OnExpression) : JoinNode;
public record ArrayJoinNode(string IteratorAlias, ExpressionNode ArraySource) : JoinNode;
public record ApplyNode(string JoinType, SubqueryNode Subquery) : JoinNode;
public record GroupByClauseNode(IReadOnlyList<ExpressionNode> Columns) : AstNode;
public record OrderByClauseNode(IReadOnlyList<OrderByExpressionNode> Columns) : AstNode;
public record OrderByExpressionNode(ExpressionNode Expression, bool IsDescending) : AstNode;