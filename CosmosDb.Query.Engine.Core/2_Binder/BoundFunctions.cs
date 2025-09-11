//using System;
//using System.Collections.Generic;

//namespace CosmosDb.Query.Engine.Binder
//{
//    public record FunctionSignature(Type ReturnType, params Type[] ArgumentTypes);

//    public static class BoundScalarFunctions
//    {
//        private static readonly Dictionary<string, FunctionSignature> Functions = new(StringComparer.OrdinalIgnoreCase)
//        {
//            { "STRINGTONUMBER", new(typeof(double), typeof(string)) }, { "STRINGTOBOOL", new(typeof(bool), typeof(string)) }, { "STRINGTOOBJECT", new(typeof(object), typeof(string)) },
//            { "IS_DEFINED", new(typeof(bool), typeof(object)) }, { "IS_STRING", new(typeof(bool), typeof(object)) }, { "IS_NUMBER", new(typeof(bool), typeof(object)) },
//            { "IS_NULL", new(typeof(bool), typeof(object)) }, { "IS_OBJECT", new(typeof(bool), typeof(object)) }, { "IS_ARRAY", new(typeof(bool), typeof(object)) },
//            { "IS_BOOL", new(typeof(bool), typeof(object)) }, { "IS_PRIMITIVE", new(typeof(bool), typeof(object)) },
//            { "CONTAINS", new(typeof(bool), typeof(string), typeof(string)) }, { "STARTSWITH", new(typeof(bool), typeof(string), typeof(string)) },
//            { "ENDSWITH", new(typeof(bool), typeof(string), typeof(string)) }, { "LOWER", new(typeof(string), typeof(string)) }, { "UPPER", new(typeof(string), typeof(string)) },
//            { "ARRAY_CONTAINS", new(typeof(bool), typeof(object), typeof(object)) }, { "ARRAY_LENGTH", new(typeof(int), typeof(object)) }, { "ARRAY_TO_STRING", new(typeof(string), typeof(object), typeof(string)) },
//            { "ST_DISTANCE", new(typeof(double), typeof(object), typeof(object)) }, { "GETCURRENTDATETIME", new(typeof(string)) },
//            { "ISNULL", new(typeof(object), typeof(object), typeof(object)) }, { "JSON_QUERY", new(typeof(object), typeof(object)) }
//        };
//        public static bool TryGet(string name, out FunctionSignature sig) => Functions.TryGetValue(name, out sig);
//    }

//    public static class BoundAggregateFunctions
//    {
//        private static readonly Dictionary<string, FunctionSignature> Aggs = new(StringComparer.OrdinalIgnoreCase)
//        {
//            { "COUNT", new(typeof(int), typeof(object)) }, { "SUM", new(typeof(long), typeof(long)) }, { "MIN", new(typeof(object), typeof(object)) },
//            { "MAX", new(typeof(object), typeof(object)) }, { "AVG", new(typeof(double), typeof(double)) }, { "STRING_AGG", new(typeof(string), typeof(string), typeof(string)) }
//        };
//        public static bool TryGet(string name, out FunctionSignature sig) => Aggs.TryGetValue(name, out sig);
//    }
//}