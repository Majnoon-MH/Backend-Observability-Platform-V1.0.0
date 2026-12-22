namespace ObservabilityPlatform.Infrastructure.Metrics;

/// <summary>
/// How many stored events one source reported in one hour (UTC), by severity and, for Error and Critical, by endpoint
/// (empty when there is none, and for the other severities, which the summary doesn't split). Database triggers on
/// <c>events</c> keep these rows exact in the same transaction (D-067); the application only reads them.
/// </summary>
internal sealed class HourlyEventCount
{
    public Guid SourceId { get; private set; }

    public DateTimeOffset Hour { get; private set; }

    public short Severity { get; private set; }

    public string Endpoint { get; private set; } = string.Empty;

    public long EventCount { get; private set; }
}

/// <summary>
/// How many events of one source and hour have a duration within one range of values. <see cref="Bucket"/> is the
/// 1-based position in the database function <c>event_duration_bounds()</c>. It only narrows down where a percentile
/// lies; the exact value is then read from the events (D-067).
/// </summary>
internal sealed class HourlyDurationCount
{
    public Guid SourceId { get; private set; }

    public DateTimeOffset Hour { get; private set; }

    public short Bucket { get; private set; }

    public long EventCount { get; private set; }
}
