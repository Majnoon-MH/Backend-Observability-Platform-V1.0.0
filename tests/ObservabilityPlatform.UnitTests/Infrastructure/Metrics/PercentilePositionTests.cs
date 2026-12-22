using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Infrastructure.Metrics;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Metrics;

/// <summary>
/// The summary's shortcuts (D-067): counts per range lead to exactly the durations that decide a percentile, and a
/// period is split into whole hours and the rest without gaps or overlaps.
/// </summary>
public sealed class PercentilePositionTests
{
    [Fact]
    public void OneDuration_IsItsOwnPercentile()
    {
        var position = PercentilePosition.Locate([new DurationRange(10, 20, 1)], 0.95);

        position.ShouldBe(new PercentilePosition(10, 20, Skip: 0, Take: 1, Fraction: 0));
        position.Interpolate([12.5]).ShouldBe(12.5);
    }

    /// <summary>With 21 durations the position is exactly 19 (the 20th value), so nothing is interpolated.</summary>
    [Fact]
    public void AWholePosition_NeedsOneDuration()
    {
        var position = PercentilePosition.Locate([new DurationRange(0, 1, 15), new DurationRange(5, 6, 6)], 0.95);

        position.ShouldBe(new PercentilePosition(5, 6, Skip: 4, Take: 1, Fraction: 0));
    }

    /// <summary>The two neighbours can lie in different ranges: both must be read, with everything between them.</summary>
    [Fact]
    public void ThePositionBetweenTwoRanges_ReadsBoth()
    {
        // 0.5 × (4 − 1) = 1.5: between the last of the first range and the first of the second.
        var position = PercentilePosition.Locate([new DurationRange(1, 2, 2), new DurationRange(100, 120, 2)], 0.5);

        position.ShouldBe(new PercentilePosition(1, 120, Skip: 1, Take: 2, Fraction: 0.5));
        position.Interpolate([1.5, 101.5]).ShouldBe(51.5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(0.95)]
    [InlineData(1)]
    public void RandomDurations_GiveTheDefinition(double share)
    {
        var random = new Random(6767);
        for (var round = 0; round < 200; round++)
        {
            // Few distinct values, so that ranges are shared, skipped and exactly on a boundary.
            var durations = Enumerable.Range(0, random.Next(1, 60)).Select(_ => (double)random.Next(0, 50)).Order().ToArray();
            DurationRange[] ranges =
                [.. durations.GroupBy(duration => Math.Floor(duration / 10)).Select(group => new DurationRange(group.Key * 10, (group.Key + 1) * 10, group.Count()))];

            var position = PercentilePosition.Locate(ranges, share);
            var read = durations.Where(duration => duration >= position.From && duration < position.Below).Skip((int)position.Skip).Take(position.Take).ToArray();

            position.Interpolate(read).ShouldBe(Definition(durations, share));
        }
    }

    [Theory]
    [InlineData("2026-12-22T10:00:00Z", "2026-12-22T12:00:00Z", "2026-12-22T10:00:00Z", "2026-12-22T12:00:00Z")]
    [InlineData("2026-12-22T09:59:59.9999999Z", "2026-12-22T12:00:00.0000001Z", "2026-12-22T10:00:00Z", "2026-12-22T12:00:00Z")]
    [InlineData("2026-12-22T10:00:00.0000001Z", "2026-12-22T12:59:59Z", "2026-12-22T11:00:00Z", "2026-12-22T12:00:00Z")]
    [InlineData("2026-12-22T13:45:00+03:30", "2026-12-22T15:45:00+03:30", "2026-12-22T11:00:00Z", "2026-12-22T12:00:00Z")]
    public void WholeHours_AreUtcHoursInsideThePeriod(string from, string to, string first, string end) =>
        MetricsQueries.WholeHours(PeriodOf(from, to)).ShouldBe((At(first), At(end)));

    [Theory]
    [InlineData("2026-12-22T10:05:00Z", "2026-12-22T10:55:00Z")]
    [InlineData("2026-12-22T10:05:00Z", "2026-12-22T11:55:00Z")]
    [InlineData("2026-12-22T10:05:00Z", "2026-12-22T11:00:00Z")]
    [InlineData("2026-12-22T10:00:00Z", "2026-12-22T10:59:59Z")]
    public void WithoutAWholeHour_TheWholePeriodIsReadFromTheEvents(string from, string to) =>
        MetricsQueries.WholeHours(PeriodOf(from, to)).ShouldBe((At(to), At(to)));

    private static double Definition(double[] sorted, double share)
    {
        var position = share * (sorted.Length - 1);
        var lower = sorted[(int)Math.Floor(position)];
        var upper = sorted[(int)Math.Ceiling(position)];
        return lower + ((position - Math.Floor(position)) * (upper - lower));
    }

    private static Period PeriodOf(string from, string to) => new(At(from), At(to));

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
}
