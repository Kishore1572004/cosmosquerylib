using CosmosDb.Query.Engine.Binder;

namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class ApplyOperator : IPhysicalOperator
{
    private readonly IPhysicalOperator _input;
    private readonly BoundApplyNode _apply;

    public ApplyOperator(IPhysicalOperator input, BoundApplyNode apply)
    {
        _input = input;
        _apply = apply;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        var subqueryBuilder = new PhysicalPlanBuilder();

        await foreach (var outerRow in _input.ExecuteAsync(context))
        {
            // MODIFIED: Pass the context to the injector and await the async VisitAsync method.
            var injector = new CorrelatedValueInjector(outerRow, context);
            var parameterizedSubquery = (BoundQuery)await injector.VisitAsync(_apply.SubquerySource.Subquery);
            var subqueryPlan = subqueryBuilder.Build(parameterizedSubquery);

            bool wasMatched = false;
            await foreach (var innerRow in subqueryPlan.ExecuteAsync(context))
            {
                wasMatched = true;
                yield return outerRow.MergeWith(innerRow);
            }

            if (!wasMatched && _apply.JoinType.Equals("OUTER", StringComparison.OrdinalIgnoreCase))
            {
                var emptyInnerRow = new Row();
                yield return outerRow.MergeWith(emptyInnerRow);
            }
        }
    }
}