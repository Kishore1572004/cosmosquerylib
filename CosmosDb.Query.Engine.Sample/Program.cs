// Program.cs
using Microsoft.Extensions.Configuration;
using System.Diagnostics;
using System;
using System.IO;
using System.Threading.Tasks;
using CosmosDb.Query.Engine;
using CosmosDb.Query.Engine.Common;

// 1. Set up configuration to read from appsettings.json
var config = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .Build();

// 2. Read the connection details
var endpoint = config["CosmosDb:EndpointUri"];
var key = config["CosmosDb:PrimaryKey"];
var dbId = config["CosmosDb:DatabaseId"];

// 3. Validate the configuration
if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(key) || endpoint.Contains("YOUR_ENDPOINT"))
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
    Console.WriteLine("\nFATAL ERROR: query.txt not found in the execution directory.");
    Console.ResetColor();
    return;
}

Console.WriteLine("\n----------------------------------");

var stopwatch = new Stopwatch();

try
{
    // 4. THE FIX: Instantiate the client by passing the separate endpoint and key.
    using var client = new CosmosQueryClient(endpoint, key, dbId);

    stopwatch.Start();
    string formattedResults = await client.ExecuteQueryAsync(sql);
    stopwatch.Stop();

    Console.WriteLine("Result:");
    Console.WriteLine(formattedResults); // The result is already a formatted string

    // Optionally, save the output to a file
    await File.WriteAllTextAsync("output.txt", formattedResults);
    Console.WriteLine($"\n--> Full result also saved to output.txt");

    Console.WriteLine("----------------------------------");
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"Query batch executed successfully in {stopwatch.ElapsedMilliseconds} ms.");
    Console.ResetColor();
}
catch (QueryEngineException ex)
{
    stopwatch.Stop();
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"\nAn error occurred in the query engine:");
    Console.WriteLine(ex.Message);
    Console.ResetColor();
}
catch (Exception ex)
{
    stopwatch.Stop();
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"\nAn unexpected application error occurred:");
    Console.WriteLine(ex.ToString()); // Use ToString() for full details on unexpected errors
    Console.ResetColor();
}