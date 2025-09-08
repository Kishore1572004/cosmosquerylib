using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor;

public sealed class ExpressionEvaluator
{
    private readonly Row _row;
    private readonly ExecutionContext _context;

    public ExpressionEvaluator(Row row, ExecutionContext context) { _row = row; _context = context; }

    public async Task<object> EvaluateAsync(BoundExpression expression)
    {
        return expression switch
        {
            BoundLiteralExpression l => l.Value,
            BoundColumnExpression c => EvaluateColumn(c),
            BoundBinaryExpression b => await EvaluateBinaryExpressionAsync(b),
            BoundTernaryExpression t => await EvaluateTernaryExpressionAsync(t),
            BoundFunctionCallExpression f => await EvaluateFunctionCallAsync(f),
            BoundSubqueryExpression s => await EvaluateSubqueryAsync(s),
            BoundUnaryExpression u => await EvaluateUnaryExpressionAsync(u),
            BoundIndexExpression i => await EvaluateIndexExpressionAsync(i),
            BoundCaseExpression c => await EvaluateCaseExpressionAsync(c),
            BoundJsonObjectExpression j => await EvaluateJsonObjectAsync(j),
            _ => throw new QueryEngineException($"Expression evaluation not implemented for {expression.GetType().Name}")
        };
    }

    private async Task<object> EvaluateTernaryExpressionAsync(BoundTernaryExpression t)
    {
        var conditionResult = await EvaluateAsync(t.Condition);
        if (conditionResult is true)
        {
            return await EvaluateAsync(t.ThenExpression);
        }
        else
        {
            return await EvaluateAsync(t.ElseExpression);
        }
    }

    private async Task<JObject> EvaluateJsonObjectAsync(BoundJsonObjectExpression jsonObj)
    {
        var resultObject = new JObject();
        foreach (var prop in jsonObj.Properties)
        {
            var propValue = await EvaluateAsync(prop.Value);
            resultObject[prop.Key] = JToken.FromObject(propValue ?? JValue.CreateNull());
        }
        return resultObject;
    }

    // MODIFICATION START: This method now uses a case-insensitive helper to resolve property paths.
    private object EvaluateColumn(BoundColumnExpression column)
    {
        // Handle resolution of LET variables first
        if (column.DataSource is BoundLetDataSource)
        {
            if (_row.Values.TryGetValue($"{column.DataSource.Alias}.Value", out var letValue))
            {
                if (column.Path == "$SELF" || letValue == null) return letValue;
                if (letValue is JToken token)
                {
                    // Use the case-insensitive helper
                    var selected = SelectTokenCaseInsensitive(token, column.Path);
                    return (selected as JValue)?.Value ?? selected;
                }
            }
            return null;
        }

        // Handle resolution from physical table sources
        if (_row.Values.TryGetValue($"{column.DataSource.Alias}.Document", out var docToken) && docToken is JObject doc)
        {
            if (column.Path == "$SELF") return doc;
            // Use the case-insensitive helper
            var selectedToken = SelectTokenCaseInsensitive(doc, column.Path);
            return (selectedToken as JValue)?.Value ?? selectedToken;
        }

        if (_row.Values.TryGetValue($"{column.DataSource.Alias}.{column.Path}", out var primitiveValue))
        {
            return primitiveValue;
        }

        return null;
    }
    // MODIFICATION END

    // MODIFICATION START: New helper method for case-insensitive JObject path navigation.
    private static JToken SelectTokenCaseInsensitive(JToken token, string path)
    {
        JToken current = token;
        foreach (var segment in path.Split('.'))
        {
            if (current == null) return null;
            if (current is JObject jObj)
            {
                // Find the property by doing a case-insensitive name comparison
                var prop = jObj.Properties()
                    .FirstOrDefault(p => p.Name.Equals(segment, StringComparison.OrdinalIgnoreCase));
                current = prop?.Value;
            }
            else
            {
                return null; // Cannot navigate further into a non-object.
            }
        }
        return current;
    }
    // MODIFICATION END

    private async Task<object> EvaluateBinaryExpressionAsync(BoundBinaryExpression b)
    {
        var left = await EvaluateAsync(b.Left);
        var right = await EvaluateAsync(b.Right);

        return b.Operator switch
        {
            Parser.TokenType.Equals => TypeSafeComparer.Equals(left, right),
            Parser.TokenType.NotEquals => !TypeSafeComparer.Equals(left, right),
            Parser.TokenType.GreaterThan => TypeSafeComparer.Compare(left, right) > 0,
            Parser.TokenType.GreaterThanOrEquals => TypeSafeComparer.Compare(left, right) >= 0,
            Parser.TokenType.LessThan => TypeSafeComparer.Compare(left, right) < 0,
            Parser.TokenType.LessThanOrEquals => TypeSafeComparer.Compare(left, right) <= 0,
            Parser.TokenType.KeywordAnd => (left is true) && (right is true),
            Parser.TokenType.KeywordOr => (left is true) || (right is true),
            _ => throw new QueryEngineException($"Binary operator '{b.Operator}' not implemented.")
        };
    }

    private async Task<object> EvaluateUnaryExpressionAsync(BoundUnaryExpression u)
    {
        var operand = await EvaluateAsync(u.Operand);
        return u.Operator switch
        {
            Parser.TokenType.KeywordNot => operand is not true,
            _ => throw new QueryEngineException($"Unary operator '{u.Operator}' not implemented.")
        };
    }

    private async Task<object> EvaluateIndexExpressionAsync(BoundIndexExpression i)
    {
        var source = await EvaluateAsync(i.Source);
        var indexObj = await EvaluateAsync(i.Index);

        if (source == null || indexObj == null) return null;

        long index;
        try { index = Convert.ToInt64(indexObj); } catch { return null; }

        var intIndex = (int)index;

        if (source is JArray array) { if (intIndex >= 0 && intIndex < array.Count) { var token = array[intIndex]; return (token as JValue)?.Value ?? token; } }
        else if (source is IList list) { if (intIndex >= 0 && intIndex < list.Count) { return list[intIndex]; } }

        return null;
    }

    private async Task<object> EvaluateCaseExpressionAsync(BoundCaseExpression c)
    {
        foreach (var whenThen in c.WhenThenClauses) { if (await EvaluateAsync(whenThen.When) is true) { return await EvaluateAsync(whenThen.Then); } }
        return c.ElseExpression != null ? await EvaluateAsync(c.ElseExpression) : null;
    }

    private async Task<object> EvaluateFunctionCallAsync(BoundFunctionCallExpression func)
    {
        if (func.FunctionName.Equals("JSON_QUERY", StringComparison.OrdinalIgnoreCase)) { var value = await EvaluateAsync(func.Arguments[0]); return new JsonQueryResult(JToken.FromObject(value ?? JValue.CreateNull()).ToString()); }

        var args = new List<object>();
        foreach (var arg in func.Arguments) { args.Add(await EvaluateAsync(arg)); }

        return func.FunctionName.ToUpperInvariant() switch
        {
            "UPPER" => (args[0] as string)?.ToUpper(),
            "LOWER" => (args[0] as string)?.ToLower(),
            "ARRAY_LENGTH" => (args[0] as JArray)?.Count ?? (args[0] as ICollection)?.Count,
            "ARRAY_TO_STRING" => args[0] switch { JArray arr => string.Join(args[1]?.ToString() ?? "", arr.Select(t => (t as JValue)?.Value?.ToString() ?? t.ToString())), IEnumerable en => string.Join(args[1]?.ToString() ?? "", en.Cast<object>().Select(o => o?.ToString())), _ => null },
            "COUNT" => (args[0] as IEnumerable<object>)?.Count() ?? 0,
            "IS_DEFINED" => args[0] != null,
            "IS_NULL" => args[0] is null or JValue { Type: JTokenType.Null },
            "IS_STRING" => args[0] is string or JValue { Type: JTokenType.String },
            "IS_NUMBER" => args[0] is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal or JValue { Type: JTokenType.Float } or JValue { Type: JTokenType.Integer },
            "IS_BOOL" => args[0] is bool or JValue { Type: JTokenType.Boolean },
            "IS_OBJECT" => args[0] is JObject,
            "IS_ARRAY" => args[0] is JArray or ICollection,
            _ => throw new QueryEngineException($"Scalar function '{func.FunctionName}' not implemented in evaluator.")
        };
    }

    private async Task<object> EvaluateSubqueryAsync(BoundSubqueryExpression subqueryExpr)
    {
        var injector = new CorrelatedValueInjector(_row, _context);
        var parameterizedSubquery = (BoundQuery)await injector.VisitAsync(subqueryExpr.Subquery);
        var results = await _context.SubqueryExecutor(parameterizedSubquery);

        if (results.Any() && results[0].Values.Count == 1 && results[0].Values.ContainsKey("VALUE")) { return results.Select(r => r.Values["VALUE"]).ToList(); }

        return results.Select(r => r.ToJToken()).ToList();
    }
}

internal static class TypeSafeComparer
{
    public static bool Equals(object left, object right)
    {
        if (left == null || right == null)
        {
            return left == right;
        }

        try
        {
            if (left is IConvertible && right is IConvertible)
            {
                var convertedRight = Convert.ChangeType(right, left.GetType());
                return left.Equals(convertedRight);
            }
            return left.Equals(right);
        }
        catch
        {
            return string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);
        }
    }

    public static int Compare(object left, object right)
    {
        if (left == null && right == null) return 0;
        if (left == null) return -1;
        if (right == null) return 1;

        if (left is IComparable comparableLeft)
        {
            try
            {
                if (left is IConvertible && right is IConvertible)
                {
                    var convertedRight = Convert.ChangeType(right, left.GetType());
                    return comparableLeft.CompareTo(convertedRight);
                }
                return comparableLeft.CompareTo(right);
            }
            catch
            {
                return string.Compare(left.ToString(), right.ToString(), StringComparison.Ordinal);
            }
        }

        return string.Compare(left.ToString(), right.ToString(), StringComparison.Ordinal);
    }
}