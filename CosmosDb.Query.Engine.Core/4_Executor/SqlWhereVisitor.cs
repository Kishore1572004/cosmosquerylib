// 4_Executor/SqlWhereVisitor.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Parser;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class SqlWhereVisitor
    {
        public string Translate(BoundExpression? e, string a)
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
                case BoundColumnExpression c: BuildFullPath(c, sb, a); break;
                case BoundMemberAccessExpression m: BuildFullPath(m, sb, a); break;
                case BoundBinaryExpression b:
                    sb.Append('('); Build(b.Left, sb, a); sb.Append($" {TokenToOp(b.Operator)} "); Build(b.Right, sb, a); sb.Append(')');
                    break;
                case BoundLiteralExpression l:
                    sb.Append(FormatValueForSql(l.Value));
                    break;
                case BoundUnaryExpression u:
                    if (u.Operator == TokenType.KeywordNot) { sb.Append("(NOT "); Build(u.Operand, sb, a); sb.Append(')'); }
                    else { throw new System.NotImplementedException($"SQL translation for unary operator '{u.Operator}' not implemented."); }
                    break;
                case BoundFunctionCallExpression f:
                    sb.Append($"{f.FunctionName.ToUpperInvariant()}(");
                    var funcArgs = f.Arguments.Select(arg => {
                        var tempSb = new StringBuilder();
                        Build(arg, tempSb, a);
                        return tempSb.ToString();
                    });
                    sb.Append(string.Join(", ", funcArgs));
                    sb.Append(')');
                    break;
                case BoundInExpression i:
                    if (i.Subquery != null)
                    {
                        throw new System.NotImplementedException("SQL translation for IN subqueries is not supported for pushdown.");
                    }
                    if (i.Values == null || !i.Values.Any())
                    {
                        sb.Append(i.IsNotIn ? "(1=1)" : "(1=0)");
                        break;
                    }

                    Build(i.TestExpression, sb, a);
                    sb.Append(i.IsNotIn ? " NOT IN (" : " IN (");

                    // =================================================================================
                    // THE DEFINITIVE FIX: Replaced the buggy for-loop with a robust string.Join.
                    // This guarantees that no trailing comma will ever be generated.
                    // =================================================================================
                    var valueStrings = i.Values.Select(val =>
                    {
                        // Each value in the IN list could be a literal, a function call, etc.
                        // We recursively call Build for each one to get its SQL representation.
                        var tempSb = new StringBuilder();
                        Build(val, tempSb, a);
                        return tempSb.ToString();
                    });
                    sb.Append(string.Join(", ", valueStrings));

                    sb.Append(')');
                    break;

                default:
                    throw new System.NotImplementedException($"SQL translation for {e.GetType().Name} not implemented.");
            }
        }

        private void BuildFullPath(BoundExpression e, StringBuilder sb, string rootAlias)
        {
            var pathSegments = new Stack<string>();
            var current = e;

            while (current is BoundMemberAccessExpression memberAccess)
            {
                pathSegments.Push(memberAccess.MemberName);
                current = memberAccess.Source;
            }

            if (current is BoundColumnExpression col)
            {
                if (col.Path != "$SELF")
                {
                    var innerSegments = col.Path.Split('.');
                    for (int i = innerSegments.Length - 1; i >= 0; i--)
                    {
                        pathSegments.Push(innerSegments[i]);
                    }
                }

                sb.Append(rootAlias);
                while (pathSegments.Count > 0)
                {
                    sb.Append($"[\"{pathSegments.Pop()}\"]");
                }
            }
            else
            {
                Build(current, sb, rootAlias);
                while (pathSegments.Count > 0)
                {
                    sb.Append($".{pathSegments.Pop()}");
                }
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
            _ => throw new System.NotSupportedException($"The operator {t} cannot be translated to SQL WHERE.")
        };

        private string FormatValueForSql(object? value)
        {
            if (value is string s) { return $"'{s.Replace("'", "''")}'"; }
            if (value is bool b) { return b ? "true" : "false"; }
            if (value is double d) { return d.ToString(CultureInfo.InvariantCulture); }
            if (value is int i) { return i.ToString(); }
            if (value is long l) { return l.ToString(); }
            if (value is decimal m) { return m.ToString(CultureInfo.InvariantCulture); }
            if (value is null) { return "null"; }
            return value.ToString();
        }
    }
}