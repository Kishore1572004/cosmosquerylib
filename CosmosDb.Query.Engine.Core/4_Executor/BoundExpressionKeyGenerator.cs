// 4_Executor/BoundExpressionKeyGenerator.cs
using CosmosDb.Query.Engine.Binder;
using System.Text;

namespace CosmosDb.Query.Engine.Executor
{
    /// <summary>
    /// Creates a canonical string key for a BoundExpression.
    /// This is used to uniquely identify structurally identical expressions,
    /// regardless of their object reference, for caching results.
    /// </summary>
    internal static class BoundExpressionKeyGenerator
    {
        public static string GenerateKey(BoundExpression expr)
        {
            var sb = new StringBuilder();
            GenerateKey(expr, sb);
            return sb.ToString();
        }

        private static void GenerateKey(BoundExpression expr, StringBuilder sb)
        {
            switch (expr)
            {
                case BoundFunctionCallExpression f:
                    sb.Append($"FUNC:{f.FunctionName.ToUpperInvariant()}(");
                    for (int i = 0; i < f.Arguments.Count; i++)
                    {
                        GenerateKey(f.Arguments[i], sb);
                        if (i < f.Arguments.Count - 1) sb.Append(',');
                    }
                    sb.Append(')');
                    break;

                case BoundColumnExpression c:
                    // Note: For caching, we assume the path is sufficient. This works for non-correlated queries.
                    sb.Append($"COL:{c.Path}");
                    break;

                case BoundLiteralExpression l:
                    sb.Append($"LIT:{(l.Value?.ToString() ?? "NULL")}");
                    break;

                case BoundBinaryExpression b:
                    sb.Append('(');
                    GenerateKey(b.Left, sb);
                    sb.Append($":{b.Operator}:");
                    GenerateKey(b.Right, sb);
                    sb.Append(')');
                    break;

                // Add other simple expression types if they can appear in a cacheable query
                default:
                    sb.Append($"UNSUPPORTED_EXPR_TYPE:{expr.GetType().Name}");
                    break;
            }
        }
    }
}