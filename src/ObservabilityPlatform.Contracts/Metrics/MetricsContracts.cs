using ObservabilityPlatform.Contracts.Common;

namespace ObservabilityPlatform.Contracts.Metrics;

/// <summary>
/// The query of <c>GET /api/v1/metrics/summary</c> (spec F6, D-018), as sent: values are checked by the handler, so every
/// problem is reported under its parameter.
/// </summary>
public sealed record MetricsSummaryRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string>? SourceIds { get; init; }

    /// <summary>True: compute now instead of answering from the short-lived cache.</summary>
    public bool Refresh { get; init; }
}

/// <summary>
/// A summary of the events reported in <see cref="Period"/> (spec F6): counts by severity, the endpoints with the most
/// failures and the 95th percentile of request durations. It describes what sources reported, not whether they are
/// available or healthy. <see cref="GeneratedAt"/> and <see cref="FromCache"/> say how fresh it is.
/// </summary>
public sealed record MetricsSummary(
    Period Period,
    DateTimeOffset GeneratedAt,
    bool FromCache,
    IReadOnlyDictionary<string, long> EventsBySeverity,
    IReadOnlyList<FailingEndpoint> TopFailingEndpoints,
    RequestDuration RequestDuration)
{
    /// <summary>How many endpoints <see cref="TopFailingEndpoints"/> lists at most.</summary>
    public const int TopEndpointCount = 10;
}

/// <summary>An endpoint and how many Error and Critical events it had in the period.</summary>
public sealed record FailingEndpoint(string Endpoint, long ErrorCount);

/// <summary>The 95th percentile of the reported durations (null without any), and how many durations it is based on.</summary>
public sealed record RequestDuration(double? P95Ms, long SampleSize);
