using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Contracts.Metrics;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Metrics;

/// <summary>Operational summary metrics (spec F6, Workflow E): <c>metrics.read</c>, limited to the person's sources.</summary>
internal static class MetricsEndpoints
{
    public const string Route = "/metrics/summary";

    public static RouteGroupBuilder MapMetricsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet(Route, SummaryAsync)
            .RequirePermission(MetricsRead)
            .WithName("GetMetricsSummary")
            .WithTags("Metrics")
            .WithSummary("A summary of the events reported in a period: counts by severity, the endpoints with the most failures and the 95th percentile of durations.")
            .WithDescription(
                "It describes what the sources reported; it is not a measure of availability or health. The default period is the 24 hours " +
                "ending at the next whole minute, at most 30 days, and the answer echoes it. The same period and scope reuse a result for a " +
                "short time (fromCache, generatedAt); refresh=true computes it again.")
            .Produces<MetricsSummary>()
            .ProducesValidationProblem();
        return api;
    }

    private static async Task<IResult> SummaryAsync(
        [Description("Start of the period, inclusive: an ISO-8601 time with a time zone (Z or ±hh:mm, + sent as %2B). Default: 24 hours before 'to'.")]
        string? from,
        [Description("End of the period, exclusive. Default: the next whole minute. The period may not exceed 30 days.")]
        string? to,
        [Description("A source ID; repeat for several (at most 50). Each must be a source the caller can see.")]
        string[]? sourceId,
        [Description("true: compute now instead of reusing a recent result.")]
        bool? refresh,
        CurrentUser currentUser,
        MetricsSummaryHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new MetricsSummaryRequest { From = from, To = to, SourceIds = sourceId, Refresh = refresh ?? false };
        return (await handler.HandleAsync(currentUser.Required, request, cancellationToken)).ToHttp(summary => TypedResults.Ok(summary));
    }
}
