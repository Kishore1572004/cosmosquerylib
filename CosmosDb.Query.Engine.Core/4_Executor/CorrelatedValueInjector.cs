using CosmosDb.Query.Engine.Binder;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CosmosDb.Query.Engine.Executor;

/// <summary>
/// A non-mutating visitor that creates a deep copy of a BoundQuery or BoundExpression tree,
/// injecting literal values for any columns that correlate to an outer query row.
/// </summary>
public sealed class CorrelatedValueInjector
{
    private readonly Row _outerRow;
    private readonly ExecutionContext _context;

    public CorrelatedValueInjector(Row outerRow, ExecutionContext context)
    {
        _outerRow = outerRow;
        _context = context;
    }

    public async Task<BoundNode> VisitAsync(BoundNode node)
    {
        return node switch
        {
            BoundQuery q => await VisitQueryAsync(q),
            BoundExpression e => await VisitExpressionAsync(e),
            _ => node
        };
    }

    // MODIFICATION: This method now creates a true, deep copy of the entire query tree, including LET clauses.
    private async Task<BoundQuery> VisitQueryAsync(BoundQuery query)
    {
        var newJoins = new List<BoundJoin>();
        foreach (var join in query.Joins)
        {
            if (join is BoundStandardJoin sj && sj.OnExpression != null)
            {
                newJoins.Add(new BoundStandardJoin(sj.JoinType, sj.DataSource, (BoundExpression)await VisitExpressionAsync(sj.OnExpression)));
            }
            else { newJoins.Add(join); }
        }

        var newSelectListTasks = query.SelectList.Select(async item => new BoundSelectItem((BoundExpression)await VisitExpressionAsync(item.Expression), item.Alias));
        var newOrderBy = query.OrderBy != null ? await VisitOrderByClauseAsync(query.OrderBy) : null;
        var newGroupBy = query.GroupBy != null ? new BoundGroupByClause((await Task.WhenAll(query.GroupBy.Columns.Select(c => VisitExpressionAsync(c)))).Select(e => (BoundExpression)e).ToList()) : null;
        var newLetClauses = query.LetClauses != null
            ? (await Task.WhenAll(query.LetClauses.Select(async l => new BoundLetClause(l.Alias, (BoundExpression)await VisitExpressionAsync(l.Expression)))))
            : null;

        return new BoundQuery
        {
            SelectList = (await Task.WhenAll(newSelectListTasks)).ToList(),
            From = query.From, // FROM source of subquery is not parameterized
            Joins = newJoins,
            LetClauses = newLetClauses?.ToList(),
            Where = query.Where != null ? (BoundExpression)await VisitExpressionAsync(query.Where) : null,
            Having = query.Having != null ? (BoundExpression)await VisitExpressionAsync(query.Having) : null,
            OrderBy = newOrderBy,
            GroupBy = newGroupBy,
            Top = query.Top,
            Limit = query.Limit,
            Offset = query.Offset,
            IsSelectValue = query.IsSelectValue,
            IsDistinct = query.IsDistinct,
            ForJson = query.ForJson,
            IsUnionAll = query.IsUnionAll,
            Union = query.Union, // Assumes UNION subquery doesn't need parameterization for now
        };
    }

    private async Task<BoundOrderByClause> VisitOrderByClauseAsync(BoundOrderByClause orderBy)
    {
        var newColumns = await Task.WhenAll(orderBy.Columns.Select(async col => new BoundOrderByExpression((BoundExpression)await VisitExpressionAsync(col.Expression), col.IsDescending)));
        return new BoundOrderByClause(newColumns.ToList());
    }

    private async Task<BoundNode> VisitExpressionAsync(BoundExpression expr)
    {
        if (expr == null) return null;

        return expr switch
        {
            BoundBinaryExpression b => new BoundBinaryExpression((BoundExpression)await VisitExpressionAsync(b.Left), b.Operator, (BoundExpression)await VisitExpressionAsync(b.Right)),
            BoundUnaryExpression u => new BoundUnaryExpression(u.Operator, (BoundExpression)await VisitExpressionAsync(u.Operand)),
            BoundTernaryExpression t => new BoundTernaryExpression((BoundExpression)await VisitExpressionAsync(t.Condition), (BoundExpression)await VisitExpressionAsync(t.ThenExpression), (BoundExpression)await VisitExpressionAsync(t.ElseExpression)),
            BoundFunctionCallExpression f => await VisitFunctionCallAsync(f),
            BoundSubqueryExpression s => new BoundSubqueryExpression((BoundQuery)await VisitQueryAsync(s.Subquery)),
            BoundIndexExpression i => new BoundIndexExpression((BoundExpression)await VisitExpressionAsync(i.Source), (BoundExpression)await VisitExpressionAsync(i.Index)),
            BoundInExpression i => await VisitInExpressionAsync(i),
            BoundColumnExpression c => VisitColumnExpression(c),
            BoundLiteralExpression l => l,
            _ => expr
        };
    }

    private async Task<BoundInExpression> VisitInExpressionAsync(BoundInExpression i)
    {
        var testExpr = (BoundExpression)await VisitExpressionAsync(i.TestExpression);
        var subquery = i.Subquery != null ? (BoundQuery)await VisitQueryAsync(i.Subquery) : null;
        var values = i.Values != null
            ? (await Task.WhenAll(i.Values.Select(v => VisitExpressionAsync(v)))).Select(e => (BoundExpression)e).ToList()
            : null;
        return new BoundInExpression(testExpr, i.IsNotIn, values, subquery);
    }

    private async Task<BoundFunctionCallExpression> VisitFunctionCallAsync(BoundFunctionCallExpression f)
    {
        var newArgs = await Task.WhenAll(f.Arguments.Select(arg => VisitExpressionAsync(arg)));
        return new BoundFunctionCallExpression(f.FunctionName, newArgs.Select(a => (BoundExpression)a).ToList(), f.DataType);
    }

    private BoundExpression VisitColumnExpression(BoundColumnExpression column)
    {
        string documentKey = $"{column.DataSource.Alias}.Document";
        string letKey = $"{column.DataSource.Alias}.Value";

        if (_outerRow.Values.ContainsKey(documentKey) || _outerRow.Values.ContainsKey(letKey))
        {
            var evaluator = new ExpressionEvaluator(_outerRow, _context);
            var value = evaluator.EvaluateAsync(column).GetAwaiter().GetResult();
            return new BoundLiteralExpression(value);
        }

        return column;
    }
}