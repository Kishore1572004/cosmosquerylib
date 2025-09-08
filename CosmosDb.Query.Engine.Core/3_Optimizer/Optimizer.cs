using CosmosDb.Query.Engine.Binder;

namespace CosmosDb.Query.Engine.Optimizer;
public sealed class Optimizer
{
    public BoundQuery Optimize(BoundQuery logicalPlan)
    {
        var plan = new PredicatePushdownRule().Apply(logicalPlan);
        return plan;
    }
}