namespace ObservabilityPlatform.Domain.Common;

/// <summary>
/// A half-open period <c>[From, To)</c> in UTC (D-024). Searches and summaries always run over an explicit period:
/// by default the last 24 hours, at most 30 days (spec F3, F6).
/// </summary>
public sealed record TimeRange
{
    public static readonly TimeSpan DefaultLength = TimeSpan.FromHours(24);
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(30);

    private TimeRange(DateTimeOffset from, DateTimeOffset to)
    {
        From = from;
        To = to;
    }

    /// <summary>Inclusive start, UTC.</summary>
    public DateTimeOffset From { get; }

    /// <summary>Exclusive end, UTC.</summary>
    public DateTimeOffset To { get; }

    public TimeSpan Length => To - From;

    /// <summary>
    /// Builds the effective period. <paramref name="to"/> defaults to <paramref name="now"/>, and
    /// <paramref name="from"/> defaults to 24 hours before <c>to</c>. The period must not be empty or longer than 30 days.
    /// </summary>
    public static Result<TimeRange> Create(DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var end = (to ?? now).ToUniversalTime();
        var start = (from ?? end - DefaultLength).ToUniversalTime();

        if (start >= end)
        {
            return Result.Failure<TimeRange>(DomainError.Validation("'from' must be earlier than 'to'.", "from"));
        }

        if (end - start > MaxLength)
        {
            return Result.Failure<TimeRange>(DomainError.Validation("The period cannot exceed 30 days.", "to"));
        }

        return Result.Success(new TimeRange(start, end));
    }

    public bool Contains(DateTimeOffset instant) => instant >= From && instant < To;
}
