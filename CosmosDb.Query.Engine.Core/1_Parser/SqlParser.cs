    using CosmosDb.Query.Engine.Common;

    namespace CosmosDb.Query.Engine.Parser
    {
        public sealed class SqlParser
        {
            private readonly IReadOnlyList<Token> _tokens;
            private int _position;
            private Token Current => _position < _tokens.Count ? _tokens[_position] : _tokens[^1];
            private Token Peek(int offset) => _position + offset >= _tokens.Count ? _tokens[^1] : _tokens[_position + offset];
            public SqlParser(IReadOnlyList<Token> tokens) => _tokens = tokens;
            private Token NextToken() => _tokens[_position++];
            private Token Match(TokenType type) => Current.Type == type ? NextToken() : throw new QueryEngineException($"Syntax Error: Expected {type} but got {Current.Type} at position {Current.Position}.");

            public QueryBatchNode Parse()
            {
                var statements = new List<SelectStatementNode>();
                while (Current.Type != TokenType.EndOfFile)
                {
                    var stmt = ParseSelectStatement();
                    statements.Add(stmt);
                    if (Current.Type == TokenType.Semicolon)
                    {
                        NextToken();
                    }
                }
                Match(TokenType.EndOfFile);
                return new QueryBatchNode(statements);
            }

            private SelectStatementNode ParseSelectStatement()
            {
                Match(TokenType.KeywordSelect);
                var isDistinct = Current.Type == TokenType.KeywordDistinct && NextToken() != null;
                var isSelectValue = Current.Type == TokenType.KeywordValue && NextToken() != null;
                int? top = null;
                if (Current.Type == TokenType.KeywordTop) { NextToken(); var num = Match(TokenType.Number); top = Convert.ToInt32(num.Value); }
                List<SelectItemNode> selectList;
                if (isSelectValue && Current.Type == TokenType.LeftBrace) { var jsonExpr = ParseJsonObjectExpression(); selectList = new List<SelectItemNode> { new(jsonExpr, "VALUE") }; }
                else { selectList = ParseSelectList(); }
                AstNode? fromSource = null;
                var joins = new List<JoinNode>();
                if (Current.Type == TokenType.KeywordFrom) { NextToken(); (fromSource, joins) = ParseFromClause(); }
                var letClauses = new List<LetClauseNode>();
                if (Current.Type == TokenType.KeywordLet) { letClauses.AddRange(ParseLetClause()); }
                ExpressionNode? where = Current.Type == TokenType.KeywordWhere ? (NextToken(), ParseExpression()).Item2 : null;
                GroupByClauseNode? groupBy = null;
                if (Current.Type == TokenType.KeywordGroupBy) { NextToken(); if (Current.Type == TokenType.KeywordBy) NextToken(); groupBy = ParseGroupByClause(); }
                ExpressionNode? having = Current.Type == TokenType.KeywordHaving ? (NextToken(), ParseExpression()).Item2 : null;
                OrderByClauseNode? orderBy = null;
                if (Current.Type == TokenType.KeywordOrderBy)
                {
                    NextToken();
                    if (Current.Type == TokenType.KeywordBy) NextToken(); // Correctly handle "ORDER BY"
                    orderBy = ParseOrderByClause();
                }
                OffsetLimitClauseNode? offsetLimit = null;
                if (Current.Type == TokenType.KeywordOffset) { offsetLimit = ParseOffsetLimitClause(); }
                (SelectStatementNode? union, bool isUnionAll) = (null, false);
                if (Current.Type == TokenType.KeywordUnion) { NextToken(); isUnionAll = Current.Type == TokenType.KeywordAll && NextToken() != null; union = ParseSelectStatement(); }
                bool forJson = false;
                if (Current.Type == TokenType.KeywordFor) { NextToken(); Match(TokenType.KeywordJson); Match(TokenType.KeywordPath); forJson = true; }
                return new(isSelectValue, isDistinct, top, selectList, fromSource, joins, letClauses, where, groupBy, having, orderBy, offsetLimit, union, isUnionAll, forJson);
            }

            private IReadOnlyList<LetClauseNode> ParseLetClause() { Match(TokenType.KeywordLet); var list = new List<LetClauseNode>(); do { var alias = Match(TokenType.Identifier).Text; Match(TokenType.Equals); var expr = ParseExpression(); list.Add(new LetClauseNode(alias, expr)); } while (Current.Type == TokenType.Comma && NextToken() != null); return list; }

            private (AstNode fromSource, List<JoinNode> joins) ParseFromClause()
            {
                var fromSource = ParseTableSource();
                var joins = new List<JoinNode>();
                while (IsJoinKeyword(Current.Type))
                {
                    string joinType;
                    bool isApply = false;
                    switch (Current.Type)
                    {
                        case TokenType.KeywordCross: joinType = "CROSS"; NextToken(); break;
                        case TokenType.KeywordLeft: joinType = "LEFT"; NextToken(); if (Current.Type == TokenType.KeywordOuter) NextToken(); break;
                        case TokenType.KeywordRight: joinType = "RIGHT"; NextToken(); if (Current.Type == TokenType.KeywordOuter) NextToken(); break;
                        case TokenType.KeywordFull: joinType = "FULL"; NextToken(); if (Current.Type == TokenType.KeywordOuter) NextToken(); break;
                        case TokenType.KeywordInner: joinType = "INNER"; NextToken(); break;
                        default: joinType = "INNER"; break;
                    }

                    if (Current.Type == TokenType.KeywordApply) { isApply = true; NextToken(); }
                    if (isApply) { Match(TokenType.LeftParen); var subquery = ParseSelectStatement(); Match(TokenType.RightParen); var alias = Current.Type == TokenType.KeywordAs ? (NextToken(), Match(TokenType.Identifier).Text).Item2 : Match(TokenType.Identifier).Text; joins.Add(new ApplyNode(joinType, new SubqueryNode(subquery, alias))); continue; }
                    Match(TokenType.KeywordJoin);
                    var joinSource = ParseTableSource();
                    ExpressionNode? onExpression = null;
                    if (Current.Type == TokenType.KeywordOn)
                    {
                        if (joinType == "CROSS") throw new QueryEngineException("CROSS JOIN cannot have an ON clause.");
                        NextToken();
                        onExpression = ParseExpression();
                    }
                    else if (joinType != "CROSS") { joinType = "CROSS"; }
                    if (joinSource is ArrayIteratorNode arrayIter) { if (onExpression != null) { throw new QueryEngineException("JOIN IN syntax does not support an ON clause."); } joins.Add(new ArrayJoinNode(arrayIter.Alias, arrayIter.Source)); }
                    else if (joinSource is TableNode or SubqueryNode) { joins.Add(new StandardJoinNode(joinType, joinSource, onExpression)); }
                    else { throw new QueryEngineException("Unsupported join source."); }
                }
                return (fromSource, joins);
            }

            private bool IsJoinKeyword(TokenType type) => type is TokenType.KeywordLeft or TokenType.KeywordRight or TokenType.KeywordFull or TokenType.KeywordInner or TokenType.KeywordCross or TokenType.KeywordJoin;
            private AstNode ParseTableSource() { if (Current.Type == TokenType.LeftParen) { NextToken(); var subquery = ParseSelectStatement(); Match(TokenType.RightParen); var subqueryAlias = Current.Type == TokenType.KeywordAs ? (NextToken(), Match(TokenType.Identifier).Text).Item2 : Match(TokenType.Identifier).Text; return new SubqueryNode(subquery, subqueryAlias); } var firstId = Match(TokenType.Identifier); if (Current.Type == TokenType.KeywordIn) { NextToken(); var sourceExpression = ParseExpression(); return new ArrayIteratorNode(firstId.Text, sourceExpression); } var fullName = firstId.Text; while (Current.Type == TokenType.Dot) { NextToken(); fullName += "." + Match(TokenType.Identifier).Text; } string alias; if (Current.Type == TokenType.KeywordAs) { NextToken(); alias = Match(TokenType.Identifier).Text; } else if (Current.Type == TokenType.Identifier) { alias = NextToken().Text; } else { alias = fullName.Split('.').Last(); } return new TableNode(fullName, alias); }

            private List<SelectItemNode> ParseSelectList()
            {
                var list = new List<SelectItemNode>();
                if (Current.Type == TokenType.Star) { list.Add(new(new ColumnExpressionNode(NextToken().Text))); return list; }
                do
                {
                    var expr = ParseExpression();
                    string? alias = null;
                    if (Current.Type == TokenType.KeywordAs)
                    {
                        NextToken();
                        alias = (Current.Type == TokenType.String) ? (string)Match(TokenType.String).Value! : Match(TokenType.Identifier).Text;
                    }
                    else if (Current.Type == TokenType.String)
                    {
                        alias = (string)NextToken().Value!;
                    }
                    else if (Current.Type == TokenType.Identifier && !IsQueryClauseKeyword(Current.Type))
                    {
                        alias = NextToken().Text;
                    }
                    list.Add(new(expr, alias));
                } while (Current.Type == TokenType.Comma && NextToken() != null);
                return list;
            }

            private bool IsQueryClauseKeyword(TokenType type) => type is TokenType.KeywordFrom or TokenType.KeywordWhere or TokenType.KeywordGroupBy or TokenType.KeywordHaving or TokenType.KeywordOrderBy or TokenType.KeywordFor or TokenType.KeywordLet;
            private GroupByClauseNode ParseGroupByClause() => new(ParseExpressionList());
            private OrderByClauseNode ParseOrderByClause() { var list = new List<OrderByExpressionNode>(); do { var expr = ParseExpression(); var isDesc = false; if (Current.Type is TokenType.KeywordDesc) { isDesc = true; NextToken(); } else if (Current.Type == TokenType.KeywordAsc) { NextToken(); } list.Add(new(expr, isDesc)); } while (Current.Type == TokenType.Comma && NextToken() != null); return new(list); }
            private List<ExpressionNode> ParseExpressionList() { var list = new List<ExpressionNode>(); do { list.Add(ParseExpression()); } while (Current.Type == TokenType.Comma && NextToken() != null); return list; }
            private ExpressionNode ParseExpression() => ParseTernaryExpression();
            private ExpressionNode ParseTernaryExpression() { var condition = ParseOrExpression(); if (Current.Type == TokenType.QuestionMark) { NextToken(); var thenExpr = ParseExpression(); Match(TokenType.Colon); var elseExpr = ParseTernaryExpression(); return new TernaryExpressionNode(condition, thenExpr, elseExpr); } return condition; }
            private ExpressionNode ParseOrExpression() { var left = ParseAndExpression(); while (Current.Type == TokenType.KeywordOr) { var op = NextToken().Type; left = new BinaryExpressionNode(left, op, ParseAndExpression()); } return left; }
            private ExpressionNode ParseAndExpression() { var left = ParseNotExpression(); while (Current.Type == TokenType.KeywordAnd) { var op = NextToken().Type; left = new BinaryExpressionNode(left, op, ParseNotExpression()); } return left; }
            private ExpressionNode ParseNotExpression() => Current.Type == TokenType.KeywordNot ? new UnaryExpressionNode(NextToken().Type, ParseNotExpression()) : ParseIsNullExpression();
            private ExpressionNode ParseIsNullExpression() { var left = ParseLikeExpression(); if (Current.Type == TokenType.KeywordIs) { NextToken(); var isNot = Current.Type == TokenType.KeywordNot && NextToken() != null; Match(TokenType.KeywordNull); return new IsNullExpressionNode(left, isNot); } return left; }
            private ExpressionNode ParseLikeExpression() { var left = ParseBetweenExpression(); if (Current.Type == TokenType.KeywordLike) { NextToken(); var pattern = ParseBetweenExpression(); return new LikeExpressionNode(left, pattern); } return left; }
            private ExpressionNode ParseBetweenExpression() { var left = ParseInExpression(); if (Current.Type == TokenType.KeywordBetween) { NextToken(); var lower = ParseInExpression(); Match(TokenType.KeywordAnd); var upper = ParseInExpression(); return new BetweenExpressionNode(left, lower, upper); } return left; }
            private ExpressionNode ParseInExpression() { var left = ParseComparisonExpression(); if (Current.Type == TokenType.KeywordIn || (Current.Type == TokenType.KeywordNot && Peek(1).Type == TokenType.KeywordIn)) { bool isNotIn = Current.Type == TokenType.KeywordNot && NextToken() != null; if (Current.Type == TokenType.KeywordIn) NextToken(); Match(TokenType.LeftParen); List<ExpressionNode>? values = null; SelectStatementNode? subquery = null; if (Current.Type == TokenType.KeywordSelect) { subquery = ParseSelectStatement(); } else { values = ParseExpressionList(); } Match(TokenType.RightParen); return new InExpressionNode(left, isNotIn, values, subquery); } return left; }

            private ExpressionNode ParseComparisonExpression()
            {
                var left = ParsePrimaryExpression();
                while (Current.Type is TokenType.Equals or TokenType.NotEquals or TokenType.LessThan or TokenType.LessThanOrEquals or TokenType.GreaterThan or TokenType.GreaterThanOrEquals)
                {
                    var op = NextToken().Type;
                    if (Current.Type is TokenType.KeywordAny or TokenType.KeywordSome or TokenType.KeywordAll)
                    {
                        var quantifier = NextToken().Type;
                        Match(TokenType.LeftParen);
                        if (Current.Type != TokenType.KeywordSelect)
                        {
                            throw new QueryEngineException($"Expected a subquery after '{quantifier}' but found {Current.Type}.");
                        }
                        var subquery = ParseSelectStatement();
                        Match(TokenType.RightParen);
                        return new QuantifiedExpressionNode(left, op, quantifier, subquery);
                    }
                    var right = ParsePrimaryExpression();
                    left = new BinaryExpressionNode(left, op, right);
                }
                return left;
            }

            private ExpressionNode ParsePrimaryExpression()
            {
                ExpressionNode expression;
                if (Current.Type == TokenType.KeywordCase) { expression = ParseCaseExpression(); }
                else if (Current.Type == TokenType.LeftBrace) { expression = ParseJsonObjectExpression(); }
                else if (Current.Type == TokenType.LeftBracket) { expression = ParseArrayExpression(); }
                else if (Current.Type == TokenType.KeywordExists) { NextToken(); Match(TokenType.LeftParen); var subquery = ParseSelectStatement(); Match(TokenType.RightParen); expression = new ExistsExpressionNode(subquery); }
                else if (Current.Type == TokenType.LeftParen) { NextToken(); if (Current.Type == TokenType.KeywordSelect) { expression = new SubqueryExpressionNode(ParseSelectStatement()); } else { expression = ParseExpression(); } Match(TokenType.RightParen); }
                else if (Current.Type == TokenType.Boolean) { expression = new LiteralExpressionNode(NextToken().Value); }
                else if (Current.Type == TokenType.Identifier) { expression = ParseColumnOrFunctionCall(); }
                else { expression = new LiteralExpressionNode(NextToken().Value); }

                while (Current.Type is TokenType.LeftBracket or TokenType.Dot)
                {
                    if (Current.Type == TokenType.LeftBracket) { NextToken(); var indexExpression = ParseExpression(); Match(TokenType.RightBracket); expression = new IndexExpressionNode(expression, indexExpression); }
                    else { NextToken(); var memberName = Match(TokenType.Identifier).Text; expression = new MemberAccessExpressionNode(expression, memberName); }
                }
                return expression;
            }

            private JsonObjectExpressionNode ParseJsonObjectExpression() { Match(TokenType.LeftBrace); var properties = new List<JsonPropertyNode>(); if (Current.Type != TokenType.RightBrace) { do { var nameToken = Match(TokenType.String); Match(TokenType.Colon); var valueExpr = ParseExpression(); properties.Add(new JsonPropertyNode((string)nameToken.Value!, valueExpr)); } while (Current.Type == TokenType.Comma && NextToken() != null); } Match(TokenType.RightBrace); return new JsonObjectExpressionNode(properties); }
            private ArrayExpressionNode ParseArrayExpression() { Match(TokenType.LeftBracket); var elements = new List<ExpressionNode>(); if (Current.Type != TokenType.RightBracket) { elements = ParseExpressionList(); } Match(TokenType.RightBracket); return new ArrayExpressionNode(elements); }
            private CaseExpressionNode ParseCaseExpression() { Match(TokenType.KeywordCase); var whenThens = new List<WhenThenExpressionNode>(); while (Current.Type == TokenType.KeywordWhen) { NextToken(); var when = ParseExpression(); Match(TokenType.KeywordThen); var then = ParseExpression(); whenThens.Add(new WhenThenExpressionNode(when, then)); } ExpressionNode? elseExpr = null; if (Current.Type == TokenType.KeywordElse) { NextToken(); elseExpr = ParseExpression(); } Match(TokenType.KeywordEnd); return new CaseExpressionNode(whenThens, elseExpr); }
            private OffsetLimitClauseNode ParseOffsetLimitClause() { Match(TokenType.KeywordOffset); var offsetExpr = ParsePrimaryExpression(); Match(TokenType.KeywordLimit); var limitExpr = ParsePrimaryExpression(); return new OffsetLimitClauseNode(offsetExpr, limitExpr); }

            private ExpressionNode ParseColumnOrFunctionCall()
            {
                var idToken = Match(TokenType.Identifier);
                ExpressionNode expression;
                if (Current.Type == TokenType.LeftParen) { NextToken(); var args = Current.Type == TokenType.RightParen ? new List<ExpressionNode>() : ParseExpressionList(); Match(TokenType.RightParen); expression = new FunctionCallExpressionNode(idToken.Text, args); }
                else { expression = new ColumnExpressionNode(idToken.Text); }

                while (Current.Type == TokenType.Dot)
                {
                    NextToken();
                    var memberName = Match(TokenType.Identifier).Text;
                    expression = new MemberAccessExpressionNode(expression, memberName);
                }
                return expression;
            }
        }
    }