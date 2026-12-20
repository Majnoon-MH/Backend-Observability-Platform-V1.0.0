using System.Linq.Expressions;
using ObservabilityPlatform.Application.Common;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Applies a person's source scope to a query (ARCHITECTURE section 9.3). Every event, incident and metrics query
/// goes through it: with an explicit list only rows of those sources remain (<c>source_id = ANY(@ids)</c>); with
/// every source in scope nothing is added.
/// </summary>
internal static class SourceScopeFilter
{
    public static IQueryable<T> WithinScope<T>(this IQueryable<T> query, SourceScope scope, Expression<Func<T, Guid>> sourceIdOf)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(sourceIdOf);
        if (scope.AllSources)
        {
            return query;
        }

        // A captured list becomes one array parameter, so every scope shares the same query plan.
        List<Guid> allowed = [.. scope.SourceIds];
        Expression<Func<Guid, bool>> isAllowed = sourceId => allowed.Contains(sourceId);
        var body = new ParameterReplacer(isAllowed.Parameters[0], sourceIdOf.Body).Visit(isAllowed.Body);
        return query.Where(Expression.Lambda<Func<T, bool>>(body, sourceIdOf.Parameters));
    }

    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == parameter ? replacement : base.VisitParameter(node);
    }
}
