namespace ObservabilityPlatform.Infrastructure.Metrics;

/// <summary>How many events have a duration of at least <see cref="From"/> and less than <see cref="Below"/> milliseconds.</summary>
internal readonly record struct DurationRange(double From, double Below, long Count);

/// <summary>
/// Where a percentile lies: after skipping <see cref="Skip"/> events that have a duration in [<see cref="From"/>,
/// <see cref="Below"/>), in ascending order, the next <see cref="Take"/> durations decide it.
/// </summary>
internal sealed record PercentilePosition(double From, double Below, long Skip, int Take, double Fraction)
{
    /// <summary>
    /// Finds the position <c>share × (n − 1)</c> among n sorted durations, as PostgreSQL's <c>percentile_cont</c> defines
    /// it, from counts per range (ascending, none of them empty).
    /// </summary>
    public static PercentilePosition Locate(IReadOnlyList<DurationRange> ranges, double share)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentOutOfRangeException.ThrowIfZero(ranges.Count);

        var position = share * (ranges.Sum(range => range.Count) - 1);
        var lower = (long)Math.Floor(position);
        var upper = (long)Math.Ceiling(position);

        var index = 0;
        var before = 0L;
        void MoveTo(long rank)
        {
            while (before + ranges[index].Count <= rank)
            {
                before += ranges[index].Count;
                index++;
            }
        }

        MoveTo(lower);
        var (from, skip) = (ranges[index].From, lower - before);
        MoveTo(upper);
        return new PercentilePosition(from, ranges[index].Below, skip, upper > lower ? 2 : 1, position - lower);
    }

    /// <summary>The percentile: linear interpolation between the durations read.</summary>
    public double Interpolate(IReadOnlyList<double> durations)
    {
        ArgumentNullException.ThrowIfNull(durations);
        return durations[0] + (Fraction * (durations[^1] - durations[0]));
    }
}
