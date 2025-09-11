using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using CosmosDb.Query.Engine;
using CosmosDb.Query.Engine.Common;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq; // Added for JToken

var config = new ConfigurationBuilder().AddJsonFile("appsettings.json").Build();
var endpoint = config["CosmosDb:EndpointUri"];
var key = config["CosmosDb:PrimaryKey"];
var dbId = config["CosmosDb:DatabaseId"];
if (string.IsNullOrEmpty(endpoint) || endpoint.Contains("YOUR_"))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("FATAL ERROR: Please configure your Cosmos DB connection in appsettings.json");
    Console.ResetColor();
    return;
}

Console.WriteLine("Cosmos DB SQL Query Engine - Dynamic Test Runner");
Console.WriteLine($"Connecting to Database: '{dbId}'");

string sql;
try
{
    sql = await File.ReadAllTextAsync("query.txt");
    Console.WriteLine("\nExecuting Query from query.txt:\n" + sql.Trim());
}
catch (FileNotFoundException)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("FATAL ERROR: query.txt not found.");
    Console.ResetColor();
    return;
}

Console.WriteLine("\n----------------------------------");

using var client = new CosmosQueryClient(endpoint, key, dbId);
var stopwatch = new Stopwatch();

try
{
    stopwatch.Start();

    // MODIFIED: Removed .ToListAsync(). We now await the Task<JToken> directly.
    var results = await client.ExecuteQueryAsync(sql);
       
    stopwatch.Stop();

    Console.WriteLine("Result:");
    // MODIFIED: Updated the check for empty results to work with JToken.
    if (results is not JArray { HasValues: true })
    {
        Console.WriteLine("(No results returned)");
    }
    else
    {
        string jsonResult = JsonConvert.SerializeObject(results, Formatting.Indented);
        Console.WriteLine(jsonResult);
        await File.WriteAllTextAsync("output.json", jsonResult);
        Console.WriteLine($"\n--> Full result also saved to output.json");
    }
    Console.WriteLine("----------------------------------");
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"Query executed successfully in {stopwatch.ElapsedMilliseconds} ms.");
    Console.ResetColor();
}
catch (QueryEngineException ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"An error occurred in the query engine:");
    Console.WriteLine(ex.Message);
    Console.ResetColor();
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"An unexpected error occurred:");
    Console.WriteLine(ex.ToString());
    Console.ResetColor();
}