using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser;
using System.Diagnostics.CodeAnalysis;

namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class HashJoinOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _left;
    private readonly IPhysicalOperator _right;
    private readonly BoundStandardJoin _join;

    public HashJoinOperator(IPhysicalOperator left, IPhysicalOperator right, BoundStandardJoin join)
    {
        _left = left;
        _right = right;
        _join = join;
    }

    private class CaseInsensitiveObjectComparer : IEqualityComparer<object>
    {
        public new bool Equals(object x, object y)
        {
            if (x is string s1 && y is string s2)
            {
                return StringComparer.OrdinalIgnoreCase.Equals(s1, s2);
            }
            return EqualityComparer<object>.Default.Equals(x, y);
        }

        public int GetHashCode([DisallowNull] object obj)
        {
            if (obj is string s)
            {
                return StringComparer.OrdinalIgnoreCase.GetHashCode(s);
            }
            return EqualityComparer<object>.Default.GetHashCode(obj);
        }
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        var probeInput = _left;
        var buildInput = _right;
        var joinType = _join.JoinType;

        if (joinType.Equals("RIGHT", StringComparison.OrdinalIgnoreCase))
        {
            probeInput = _right;
            buildInput = _left;
            joinType = "LEFT";
        }

        var (probeKeySelector, buildKeySelector) = FindPrimaryJoinKeys(_join.OnExpression, _join.DataSource.Alias);

        // The comparer handles case-insensitivity for string keys
        var hashTable = new Dictionary<object, List<Row>>(new CaseInsensitiveObjectComparer());

        // BUILD PHASE
        await foreach (var buildRow in buildInput.ExecuteAsync(context))
        {
            var evaluator = new ExpressionEvaluator(buildRow, context);
            var rawKey = await evaluator.EvaluateAsync(buildKeySelector);

            if (rawKey != null)
            {
                // MODIFIED: Normalize the key to a string to handle type mismatches (e.g., long vs. string).
                var key = rawKey.ToString();
                if (!hashTable.TryGetValue(key, out var list))
                {
                    hashTable[key] = list = new List<Row>();
                }
                list.Add(buildRow);
            }
        }

        if (!hashTable.Any() && joinType.Equals("INNER", StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        // PROBE PHASE
        await foreach (var probeRow in probeInput.ExecuteAsync(context))
        {
            var probeEvaluator = new ExpressionEvaluator(probeRow, context);
            var rawKey = await probeEvaluator.EvaluateAsync(probeKeySelector);
            bool wasMatched = false;

            if (rawKey != null)
            {
                // MODIFIED: Also normalize the probe key to ensure it matches the normalized build keys.
                var key = rawKey.ToString();
                if (hashTable.TryGetValue(key, out var matchedRows))
                {
                    foreach (var buildRow in matchedRows)
                    {
                        var mergedRow = joinType.Equals("RIGHT", StringComparison.OrdinalIgnoreCase)
                            ? buildRow.MergeWith(probeRow)
                            : probeRow.MergeWith(buildRow);

                        var onClauseEvaluator = new ExpressionEvaluator(mergedRow, context);
                        if (await onClauseEvaluator.EvaluateAsync(_join.OnExpression) is true)
                        {
                            wasMatched = true;
                            yield return mergedRow;
                        }
                    }
                }
            }

            if (!wasMatched && joinType.Equals("LEFT", StringComparison.OrdinalIgnoreCase))
            {
                yield return probeRow.MergeWith(new Row());
            }
        }
    }

    private (BoundColumnExpression ProbeKey, BoundColumnExpression BuildKey) FindPrimaryJoinKeys(BoundExpression expression, string buildAlias)
    {
        if (expression is BoundBinaryExpression binaryExpr)
        {
            if (binaryExpr.Operator == TokenType.Equals &&
                binaryExpr.Left is BoundColumnExpression col1 &&
                binaryExpr.Right is BoundColumnExpression col2)
            {
                if (col1.DataSource.Alias.Equals(buildAlias, StringComparison.OrdinalIgnoreCase)) { return (col2, col1); }
                if (col2.DataSource.Alias.Equals(buildAlias, StringComparison.OrdinalIgnoreCase)) { return (col1, col2); }
            }

            if (binaryExpr.Operator == TokenType.KeywordAnd)
            {
                try { return FindPrimaryJoinKeys(binaryExpr.Left, buildAlias); }
                catch (QueryEngineException) { return FindPrimaryJoinKeys(binaryExpr.Right, buildAlias); }
            }
        }

        throw new QueryEngineException("The JOIN ON clause must contain at least one simple equality comparison (e.g., tableA.id = tableB.id) that can be used for a hash join.");
    }
}