using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using System.Linq.Dynamic.Core;
using Newtonsoft.Json.Linq;
using System.Text;

namespace CosmosDb.Query.Engine.Executor;

public sealed class LinqQueryExecutor
{
    private readonly ExecutionContext _context;
    public LinqQueryExecutor(ExecutionContext context) => _context = context;

    public async Task<List<Row>> ExecuteAsync(BoundQuery plan)
    {
        var dataSourceProvider = new DataSourceProvider(_context);

        var fromData = await dataSourceProvider.GetDocumentsAsync((BoundTableSource)plan.From, plan.Where);
        var queryableData = fromData.Select(d => new Row(new Dictionary<string, object> { { $"{plan.From.Alias}.Document", d } })).AsQueryable();

        foreach (var join in plan.Joins.OfType<BoundStandardJoin>())
        {
            var rightData = await dataSourceProvider.GetDocumentsAsync((BoundTableSource)join.DataSource, null);
            var rightQueryable = rightData.Select(d => new Row(new Dictionary<string, object> { { $"{join.DataSource.Alias}.Document", d } })).AsQueryable();
            var onClause = (BoundBinaryExpression)join.OnExpression;
            var leftKey = new ExpressionToDynamicLinqVisitor().Visit(onClause.Left);
            var rightKey = new ExpressionToDynamicLinqVisitor().Visit(onClause.Right);
            queryableData = queryableData.Join(rightQueryable, leftKey, rightKey, "it.left.MergeWith(it.right)");
        }

        IQueryable dynamicQuery = queryableData.Select(r => r.ToExpandoObject());

        var whereTranslator = new ExpressionToDynamicLinqVisitor();
        if (plan.Where != null) { dynamicQuery = dynamicQuery.Where(whereTranslator.Visit(plan.Where)); }
        if (plan.GroupBy != null)
        {
            var keySelector = string.Join(", ", plan.GroupBy.Columns.Select(c => $"{whereTranslator.Visit(c)} as {((BoundColumnExpression)c).Path.Replace('.', '_')}"));
            dynamicQuery = dynamicQuery.GroupBy($"new({keySelector})", "it");
            if (plan.Having != null) { var havingTranslator = new ExpressionToDynamicLinqVisitor(inGroupingContext: true); dynamicQuery = dynamicQuery.Where(havingTranslator.Visit(plan.Having)); }
        }
        if (plan.OrderBy != null)
        {
            var orderTranslator = new ExpressionToDynamicLinqVisitor(inGroupingContext: plan.GroupBy != null);
            var ordering = string.Join(", ", plan.OrderBy.Columns.Select(c => $"{orderTranslator.Visit(c.Expression)} {(c.IsDescending ? "desc" : "asc")}"));
            dynamicQuery = dynamicQuery.OrderBy(ordering);
        }

        var selectTranslator = new ExpressionToDynamicLinqVisitor(inGroupingContext: plan.GroupBy != null);
        var selects = string.Join(", ", plan.SelectList.Select(s => {
            if (s.Expression is BoundSubqueryExpression or BoundFunctionCallExpression { FunctionName: "JSON_QUERY" }) { return $"null as {s.Alias.Replace('.', '_')}"; }
            return $"{selectTranslator.Visit(s.Expression)} as {s.Alias.Replace('.', '_')}";
        }));

        var finalResult = dynamicQuery.Select($"new({selects})").ToDynamicList();

        var outputRows = new List<Row>();
        foreach (var item in finalResult)
        {
            var row = new Row(item);
            var newValues = new Dictionary<string, object>(row.Values, StringComparer.OrdinalIgnoreCase);
            var evaluator = new ExpressionEvaluator(row, _context);
            foreach (var selectItem in plan.SelectList)
            {
                if (selectItem.Expression is BoundSubqueryExpression or BoundFunctionCallExpression { FunctionName: "JSON_QUERY" })
                { newValues[selectItem.Alias.Replace('.', '_')] = await evaluator.EvaluateAsync(selectItem.Expression); }
            }
            var finalValues = newValues.ToDictionary(kvp => kvp.Key.Replace('_', '.'), kvp => kvp.Value);
            outputRows.Add(new Row(finalValues));
        }
        return outputRows;
    }
}