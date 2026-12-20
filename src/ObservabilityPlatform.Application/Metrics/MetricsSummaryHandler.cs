using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Metrics;

/// <summary>Computes, or reads from the short-lived cache, the summary of a period (port; Infrastructure.Metrics).</summary>
public interface IMetricsQueries
{
    /// <summary>
    /// The summary of the events of <paramref name="scope"/> (narrowed to the criteria's sources) in the criteria's
    /// period. Answers from the cache unless <see cref="MetricsCriteria.Refresh"/> is set; a fresh result replaces the
    /// cached one.
    /// </summary>
    Task<MetricsSummary> SummaryAsync(MetricsCriteria criteria, SourceScope scope, CancellationToken cancellationToken);
}

/// <summary>
/// <c>GET /api/v1/metrics/summary</c> (spec F6, Workflow E): the summary of the person's sources over an explicit
/// period, which the answer echoes. Invalid values are explained (<c>400</c>); a source outside the scope is refused
/// like an unknown one.
/// </summary>
public sealed class MetricsSummaryHandler(IMetricsQueries queries, SourceFilter sourceFilter, TimeProvider timeProvider)
{
    public async Task<Result<MetricsSummary>> HandleAsync(SignedInUser user, MetricsSummaryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var criteria = MetricsCriteria.Parse(request, timeProvider.GetUtcNow());
        if (criteria.IsFailure)
        {
            return Result.Failure<MetricsSummary>(criteria.Error);
        }

        var scope = user.Scope;
        var sources = await sourceFilter.CheckAsync(criteria.Value.SourceIds, scope, cancellationToken);
        if (sources.IsFailure)
        {
            return Result.Failure<MetricsSummary>(sources.Error);
        }

        return Result.Success(await queries.SummaryAsync(criteria.Value, scope, cancellationToken));
    }
}
