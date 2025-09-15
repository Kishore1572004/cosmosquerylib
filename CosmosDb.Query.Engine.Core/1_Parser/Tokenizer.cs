// Parser/Tokenizer.cs
using System;
using System.Collections.Generic;

namespace CosmosDb.Query.Engine.Parser
{
    public sealed class Tokenizer
    {
        private readonly string _text;
        private int _position;
        private static readonly Dictionary<string, TokenType> Keywords = new(StringComparer.OrdinalIgnoreCase)
        {
            { "SELECT", TokenType.KeywordSelect }, { "VALUE", TokenType.KeywordValue }, { "DISTINCT", TokenType.KeywordDistinct },
            { "TOP", TokenType.KeywordTop }, { "FROM", TokenType.KeywordFrom }, { "WHERE", TokenType.KeywordWhere },
            { "JOIN", TokenType.KeywordJoin }, { "ON", TokenType.KeywordOn }, { "AS", TokenType.KeywordAs },
            { "AND", TokenType.KeywordAnd }, { "OR", TokenType.KeywordOr }, { "NOT", TokenType.KeywordNot },
            { "LIKE", TokenType.KeywordLike }, { "IN", TokenType.KeywordIn }, { "BETWEEN", TokenType.KeywordBetween },
            { "EXISTS", TokenType.KeywordExists }, { "UNION", TokenType.KeywordUnion }, { "ALL", TokenType.KeywordAll },
            
            // THE FIX: Add "BY" to the keyword dictionary.
            { "BY", TokenType.KeywordBy },

            { "GROUP", TokenType.KeywordGroupBy }, { "HAVING", TokenType.KeywordHaving },
            { "ORDER", TokenType.KeywordOrderBy }, { "ASC", TokenType.KeywordAsc }, { "DESC", TokenType.KeywordDesc },
            { "CASE", TokenType.KeywordCase }, { "WHEN", TokenType.KeywordWhen }, { "THEN", TokenType.KeywordThen },
            { "ELSE", TokenType.KeywordElse }, { "END", TokenType.KeywordEnd }, { "LEFT", TokenType.KeywordLeft },
            { "RIGHT", TokenType.KeywordRight }, { "FULL", TokenType.KeywordFull }, { "OUTER", TokenType.KeywordOuter },
            { "INNER", TokenType.KeywordInner }, { "OFFSET", TokenType.KeywordOffset }, { "LIMIT", TokenType.KeywordLimit },
            { "true", TokenType.Boolean }, { "false", TokenType.Boolean }, { "IS", TokenType.KeywordIs },
            { "NULL", TokenType.KeywordNull }, { "FOR", TokenType.KeywordFor }, { "JSON", TokenType.KeywordJson },
            { "PATH", TokenType.KeywordPath }, { "APPLY", TokenType.KeywordApply }, { "LET", TokenType.KeywordLet },
            { "CROSS", TokenType.KeywordCross },
            { "ANY", TokenType.KeywordAny },
            { "SOME", TokenType.KeywordSome }
        };

        public Tokenizer(string text) => _text = text;

        private char Current => _position >= _text.Length ? '\0' : _text[_position];
        private void Next() => _position++;

        public List<Token> GetAllTokens()
        {
            var tokens = new List<Token>();
            Token token;
            do
            {
                token = GetNextToken();
                if (token.Type != TokenType.Whitespace) tokens.Add(token);
            } while (token.Type != TokenType.EndOfFile);
            return tokens;
        }

        private Token GetNextToken()
        {
            if (_position >= _text.Length) return new Token(TokenType.EndOfFile, _position, "\0");
            if (char.IsWhiteSpace(Current)) { var s = _position; while (char.IsWhiteSpace(Current)) Next(); return new Token(TokenType.Whitespace, s, _text[s.._position]); }
            if (char.IsLetter(Current) || Current == '_') { var s = _position; while (char.IsLetterOrDigit(Current) || Current == '_') Next(); var t = _text[s.._position]; var type = Keywords.GetValueOrDefault(t, TokenType.Identifier); if (type == TokenType.Boolean) { return new Token(type, s, t, bool.Parse(t)); } return new Token(type, s, t); }
            if (char.IsDigit(Current)) { var start = _position; bool hasDecimal = false; while (_position < _text.Length && char.IsDigit(_text[_position])) { _position++; } if (_position < _text.Length && _text[_position] == '.') { hasDecimal = true; _position++; while (_position < _text.Length && char.IsDigit(_text[_position])) { _position++; } } var text = _text[start.._position]; if (hasDecimal) { if (double.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d)) return new Token(TokenType.Number, start, text, d); } else { if (int.TryParse(text, out var i)) return new Token(TokenType.Number, start, text, i); } return new Token(TokenType.Invalid, start, text); }
            if (Current == '\'' || Current == '"') { var quote = Current; Next(); var s = _position; while (Current != quote && Current != '\0') Next(); var t = _text[s.._position].Replace("''", "'").Replace($"{quote}{quote}", $"{quote}"); if (Current == quote) Next(); return new Token(TokenType.String, s, t, t); }

            return Current switch
            {
                '.' => new Token(TokenType.Dot, _position++, "."),
                ',' => new Token(TokenType.Comma, _position++, ","),
                '*' => new Token(TokenType.Star, _position++, "*"),
                '(' => new Token(TokenType.LeftParen, _position++, "("),
                ')' => new Token(TokenType.RightParen, _position++, ")"),
                '{' => new Token(TokenType.LeftBrace, _position++, "{"),
                '}' => new Token(TokenType.RightBrace, _position++, "}"),
                '[' => new Token(TokenType.LeftBracket, _position++, "["),
                ']' => new Token(TokenType.RightBracket, _position++, "]"),
                ':' => new Token(TokenType.Colon, _position++, ":"),
                '?' => new Token(TokenType.QuestionMark, _position++, "?"),
                ';' => new Token(TokenType.Semicolon, _position++, ";"),
                '=' => new Token(TokenType.Equals, _position++, "="),
                '!' when _position + 1 < _text.Length && _text[_position + 1] == '=' => new Token(TokenType.NotEquals, _position += 2, "!="),
                '<' when _position + 1 < _text.Length && _text[_position + 1] == '>' => new Token(TokenType.NotEquals, _position += 2, "<>"),
                '<' when _position + 1 < _text.Length && _text[_position + 1] == '=' => new Token(TokenType.LessThanOrEquals, _position += 2, "<="),
                '<' => new Token(TokenType.LessThan, _position++, "<"),
                '>' when _position + 1 < _text.Length && _text[_position + 1] == '=' => new Token(TokenType.GreaterThanOrEquals, _position += 2, ">="),
                '>' => new Token(TokenType.GreaterThan, _position++, ">"),
                _ => new Token(TokenType.Invalid, _position++, _text.Substring(_position - 1, 1))
            };
        }
    }
}