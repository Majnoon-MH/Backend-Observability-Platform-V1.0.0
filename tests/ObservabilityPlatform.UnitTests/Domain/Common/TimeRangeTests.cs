using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.UnitTests.Domain.Common;

public sealed class TimeRangeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_NoBounds_IsTheLast24Hours()
    {
        var range = TimeRange.Create(from: null, to: null, Now).Value;

        range.From.ShouldBe(Now.AddHours(-24));
        range.To.ShouldBe(Now);
        range.Length.ShouldBe(TimeSpan.FromHours(24));
    }

    [Fact]
    public void Create_OnlyTo_Starts24HoursEarlier()
    {
        var to = Now.AddDays(-3);

        var range = TimeRange.Create(from: null, to, Now).Value;

        range.From.ShouldBe(to.AddHours(-24));
        range.To.ShouldBe(to);
    }

    [Fact]
    public void Create_OnlyFrom_EndsNow()
    {
        var range = TimeRange.Create(Now.AddHours(-1), to: null, Now).Value;

        range.From.ShouldBe(Now.AddHours(-1));
        range.To.ShouldBe(Now);
    }

    [Fact]
    public void Create_ConvertsToUtc()
    {
        var plusTwo = TimeSpan.FromHours(2);

        var range = TimeRange.Create(new DateTimeOffset(2026, 12, 19, 10, 0, 0, plusTwo), new DateTimeOffset(2026, 12, 19, 14, 0, 0, plusTwo), Now).Value;

        range.From.Offset.ShouldBe(TimeSpan.Zero);
        range.To.Offset.ShouldBe(TimeSpan.Zero);
        range.From.ShouldBe(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Create_EmptyPeriod_FailsOnFrom()
    {
        var result = TimeRange.Create(Now, Now, Now);

        result.Error!.Target.ShouldBe("from");
        result.Error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
    }

    [Fact]
    public void Create_FromAfterTo_FailsOnFrom() =>
        TimeRange.Create(Now.AddMinutes(1), Now, Now).Error!.Target.ShouldBe("from");

    [Fact]
    public void Create_Exactly30Days_Succeeds() =>
        TimeRange.Create(Now.AddDays(-30), Now, Now).IsSuccess.ShouldBeTrue();

    [Fact]
    public void Create_LongerThan30Days_FailsOnTo()
    {
        var result = TimeRange.Create(Now.AddDays(-30).AddTicks(-1), Now, Now);

        result.Error!.Target.ShouldBe("to");
        result.Error.Message.ShouldContain("30 days");
    }

    [Fact]
    public void Contains_IsHalfOpen()
    {
        var range = TimeRange.Create(Now.AddHours(-1), Now, Now).Value;

        range.Contains(range.From).ShouldBeTrue();
        range.Contains(Now.AddMinutes(-1)).ShouldBeTrue();
        range.Contains(range.To).ShouldBeFalse();
        range.Contains(range.From.AddTicks(-1)).ShouldBeFalse();
    }
}
