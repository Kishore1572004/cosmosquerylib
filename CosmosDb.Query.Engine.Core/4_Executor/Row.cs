using Newtonsoft.Json.Linq;
using System.Dynamic;
using System.Reflection;

namespace CosmosDb.Query.Engine.Executor;

public sealed class Row
{
    public IReadOnlyDictionary<string, object> Values { get; }

    public Row(IReadOnlyDictionary<string, object> v = null) => Values = v ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

    public Row(object dynamicLinqObject)
    {
        var dictionary = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (dynamicLinqObject != null)
        {
            foreach (PropertyInfo prop in dynamicLinqObject.GetType().GetProperties())
            {
                // MODIFICATION START: Skip indexer properties to prevent TargetParameterCountException
                if (prop.GetIndexParameters().Length == 0)
                {
                    dictionary[prop.Name] = prop.GetValue(dynamicLinqObject, null);
                }
                // MODIFICATION END
            }
        }
        Values = dictionary;
    }

    public object this[string key] => Values.GetValueOrDefault(key);

    public JToken ToJToken()
    {
        if (Values.Count == 1 && Values.ContainsKey("VALUE")) { return Values["VALUE"] != null ? JToken.FromObject(Values["VALUE"]) : JValue.CreateNull(); }
        var j = new JObject();
        foreach (var kvp in Values) { j[kvp.Key] = JToken.FromObject(kvp.Value ?? JValue.CreateNull()); }
        return j;
    }

    public Row MergeWith(Row other)
    {
        var newV = new Dictionary<string, object>(Values, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in other.Values) { newV[kvp.Key] = kvp.Value; }
        return new Row(newV);
    }

    public dynamic ToExpandoObject()
    {
        var expando = new ExpandoObject() as IDictionary<string, object>;
        foreach (var kvp in Values)
        {
            if (kvp.Value is JObject doc && kvp.Key.Contains(".Document"))
            {
                // This is a document from a data source. Flatten its properties.
                var alias = kvp.Key.Split('.').First(); // Get "d" from "d.Document"
                foreach (var prop in doc.Properties())
                {
                    // Create a flattened property like "d_Age", "d_PatientID", etc.
                    var dynamicPropertyName = $"{alias}_{prop.Name.Replace('.', '_')}";
                    // Extract the primitive value from the JToken
                    var value = (prop.Value as JValue)?.Value ?? prop.Value;
                    expando[dynamicPropertyName] = value;
                }
            }
            else
            {
                // This handles pre-computed values (e.g., from aggregates or subqueries)
                var dynamicPropertyName = kvp.Key.Replace('.', '_');
                expando[dynamicPropertyName] = kvp.Value;
            }
        }
        return expando;
    }
}