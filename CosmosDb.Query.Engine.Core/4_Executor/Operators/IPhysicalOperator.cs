using System.Collections.Generic;

namespace CosmosDb.Query.Engine.Executor.Operators;

public interface IPhysicalOperator
{
    IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context);
}