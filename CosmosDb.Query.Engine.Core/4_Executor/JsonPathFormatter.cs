using Newtonsoft.Json.Linq;

namespace CosmosDb.Query.Engine.Executor;

public record JsonQueryResult(string Json);

public static class JsonPathFormatter
{
    public static JToken Format(List<Row> rows)
    {
        var rootArray = new JArray();
        if (!rows.Any()) { return rootArray; }
        foreach (var row in rows)
        {
            var rootObject = new JObject();
            foreach (var value in row.Values)
            {
                var token = value.Value is JsonQueryResult jqr ? JToken.Parse(jqr.Json) : JToken.FromObject(value.Value ?? JValue.CreateNull());
                SetValueByPath(rootObject, value.Key, token);
            }
            rootArray.Add(rootObject);
        }
        return rootArray;
    }

    private static void SetValueByPath(JObject root, string path, JToken value)
    {
        var segments = path.Split('.');
        JToken current = root;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            var segment = segments[i];
            if (current[segment] is not JObject)
            {
                var newObj = new JObject();
                ((JObject)current).Add(segment, newObj);
                current = newObj;
            }
            else { current = current[segment]; }
        }
        ((JObject)current)[segments.Last()] = value;
    }
}