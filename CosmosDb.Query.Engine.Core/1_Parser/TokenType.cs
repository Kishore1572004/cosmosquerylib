// Parser/TokenType.cs
namespace CosmosDb.Query.Engine.Parser
{
    public enum TokenType
    {
        EndOfFile, Invalid, Whitespace, Number, String, Identifier, Comma, Dot, Star, LeftParen, RightParen, Equals, NotEquals, LessThan, GreaterThan, LessThanOrEquals, GreaterThanOrEquals,
        LeftBrace, RightBrace, Colon, LeftBracket, RightBracket, QuestionMark, Semicolon,
        KeywordOffset, KeywordLimit, Boolean, KeywordBetween, KeywordLike, KeywordIs, KeywordNull,
        KeywordSelect, KeywordValue, KeywordDistinct, KeywordTop, KeywordFrom, KeywordWhere, KeywordJoin, KeywordOn, KeywordIn, KeywordAs, KeywordAnd, KeywordOr, KeywordNot, KeywordExists, KeywordUnion, KeywordAll, KeywordGroupBy, KeywordHaving, KeywordOrderBy, KeywordAsc, KeywordDesc, KeywordCase, KeywordWhen, KeywordThen, KeywordElse, KeywordEnd, KeywordLeft, KeywordRight, KeywordFull, KeywordOuter, KeywordInner,
        KeywordFor, KeywordJson, KeywordPath, KeywordApply, KeywordLet,
        KeywordCross,

        // ADD THESE NEW KEYWORDS FOR QUANTIFIED PREDICATES
        KeywordAny,
        KeywordSome
    }
}