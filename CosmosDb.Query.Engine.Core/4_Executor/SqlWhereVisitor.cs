using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Parser;
using System.Text;

namespace CosmosDb.Query.Engine.Executor;

public sealed class SqlWhereVisitor
{
    public string Translate(BoundExpression e, string a)
    {
        if (e == null) return "1=1";
        var sb = new StringBuilder();
        Build(e, sb, a);
        return sb.ToString();
    }

    private void Build(BoundExpression e, StringBuilder sb, string a)
    {
        switch (e)
        {
            case BoundBinaryExpression b:
                sb.Append('(');
                Build(b.Left, sb, a);
                sb.Append($" {TokenToOp(b.Operator)} ");
                Build(b.Right, sb, a);
                sb.Append(')');
                break;

            case BoundColumnExpression c:
                sb.Append($"{a}.{c.Path}");
                break;

            case BoundLiteralExpression l:
                sb.Append(FormatValueForSql(l.Value));
                break;

            case BoundUnaryExpression u:
                if (u.Operator == TokenType.KeywordNot)
                {
                    sb.Append("(NOT ");
                    Build(u.Operand, sb, a);
                    sb.Append(')');
                }
                else
                {
                    throw new NotImplementedException($"SQL translation for unary operator '{u.Operator}' not implemented.");
                }
                break;

            case BoundFunctionCallExpression f:
                sb.Append($"{f.FunctionName}(");
                for (int i = 0; i < f.Arguments.Count; i++)
                {
                    Build(f.Arguments[i], sb, a);
                    if (i < f.Arguments.Count - 1)
                    {
                        sb.Append(", ");
                    }
                }
                sb.Append(')');
                break;

            case BoundInExpression i:
                if (i.Subquery != null)
                {
                    // This is by design. The optimizer is responsible for identifying this case and leaving it
                    // for the in-memory NestedLoopApplyOperator. If this exception is thrown, it indicates
                    // a bug in the optimizer or physical plan builder.
                    throw new NotImplementedException("SQL translation for IN subqueries is not supported for pushdown to Cosmos DB. This should be handled by an in-memory operator.");
                }
                Build(i.TestExpression, sb, a);
                sb.Append(i.IsNotIn ? " NOT IN (" : " IN (");
                for (int j = 0; j < i.Values.Count; j++)
                {
                    Build(i.Values[j], sb, a);
                    if (j < i.Values.Count - 1)
                    {
                        sb.Append(", ");
                    }
                }
                sb.Append(')');
                break;

            case BoundJsonObjectExpression j:
                sb.Append('{');
                var props = j.Properties.ToList();
                for (int i = 0; i < props.Count; i++)
                {
                    var prop = props[i];
                    sb.Append($"'{prop.Key}':");
                    Build(prop.Value, sb, a);
                    if (i < props.Count - 1) { sb.Append(','); }
                }
                sb.Append('}');
                break;

            case BoundArrayExpression arr:
                sb.Append('[');
                var elements = arr.Elements.ToList();
                for (int i = 0; i < elements.Count; i++)
                {
                    Build(elements[i], sb, a);
                    if (i < elements.Count - 1)
                    {
                        sb.Append(',');
                    }
                }
                sb.Append(']');
                break;

            case BoundBetweenExpression btw:
                sb.Append('(');
                Build(btw.TestExpression, sb, a);
                sb.Append(" BETWEEN ");
                Build(btw.LowerBound, sb, a);
                sb.Append(" AND ");
                Build(btw.UpperBound, sb, a);
                sb.Append(')');
                break;

            case BoundLikeExpression l:
                sb.Append('(');
                Build(l.Left, sb, a);
                sb.Append(" LIKE ");
                Build(l.Pattern, sb, a);
                sb.Append(')');
                break;

            case BoundIsNullExpression i:
                sb.Append('(');
                Build(i.Expression, sb, a);
                sb.Append(i.IsNot ? " IS NOT NULL" : " IS NULL");
                sb.Append(')');
                break;

            default:
                throw new NotImplementedException($"SQL translation for {e.GetType().Name} not implemented.");
        }
    }

    private string TokenToOp(TokenType t) => t switch
    {
        TokenType.Equals => "=",
        TokenType.NotEquals => "!=",
        TokenType.GreaterThan => ">",
        TokenType.GreaterThanOrEquals => ">=",
        TokenType.LessThan => "<",
        TokenType.LessThanOrEquals => "<=",
        TokenType.KeywordAnd => "AND",
        TokenType.KeywordOr => "OR",
        _ => throw new NotSupportedException($"The operator {t} cannot be translated to SQL WHERE.")
    };

    private string FormatValueForSql(object value)
    {
        if (value is string s) { return $"'{s.Replace("'", "''")}'"; }
        if (value is bool b) { return b ? "true" : "false"; }
        if (value is double d) { return d.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        if (value is int i) { return i.ToString(); }
        return value?.ToString() ?? "null";
    }
}