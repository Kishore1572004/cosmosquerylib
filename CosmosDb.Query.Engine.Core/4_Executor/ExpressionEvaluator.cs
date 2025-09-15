// 4_Executor/ExpressionEvaluator.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class ExpressionEvaluator
    {
        private readonly Row _row;
        private readonly ExecutionContext _context;
        private readonly IReadOnlyDictionary<string, object> _computedAggregates;

        public ExpressionEvaluator(Row row, ExecutionContext context) : this(row, context, null) { }
        public ExpressionEvaluator(Row row, ExecutionContext context, IReadOnlyDictionary<string, object>? computedAggregates)
        {
            _row = row;
            _context = context;
            _computedAggregates = computedAggregates ?? new Dictionary<string, object>();
        }

        public async Task<object?> EvaluateAsync(BoundExpression expression)
        {
            return expression switch
            {
                BoundLiteralExpression l => l.Value,
                BoundColumnExpression c => EvaluateColumn(c),
                BoundBinaryExpression b => await EvaluateBinaryExpressionAsync(b),
                BoundTernaryExpression t => await EvaluateTernaryExpressionAsync(t),
                BoundFunctionCallExpression f => await EvaluateFunctionCallAsync(f),
                BoundMemberAccessExpression m => await EvaluateMemberAccessAsync(m),
                BoundSubqueryExpression s => await EvaluateSubqueryAsync(s),
                BoundUnaryExpression u => await EvaluateUnaryExpressionAsync(u),
                BoundIndexExpression i => await EvaluateIndexExpressionAsync(i),
                BoundCaseExpression c => await EvaluateCaseExpressionAsync(c),
                BoundJsonObjectExpression j => await EvaluateJsonObjectAsync(j),
                BoundBetweenExpression b => await EvaluateBetweenExpressionAsync(b),
                BoundIsNullExpression i => await EvaluateIsNullExpressionAsync(i),
                BoundExistsExpression e => await EvaluateExistsExpressionAsync(e),
                BoundInExpression inExpr => await EvaluateInExpressionAsync(inExpr),
                BoundLikeExpression l => await EvaluateLikeExpressionAsync(l),
                BoundQuantifiedExpression q => await EvaluateQuantifiedExpressionAsync(q),
                _ => throw new QueryEngineException($"Expression evaluation not implemented for {expression.GetType().Name}")
            };
        }

        private object? EvaluateColumn(BoundColumnExpression column)
        {
            object? sourceObject = null;
            string documentKey = $"{column.DataSource.Alias}.Document";
            if (_row.Values.TryGetValue(documentKey, out var docValue)) { sourceObject = docValue; }
            else if (_row.Values.TryGetValue($"{column.DataSource.Alias}.Value", out var letValue)) { sourceObject = letValue; }
            else if (column.Path == "$SELF" && _row.Values.TryGetValue($"{column.DataSource.Alias}.{column.DataSource.Alias}", out var primitiveValue)) { return primitiveValue; }
            else if (_row.Values.TryGetValue($"{column.DataSource.Alias}.{column.Path}", out var flatValue)) { return flatValue; }

            if (sourceObject == null)
            {
                if (_row.Values.TryGetValue(column.DataSource.Alias, out var aliasValue)) { sourceObject = aliasValue; }
                else { return null; }
            }
            if (column.Path == "$SELF") { return sourceObject; }

            var token = sourceObject as JToken ?? JToken.FromObject(sourceObject);
            var selectedToken = SelectTokenCaseInsensitive(token, column.Path);
            return (selectedToken as JValue)?.Value ?? selectedToken;
        }

        private async Task<object?> EvaluateMemberAccessAsync(BoundMemberAccessExpression m)
        {
            var source = await EvaluateAsync(m.Source);
            if (source == null) { return null; }
            var token = source as JToken ?? JToken.FromObject(source);
            var selectedToken = SelectTokenCaseInsensitive(token, m.MemberName);
            return (selectedToken as JValue)?.Value ?? selectedToken;
        }

        private static JToken? SelectTokenCaseInsensitive(JToken token, string path)
        {
            if (token == null || path == null) return null;
            JToken current = token;
            foreach (var segment in path.Split('.'))
            {
                if (current is JObject jObj)
                {
                    var prop = jObj.Properties().FirstOrDefault(p => p.Name.Equals(segment, StringComparison.OrdinalIgnoreCase));
                    current = prop?.Value;
                    if (current == null) return null;
                }
                else { return null; }
            }
            return current;
        }

        private async Task<object?> EvaluateFunctionCallAsync(BoundFunctionCallExpression func)
        {
            if (_computedAggregates != null) { var key = BoundExpressionKeyGenerator.GenerateKey(func); if (_computedAggregates.TryGetValue(key, out var value)) { return value; } }
            var args = new List<object?>();
            foreach (var arg in func.Arguments)
            {
                args.Add(await EvaluateAsync(arg));
            }

            switch (func.FunctionName.ToUpperInvariant())
            {
                case "GETCURRENTDATETIME":
                    return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");

                case "DATETIMEADD":
                    if (args.Count != 3 || args[0] is not string datePart || !IsNumeric(args[1]) || args[2] == null) { return null; }
                    if (!TryParseDateTime(args[2], out var baseDate)) { return null; }
                    var numberToAdd = Convert.ToDouble(args[1]);
                    DateTime newDate;
                    switch (datePart.ToLowerInvariant())
                    {
                        case "year": case "yy": case "yyyy": newDate = baseDate.AddYears((int)numberToAdd); break;
                        case "quarter": case "qq": case "q": newDate = baseDate.AddMonths((int)numberToAdd * 3); break;
                        case "month": case "mm": case "m": newDate = baseDate.AddMonths((int)numberToAdd); break;
                        case "day": case "dd": case "d": newDate = baseDate.AddDays(numberToAdd); break;
                        case "hour": case "hh": newDate = baseDate.AddHours(numberToAdd); break;
                        case "minute": case "mi": case "n": newDate = baseDate.AddMinutes(numberToAdd); break;
                        case "second": case "ss": case "s": newDate = baseDate.AddSeconds(numberToAdd); break;
                        case "millisecond": case "ms": newDate = baseDate.AddMilliseconds(numberToAdd); break;
                        default: return null;
                    }
                    return newDate.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");

                case "DATETIMEDIFF":
                    if (args.Count != 3 || args[0] is not string datePartDiff || args[1] == null || args[2] == null) { return null; }
                    if (!TryParseDateTime(args[1], out var startDate) || !TryParseDateTime(args[2], out var endDate)) { return null; }
                    TimeSpan diff = endDate - startDate;
                    return datePartDiff.ToLowerInvariant() switch
                    {
                        "year" => (long)(endDate.Year - startDate.Year),
                        "month" => (long)((endDate.Year - startDate.Year) * 12 + endDate.Month - startDate.Month),
                        "day" => (long)Math.Truncate(diff.TotalDays),
                        "hour" => (long)Math.Truncate(diff.TotalHours),
                        "minute" => (long)Math.Truncate(diff.TotalMinutes),
                        "second" => (long)Math.Truncate(diff.TotalSeconds),
                        "millisecond" => (long)Math.Truncate(diff.TotalMilliseconds),
                        _ => null
                    };

                case "SUBSTR": if (args.Count != 3 || args[0] is not string sourceStr || !IsNumeric(args[1]) || !IsNumeric(args[2])) return null; var startIndex = Convert.ToInt32(args[1]) - 1; var length = Convert.ToInt32(args[2]); if (length < 0 || startIndex < 0 || startIndex >= sourceStr.Length) return string.Empty; if (startIndex + length > sourceStr.Length) length = sourceStr.Length - startIndex; return sourceStr.Substring(startIndex, length);
                case "STRINGTONUMBER": if (args.Count != 1 || args[0] == null) return null; if (IsNumeric(args[0])) return Convert.ToDecimal(args[0]); if (args[0] is string sNum && decimal.TryParse(sNum, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)) return num; return null;
                case "STRINGTOBOOL": if (args.Count != 1 || args[0] == null) return null; if (args[0] is bool bVal) return bVal; if (args[0] is string sBool && bool.TryParse(sBool, out var b)) return b; return null;
                case "STRINGTOOBJECT": return (args.Count == 1 && args[0] is string sObj) ? TryParseJson(sObj) : null;
                case "CONTAINS": return (object)(args.Count == 2 && args[0] is string sCont && args[1] is string substr && sCont.Contains(substr, StringComparison.OrdinalIgnoreCase));
                case "STARTSWITH": return (object)(args.Count == 2 && args[0] is string sStart && args[1] is string prefix && sStart.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                case "ENDSWITH": return (object)(args.Count == 2 && args[0] is string sEnd && args[1] is string suffix && sEnd.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                case "UPPER": return (args.Count == 1 && args[0] is string sUpper) ? sUpper.ToUpperInvariant() : null;
                case "LOWER": return (args.Count == 1 && args[0] is string sLower) ? sLower.ToLowerInvariant() : null;
                case "ARRAY_CONTAINS": if (args.Count != 2) return false; return (object)(args[0] switch { JArray arr => arr.Any(t => TypeSafeComparer.Equals((t as JValue)?.Value, args[1])), IEnumerable en => en.Cast<object?>().Any(o => TypeSafeComparer.Equals(o, args[1])), _ => false });
                case "ARRAY_LENGTH": if (args.Count != 1) return null; return (object?)(args[0] switch { JArray arr => arr.Count, ICollection col => col.Count, _ => (int?)null });
                case "ARRAY_TO_STRING": if (args.Count != 2) return null; return args[0] switch { JArray arr => string.Join(args[1]?.ToString() ?? "", arr.Select(t => (t as JValue)?.Value?.ToString() ?? t.ToString())), IEnumerable en => string.Join(args[1]?.ToString() ?? "", en.Cast<object?>().Select(o => o?.ToString())), _ => null };
                case "IS_DEFINED": return (object)(args.Count == 1 && args[0] != null);
                case "IS_NULL": return (object)(args.Count == 1 && (args[0] is null or JValue { Type: JTokenType.Null }));
                case "IS_STRING": return (object)(args.Count == 1 && (args[0] is string or JValue { Type: JTokenType.String }));
                case "IS_NUMBER": return (object)(args.Count == 1 && (IsNumeric(args[0]) || (args[0] is JValue jvNum && (jvNum.Type == JTokenType.Float || jvNum.Type == JTokenType.Integer))));
                case "IS_BOOL": return (object)(args.Count == 1 && (args[0] is bool or JValue { Type: JTokenType.Boolean }));
                case "IS_OBJECT": return (object)(args.Count == 1 && args[0] is JObject);
                case "IS_ARRAY": return (object)(args.Count == 1 && (args[0] is JArray or ICollection));
                case "IS_PRIMITIVE": return (object)(args.Count == 1 && (args[0] is not JObject and not JArray));
                default: throw new QueryEngineException($"Scalar function '{func.FunctionName}' not implemented in evaluator.");
            }
        }
        private static bool IsNumeric(object? value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;
        private static object? TryParseJson(string json) { if (string.IsNullOrWhiteSpace(json)) return null; try { var token = JToken.Parse(json); return (token as JValue)?.Value ?? token; } catch (JsonReaderException) { return null; } }
        private static bool TryParseDateTime(object? value, out DateTime result) { if (value is DateTime dt) { result = dt.ToUniversalTime(); return true; } if (value is string s) { return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out result); } result = default; return false; }
        private async Task<object?> EvaluateLikeExpressionAsync(BoundLikeExpression likeExpr) { var leftValue = await EvaluateAsync(likeExpr.Left); var patternValue = await EvaluateAsync(likeExpr.Pattern); if (leftValue is not string input || patternValue is not string pattern) { return false; } var regexPattern = "^" + Regex.Escape(pattern).Replace("%", ".*").Replace("_", ".") + "$"; return Regex.IsMatch(input, regexPattern, RegexOptions.IgnoreCase); }
        private async Task<object> EvaluateInExpressionAsync(BoundInExpression inExpr) { var leftValue = await EvaluateAsync(inExpr.TestExpression); if (inExpr.Subquery != null) { var injector = new CorrelatedValueInjector(_row, _context); var parameterizedSubquery = (BoundQuery)await injector.VisitAsync(inExpr.Subquery); var results = await _context.CachingSubqueryExecutor.ExecuteAsync(parameterizedSubquery); var values = results.Select(r => r.Values.ContainsKey("VALUE") ? r.Values["VALUE"] : r.ToJToken()); bool found = values.Any(v => TypeSafeComparer.Equals(leftValue, v)); return inExpr.IsNotIn ? !found : found; } if (inExpr.Values != null && inExpr.Values.Any()) { bool found = false; foreach (var valExpr in inExpr.Values) { if (TypeSafeComparer.Equals(leftValue, await EvaluateAsync(valExpr))) { found = true; break; } } return inExpr.IsNotIn ? !found : found; } throw new QueryEngineException("Invalid IN expression."); }
        private async Task<object> EvaluateExistsExpressionAsync(BoundExistsExpression e) { var injector = new CorrelatedValueInjector(_row, _context); var parameterizedSubquery = (BoundQuery)await injector.VisitAsync(e.Subquery); var results = await _context.CachingSubqueryExecutor.ExecuteAsync(parameterizedSubquery); return results.Any(); }
        private async Task<object> EvaluateIsNullExpressionAsync(BoundIsNullExpression i) { var value = await EvaluateAsync(i.Expression); bool isNull = value is null || (value is JValue jv && jv.Type == JTokenType.Null); return i.IsNot ? !isNull : isNull; }
        private async Task<object> EvaluateBetweenExpressionAsync(BoundBetweenExpression b) { var testValue = await EvaluateAsync(b.TestExpression); var lowerValue = await EvaluateAsync(b.LowerBound); var upperValue = await EvaluateAsync(b.UpperBound); return TypeSafeComparer.Compare(testValue, lowerValue) >= 0 && TypeSafeComparer.Compare(testValue, upperValue) <= 0; }
        private async Task<object?> EvaluateTernaryExpressionAsync(BoundTernaryExpression t) { var conditionResult = await EvaluateAsync(t.Condition); return conditionResult is true ? await EvaluateAsync(t.ThenExpression) : await EvaluateAsync(t.ElseExpression); }
        private async Task<JObject> EvaluateJsonObjectAsync(BoundJsonObjectExpression jsonObj) { var resultObject = new JObject(); foreach (var prop in jsonObj.Properties) { resultObject[prop.Key] = JToken.FromObject(await EvaluateAsync(prop.Value)); } return resultObject; }
        private async Task<object> EvaluateBinaryExpressionAsync(BoundBinaryExpression b) { var left = await EvaluateAsync(b.Left); var right = await EvaluateAsync(b.Right); return b.Operator switch { TokenType.Equals => TypeSafeComparer.Equals(left, right), TokenType.NotEquals => !TypeSafeComparer.Equals(left, right), TokenType.GreaterThan => TypeSafeComparer.Compare(left, right) > 0, TokenType.GreaterThanOrEquals => TypeSafeComparer.Compare(left, right) >= 0, TokenType.LessThan => TypeSafeComparer.Compare(left, right) < 0, TokenType.LessThanOrEquals => TypeSafeComparer.Compare(left, right) <= 0, TokenType.KeywordAnd => (left is true) && (right is true), TokenType.KeywordOr => (left is true) || (right is true), _ => throw new QueryEngineException($"Binary operator '{b.Operator}' not implemented.") }; }
        private async Task<object> EvaluateUnaryExpressionAsync(BoundUnaryExpression u) { var operand = await EvaluateAsync(u.Operand); return u.Operator switch { TokenType.KeywordNot => operand is not true, _ => throw new QueryEngineException($"Unary operator '{u.Operator}' not implemented.") }; }
        private async Task<object?> EvaluateIndexExpressionAsync(BoundIndexExpression i) { var source = await EvaluateAsync(i.Source); var indexObj = await EvaluateAsync(i.Index); if (source == null || indexObj == null) return null; if (!long.TryParse(indexObj.ToString(), out var index)) return null; var intIndex = (int)index; if (source is JArray array && intIndex >= 0 && intIndex < array.Count) return (array[intIndex] as JValue)?.Value ?? array[intIndex]; if (source is IList list && intIndex >= 0 && intIndex < list.Count) return list[intIndex]; return null; }
        private async Task<object?> EvaluateCaseExpressionAsync(BoundCaseExpression c) { foreach (var whenThen in c.WhenThenClauses) { if (await EvaluateAsync(whenThen.When) is true) return await EvaluateAsync(whenThen.Then); } return c.ElseExpression != null ? await EvaluateAsync(c.ElseExpression) : null; }

        private async Task<object?> EvaluateSubqueryAsync(BoundSubqueryExpression subqueryExpr)
        {
            var injector = new CorrelatedValueInjector(_row, _context);
            var parameterizedSubquery = (BoundQuery)await injector.VisitAsync(subqueryExpr.Subquery);
            var results = await _context.CachingSubqueryExecutor.ExecuteAsync(parameterizedSubquery);

            if (results.Any() && results[0].Values.Count > 1)
            {
                return results.Select(r => r.ToJToken()).ToList();
            }

            var values = results
                .Select(r => r.Values.ContainsKey("VALUE") ? r.Values["VALUE"] : r.Values.Values.FirstOrDefault())
                .ToList<object?>();

            if (values.Count > 1)
            {
                return values;
            }

            if (values.Count == 1)
            {
                return values[0];
            }

            return null;
        }

        private async Task<object> EvaluateQuantifiedExpressionAsync(BoundQuantifiedExpression q)
        {
            var leftValue = await EvaluateAsync(q.Left);
            if (leftValue == null)
            {
                return false;
            }

            var subqueryResults = await EvaluateAsync(new BoundSubqueryExpression(q.Subquery));
            if (subqueryResults is not List<object> rightValues || !rightValues.Any())
            {
                return q.Quantifier == TokenType.KeywordAll;
            }

            if (q.Quantifier is TokenType.KeywordAny or TokenType.KeywordSome)
            {
                foreach (var rightValue in rightValues)
                {
                    if (await EvaluateBinaryComparison(leftValue, q.Operator, rightValue) is true)
                    {
                        return true;
                    }
                }
                return false;
            }
            else // Quantifier is ALL
            {
                foreach (var rightValue in rightValues)
                {
                    if (await EvaluateBinaryComparison(leftValue, q.Operator, rightValue) is not true)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        private async Task<object> EvaluateBinaryComparison(object left, TokenType op, object right)
        {
            return op switch
            {
                TokenType.Equals => TypeSafeComparer.Equals(left, right),
                TokenType.NotEquals => !TypeSafeComparer.Equals(left, right),
                TokenType.GreaterThan => TypeSafeComparer.Compare(left, right) > 0,
                TokenType.GreaterThanOrEquals => TypeSafeComparer.Compare(left, right) >= 0,
                TokenType.LessThan => TypeSafeComparer.Compare(left, right) < 0,
                TokenType.LessThanOrEquals => TypeSafeComparer.Compare(left, right) <= 0,
                _ => throw new QueryEngineException($"Unsupported operator '{op}' for quantified predicate.")
            };
        }
    }
}