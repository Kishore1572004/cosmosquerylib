using CosmosDb.Query.Engine.Binder;

namespace CosmosDb.Query.Engine.Optimizer;

public sealed class PredicatePushdownRule
{
    public BoundQuery Apply(BoundQuery query)
    {
        if (query.Where == null) { return query; }
        if (query.From is BoundSubquerySource subquerySource) { subquerySource.Subquery = new Optimizer().Optimize(subquerySource.Subquery); }
        foreach (var join in query.Joins) { if (join is BoundStandardJoin { DataSource: BoundSubquerySource joinSubquerySource }) { joinSubquerySource.Subquery = new Optimizer().Optimize(joinSubquerySource.Subquery); } }
        var remainingWhere = query.Where;
        var allAliasesInScope = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { query.From.Alias };
        foreach (var join in query.Joins)
        {
            if (join is BoundStandardJoin standardJoin)
            {
                var rightAlias = standardJoin.DataSource.Alias;
                var (joinCondition, stillRemaining) = AliasFinder.ExtractJoinCondition(allAliasesInScope, rightAlias, remainingWhere);
                if (joinCondition != null) { standardJoin.OnExpression = standardJoin.OnExpression == null ? joinCondition : new BoundBinaryExpression(standardJoin.OnExpression, Parser.TokenType.KeywordAnd, joinCondition); remainingWhere = stillRemaining; }
                allAliasesInScope.Add(rightAlias);
            }
        }
        var (pushedDown, finalRemaining) = AliasFinder.ExtractFiltersForAlias(query.From.Alias, remainingWhere);
        if (pushedDown != null && query.From is BoundTableSource tableSource) { query.From = new PushedDownBoundDataSource(tableSource, pushedDown); remainingWhere = finalRemaining; }
        foreach (var join in query.Joins)
        {
            if (join is BoundStandardJoin { JoinType: not "LEFT", DataSource: BoundTableSource joinTableSource } standardJoin)
            {
                (pushedDown, finalRemaining) = AliasFinder.ExtractFiltersForAlias(joinTableSource.Alias, remainingWhere);
                if (pushedDown != null) { standardJoin.DataSource = new PushedDownBoundDataSource(joinTableSource, pushedDown); remainingWhere = finalRemaining; }
            }
        }
        query.Where = remainingWhere;
        return query;
    }
}