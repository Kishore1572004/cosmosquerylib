// 4_Executor/ExpressionToDynamicLinqVisitor.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser;
using System;
using System.Linq;
using System.Text;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class ExpressionToDynamicLinqVisitor
    {
        private readonly bool _inGroupingContext;
        public ExpressionToDynamicLinqVisitor(bool inGroupingContext = false) => _inGroupingContext = inGroupingContext;

        public string Visit(BoundExpression expr)
        {
            return expr switch
            {
                BoundLiteralExpression l => FormatValue(l.Value),
                BoundColumnExpression c => VisitColumn(c),
                BoundFunctionCallExpression f => VisitFunction(f),
                BoundBinaryExpression b => $"({Visit(b.Left)} {TokenToOp(b.Operator)} {Visit(b.Right)})",
                BoundUnaryExpression u => $"({TokenToOp(u.Operator)}({Visit(u.Operand)}))",
                BoundCaseExpression c => VisitCase(c),
                BoundJsonObjectExpression j => VisitJsonObject(j),
                BoundSubqueryExpression => "null",
                _ => throw new QueryEngineException($"Unsupported expression for Dynamic LINQ translation: {expr.GetType().Name}")
            };
        }

        private string VisitColumn(BoundColumnExpression c)
        {
            var sanitizedPath = c.Path.Replace('.', '_');
            if (_inGroupingContext && !IsInsideAggregate(c))
            {
                return $"Key.{c.DataSource.Alias}_{sanitizedPath}";
            }
            return $"it.{c.DataSource.Alias}_{sanitizedPath}";
        }

        private string VisitFunction(BoundFunctionCallExpression f)
        {
            if (_inGroupingContext && BoundAggregateFunctions.TryGet(f.FunctionName, out _))
            {
                if (!f.Arguments.Any() && f.FunctionName.Equals("COUNT", StringComparison.OrdinalIgnoreCase))
                {
                    return "it.Count()";
                }

                // Inside an aggregate, the context for the argument is the pre-grouped set of rows
                var argumentVisitor = new ExpressionToDynamicLinqVisitor(inGroupingContext: false);
                string argumentString = argumentVisitor.Visit(f.Arguments[0]);

                // Dynamic LINQ aggregates are called on the group itself (it)
                return $"it.{f.FunctionName}({argumentString})";
            }

            var args = string.Join(", ", f.Arguments.Select(Visit));

            return f.FunctionName.ToUpperInvariant() switch
            {
                "ISNULL" => $"({Visit(f.Arguments[0])} ?? {Visit(f.Arguments[1])})",
                "ARRAY_TO_STRING" => $"string.Join({Visit(f.Arguments[1])}, {Visit(f.Arguments[0])})",
                _ => $"{f.FunctionName.ToUpper()}({args})"
            };
        }

        private string VisitCase(BoundCaseExpression c)
        {
            var sb = new StringBuilder();
            sb.Append("(");
            foreach (var whenThen in c.WhenThenClauses) { sb.Append($"({Visit(whenThen.When)} ? {Visit(whenThen.Then)} :"); }
            sb.Append(c.ElseExpression != null ? $" {Visit(c.ElseExpression)}" : " null");
            foreach (var _ in c.WhenThenClauses) { sb.Append(")"); }
            sb.Append(")");
            return sb.ToString();
        }

        private string VisitJsonObject(BoundJsonObjectExpression jsonObject)
        {
            var properties = jsonObject.Properties
                .Select(p => $"{Visit(p.Value)} as {p.Key}")
                .ToList();

            return $"new ({string.Join(", ", properties)})";
        }

        private string FormatValue(object value)
        {
            if (value is string s) return $"\"{s.Replace("\"", "\\\"")}\"";
            if (value is bool b) return b ? "true" : "false";
            if (value is null) return "null";
            return value.ToString();
        }

        private string TokenToOp(TokenType t) => t switch
        {
            TokenType.Equals => "==",
            TokenType.NotEquals => "!=",
            TokenType.GreaterThan => ">",
            TokenType.GreaterThanOrEquals => ">=",
            TokenType.LessThan => "<",
            TokenType.LessThanOrEquals => "<=",
            TokenType.KeywordAnd => "and",
            TokenType.KeywordOr => "or",
            TokenType.KeywordNot => "!",
            _ => throw new QueryEngineException($"Operator {t} cannot be translated to Dynamic LINQ.")
        };

        // This is a placeholder; a full implementation might need to track nesting level.
        private bool IsInsideAggregate(BoundExpression expr) => false;
    }
}