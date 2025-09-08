using CosmosDb.Query.Engine.Binder;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;

namespace CosmosDb.Query.Engine.Executor.Operators;

public sealed class CosmosScanOperator : IPhysicalOperator
{
    public BoundTableSource DataSource { get; }
    private readonly BoundExpression _filter;

    public CosmosScanOperator(BoundTableSource dataSource, BoundExpression filter)
    {
        this.DataSource = dataSource;
        _filter = filter;
    }

    public async IAsyncEnumerable<Row> ExecuteAsync(ExecutionContext context)
    {
        // This part is correct. It gets the container using the full name, e.g., "maarc.events".
        var container = await context.GetContainerAsync(this.DataSource.TableName);

        var sqlVisitor = new SqlWhereVisitor();

        // MODIFIED: We now tell the visitor to generate the WHERE clause using the standard 'c' alias.
        // The BoundExpression tree itself still logically refers to the user's alias ("events"),
        // but the visitor will physically render the string as "c.eventName", "c.eventStatus", etc.
        var whereClause = sqlVisitor.Translate(_filter, "c");

        // MODIFIED: The FROM clause also uses the standard alias 'c'.
        // This creates the most reliable and compatible query string to send to the SDK.
        var sql = $"SELECT * FROM c WHERE {whereClause}";

        Console.WriteLine($"[Executor] Optimised query on '{this.DataSource.TableName}': {sql}");

        var queryDefinition = new QueryDefinition(sql);
        using var iterator = container.GetItemQueryIterator<JObject>(queryDefinition);

        while (iterator.HasMoreResults)
        {
            var response = await iterator.ReadNextAsync();
            foreach (var doc in response)
            {
                // CRITICAL: When creating the Row object for the rest of the engine,
                // we MUST use the engine's internal, logical alias (this.DataSource.Alias, e.g., "events").
                // This ensures subsequent operators can find the data correctly.
                var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    { $"{this.DataSource.Alias}.Document", doc }
                };
                yield return new Row(values);
            }
        }
    }
}