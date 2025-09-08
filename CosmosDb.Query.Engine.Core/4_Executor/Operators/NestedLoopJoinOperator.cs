using System.Linq;

namespace CosmosDb.Query.Engine.Executor.Operators;

/// <summary>
/// A physical operator that performs a nested loop join (Cartesian product).
/// It's used for CROSS JOINs or when a more efficient Hash Join is not possible.
/// </summary>
public sealed class NestedLoopJoinOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _left;
    private readonly IPhysicalOperator _right;

    public NestedLoopJoinOperator(IPhysicalOperator left, IPhysicalOperator right)
    {
        _left = left;
        _right = right;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        // Materialize the entire right-hand side input first.
        // This is crucial for performance to avoid re-executing the right-side plan for every left row.
        var rightRows = await _right.ExecuteAsync(context).ToListAsync();

        // If the right side is empty, the result of the join is empty.
        if (!rightRows.Any())
        {
            yield break;
        }

        // Now, for each row from the left side, iterate through all the materialized right-side rows.
        await foreach (var leftRow in _left.ExecuteAsync(context))
        {
            foreach (var rightRow in rightRows)
            {
                // Combine the rows and yield the result.
                yield return leftRow.MergeWith(rightRow);
            }
        }
    }
}