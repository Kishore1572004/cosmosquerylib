// 4_Executor/LinqQueryExecutor.cs
using CosmosDb.Query.Engine.Binder;
using CosmosDb.Query.Engine.Common;
using System.Linq.Dynamic.Core;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace CosmosDb.Query.Engine.Executor
{
    public sealed class LinqQueryExecutor
    {
        private readonly ExecutionContext _context;
        public LinqQueryExecutor(ExecutionContext context) => _context = context;

        public async Task<List<Row>> ExecuteAsync(BoundQuery plan)
        {
            var dataSourceProvider = new DataSourceProvider(_context);

            var fromData = await dataSourceProvider.GetDocumentsAsync((BoundTableSource)plan.From, plan.Where);
            var queryableData = fromData.Select(d => new Row(new Dictionary<string, object> { { $"{plan.From.Alias}.Document", d } })).AsQueryable();

            IQueryable dynamicQuery = queryableData.Select(r => r.ToExpandoObject());

            var translator = new ExpressionToDynamicLinqVisitor();

            if (plan.GroupBy != null)
            {
                var keySelector = string.Join(", ", plan.GroupBy.Columns.Select(c =>
                {
                    var keyExpr = translator.Visit(c);
                    var keyAlias = (c is BoundColumnExpression bc) ? $"{bc.DataSource.Alias}_{bc.Path.Replace('.', '_')}" : $"key_{Guid.NewGuid():N}";
                    return $"{keyExpr} as {keyAlias}";
                }));

                dynamicQuery = dynamicQuery.GroupBy($"new({keySelector})", "it");

                if (plan.Having != null)
                {
                    var havingTranslator = new ExpressionToDynamicLinqVisitor(inGroupingContext: true);
                    dynamicQuery = dynamicQuery.Where(havingTranslator.Visit(plan.Having));
                }
            }

            var selectTranslator = new ExpressionToDynamicLinqVisitor(inGroupingContext: plan.GroupBy != null);
            var selects = string.Join(", ", plan.SelectList.Select(s =>
            {
                var alias = s.Alias.Replace('.', '_');
                return $"{selectTranslator.Visit(s.Expression)} as {alias}";
            }));

            var finalResult = dynamicQuery.Select($"new({selects})").ToDynamicList();

            var outputRows = new List<Row>();
            foreach (var item in finalResult)
            {
                var row = new Row(item);
                var finalValues = row.Values.ToDictionary(kvp => kvp.Key.Replace('_', '.'), kvp => kvp.Value);
                outputRows.Add(new Row(finalValues));
            }
            return outputRows;
        }
    }
}