// 3_Optimizer/Optimizer.cs
using CosmosDb.Query.Engine.Binder;

namespace CosmosDb.Query.Engine.Optimizer
{
    public sealed class Optimizer
    {
        public BoundQuery Optimize(BoundQuery logicalPlan)
        {
            // The old, flawed PredicatePushdownRule has been deleted.
            //
            // The physical optimization of predicate pushdown is now correctly and
            // intelligently handled by the PhysicalPlanBuilder, which runs at a later,
            // more appropriate stage in the pipeline.
            //
            // This class is the correct place for future LOGICAL optimizations
            // (e.g., join reordering, constant folding), but for now, it is a
            // simple pass-through.
            return logicalPlan;
        }
    }
}