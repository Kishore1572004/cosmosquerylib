namespace CosmosDb.Query.Engine.Executor;

public static class InMemoryFunctions
{
    private static readonly HashSet<string> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Our custom ST_DISTANCE must be evaluated in memory because it works
        // on a non-GeoJSON data format that the native function doesn't support.
        "ST_DISTANCE"
    };

    public static bool IsInMemoryOnly(string functionName)
    {
        return Functions.Contains(functionName);
    }
}