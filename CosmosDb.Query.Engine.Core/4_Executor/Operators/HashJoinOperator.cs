using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using CosmosDb.Query.Engine.Parser;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace CosmosDb.Query.Engine.Executor.Operators
{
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

        // A robust key comparer that uses the central TypeSafeComparer for equality.
        private class RobustKeyComparer : IEqualityComparer<object>
        {
            public new bool Equals(object? x, object? y)
            {
                return TypeSafeComparer.Equals(x, y);
            }

            public int GetHashCode([DisallowNull] object obj)
            {
                // Normalize numbers to their decimal representation for a consistent hash code.
                if (decimal.TryParse(obj.ToString(), out var dec))
                {
                    return dec.GetHashCode();
                }
                // Fallback for non-numeric types (e.g., strings).
                return obj.ToString()?.GetHashCode() ?? 0;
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
            var hashTable = new Dictionary<object, List<Row>>(new RobustKeyComparer());

            // BUILD PHASE: Create a hash table from the right-hand side of the join.
            await foreach (var buildRow in buildInput.ExecuteAsync(context))
            {
                var evaluator = new ExpressionEvaluator(buildRow, context);
                var key = await evaluator.EvaluateAsync(buildKeySelector);

                if (key != null)
                {
                    if (!hashTable.TryGetValue(key, out var list))
                    {
                        list = new List<Row>();
                        hashTable[key] = list;
                    }
                    list.Add(buildRow);
                }
            }

            if (!hashTable.Any() && joinType.Equals("INNER", StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            // PROBE PHASE: Iterate through the left-hand side and find matches in the hash table.
            await foreach (var probeRow in probeInput.ExecuteAsync(context))
            {
                var probeEvaluator = new ExpressionEvaluator(probeRow, context);
                var key = await probeEvaluator.EvaluateAsync(probeKeySelector);
                bool wasMatched = false;

                if (key != null && hashTable.TryGetValue(key, out var matchedRows))
                {
                    foreach (var buildRow in matchedRows)
                    {
                        var mergedRow = joinType.Equals("RIGHT", StringComparison.OrdinalIgnoreCase)
                            ? buildRow.MergeWith(probeRow)
                            : probeRow.MergeWith(buildRow);

                        var onClauseEvaluator = new ExpressionEvaluator(mergedRow, context);
                        if (_join.OnExpression == null || await onClauseEvaluator.EvaluateAsync(_join.OnExpression) is true)
                        {
                            wasMatched = true;
                            yield return mergedRow;
                        }
                    }
                }

                if (!wasMatched && joinType.Equals("LEFT", StringComparison.OrdinalIgnoreCase))
                {
                    yield return probeRow.MergeWith(new Row());
                }
            }
        }

        // Helper to find the base data source of a (potentially nested) expression.
        private BoundDataSource? GetDataSource(BoundExpression? expression)
        {
            BoundExpression? current = expression;
            while (current is BoundMemberAccessExpression memberAccess)
            {
                current = memberAccess.Source;
            }
            return (current as BoundColumnExpression)?.DataSource;
        }

        // Re-engineered method to correctly find join keys in complex expressions.
        private (BoundExpression ProbeKey, BoundExpression BuildKey) FindPrimaryJoinKeys(BoundExpression? expression, string buildAlias)
        {
            if (expression is BoundBinaryExpression binaryExpr)
            {
                // Check for a simple equality condition.
                if (binaryExpr.Operator == TokenType.Equals)
                {
                    var leftDataSource = GetDataSource(binaryExpr.Left);
                    var rightDataSource = GetDataSource(binaryExpr.Right);

                    if (leftDataSource != null && rightDataSource != null)
                    {
                        if (leftDataSource.Alias.Equals(buildAlias, StringComparison.OrdinalIgnoreCase))
                        {
                            return (binaryExpr.Right, binaryExpr.Left); // Left is build side, Right is probe side
                        }
                        if (rightDataSource.Alias.Equals(buildAlias, StringComparison.OrdinalIgnoreCase))
                        {
                            return (binaryExpr.Left, binaryExpr.Right); // Right is build side, Left is probe side
                        }
                    }
                }

                // If the ON clause has ANDs, recurse to find the first usable equality.
                if (binaryExpr.Operator == TokenType.KeywordAnd)
                {
                    try { return FindPrimaryJoinKeys(binaryExpr.Left, buildAlias); }
                    catch (QueryEngineException) { return FindPrimaryJoinKeys(binaryExpr.Right, buildAlias); }
                }
            }

            throw new QueryEngineException("The JOIN ON clause must contain at least one simple equality comparison (e.g., tableA.id = tableB.id) that can be used for a hash join.");
        }
    }
}