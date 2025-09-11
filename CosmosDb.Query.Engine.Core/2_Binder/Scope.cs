//using CosmosDb.Query.Engine.Common;

//public sealed class Scope
//{
//    private readonly Scope _parent;
//    private readonly Dictionary<string, BoundDataSource> _sources = new(StringComparer.OrdinalIgnoreCase);
//    public int DataSourceCount => _sources.Count;
//    public Scope(Scope p = null) => _parent = p;
//    public IEnumerable<string> GetAllAliases() => _sources.Keys;
//    public void AddOrReplaceDataSource(BoundDataSource s) { if (_sources.ContainsKey(s.Alias) && _sources[s.Alias].GetType() != typeof(BoundTableSource)) { if (!(_sources[s.Alias] is BoundTableSource preRegistered && preRegistered.TableName == s.Alias)) { throw new QueryEngineException($"The table alias '{s.Alias}' was specified more than once."); } } _sources[s.Alias] = s; }
//    public BoundDataSource ResolveDataSource(string alias) { if (alias == null) { if (_sources.Count == 1) { return _sources.Values.First(); } throw new QueryEngineException("Cannot resolve data source for an unqualified column because the scope does not contain exactly one source."); } if (_sources.TryGetValue(alias, out var s)) { return s; } if (_parent != null) { return _parent.ResolveDataSource(alias); } throw new QueryEngineException($"The table alias '{alias}' is not defined in the FROM clause or is out of scope."); }
//}