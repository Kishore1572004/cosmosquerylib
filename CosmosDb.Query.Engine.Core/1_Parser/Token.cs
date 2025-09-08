namespace CosmosDb.Query.Engine.Parser;
public record Token(TokenType Type, int Position, string Text, object Value = null);