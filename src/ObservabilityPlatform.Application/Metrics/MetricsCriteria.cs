using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Common;
using MetricsSummaryRequest = ObservabilityPlatform.Contracts.Metrics.MetricsSummaryRequest;

namespace ObservabilityPlatform.Application.Metrics;

/// <summary>
/// A checked summary request (spec F6, D-018, D-057): the period (default the 24 hours ending at the next whole minute,
/// at most 30 days), the sources to narrow down to, and whether to bypass the cache.
/// </summary>
public sealed record MetricsCriteria
{
    private MetricsCriteria(TimeRange period) => Period = period;

    public TimeRange Period { get; }

    /// <summary>Empty: every source in the person's scope. Checked against the scope by <see cref="SourceFilter"/>.</summary>
    public IReadOnlySet<Guid> SourceIds { get; private init; } = new HashSet<Guid>();

    public bool Refresh { get; private init; }

    /// <summary>
    /// The default end of the period: <paramref name="now"/> rounded up to the next whole minute, so that requests within
    /// the same minute ask for the same period and can share one cached result (D-057).
    /// </summary>
    public static DateTimeOffset DefaultEnd(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var minute = new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
        return minute == utc ? minute : minute.AddMinutes(1);
    }

    /// <summary>Checks every value and reports every invalid one, each under its query parameter.</summary>
    public static Result<MetricsCriteria> Parse(MetricsSummaryRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reader = new QueryReader();
        var from = reader.Timestamp(request.From, "from");
        var to = reader.Timestamp(request.To, "to");
        var sourceIds = reader.SourceIds(request.SourceIds);

        TimeRange? period = null;
        if (from is not { Valid: false } && to is not { Valid: false })
        {
            var range = TimeRange.Create(from?.Time, to?.Time ?? DefaultEnd(now), now);
            if (range.IsFailure)
            {
                reader.Add(range.Error);
            }
            else
            {
                period = range.Value;
            }
        }

        return reader.Finish(() => new MetricsCriteria(period!) { SourceIds = sourceIds, Refresh = request.Refresh });
    }
}
