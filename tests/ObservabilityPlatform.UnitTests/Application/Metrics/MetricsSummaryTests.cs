using System.Reflection;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Metrics;

/// <summary>
/// The summary request (spec F6, D-018, D-057): an explicit period that the answer echoes (the default ends at the next
/// whole minute), sources inside the scope, and a contract that never claims availability or health.
/// </summary>
public sealed class MetricsSummaryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 15, 30, 500, TimeSpan.Zero);

    private readonly FakeMetricsQueries _queries = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("2026-12-19T10:15:30.5000000+00:00", "2026-12-19T10:16:00.0000000+00:00")]
    [InlineData("2026-12-19T10:16:00.0000000+00:00", "2026-12-19T10:16:00.0000000+00:00")]
    [InlineData("2026-12-19T10:16:00.0000001+00:00", "2026-12-19T10:17:00.0000000+00:00")]
    [InlineData("2026-12-19T12:15:30.0000000+02:00", "2026-12-19T10:16:00.0000000+00:00")]
    public void TheDefaultEnd_IsTheNextWholeMinute_InUtc(string now, string expected)
    {
        var end = MetricsCriteria.DefaultEnd(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        end.ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
        end.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void WithoutAPeriod_TheSummaryCoversThe24HoursEndingAtTheNextWholeMinute()
    {
        var criteria = Parse(new MetricsSummaryRequest());

        criteria.Period.To.ShouldBe(new DateTimeOffset(2026, 12, 19, 10, 16, 0, TimeSpan.Zero));
        criteria.Period.Length.ShouldBe(TimeSpan.FromHours(24));
        (criteria.SourceIds.Count, criteria.Refresh).ShouldBe((0, false));
    }

    [Fact]
    public void AGivenPeriod_IsUsedAsSent_AndOneBoundTakesTheOtherDefault()
    {
        var source = TestData.NewId();
        var both = Parse(new MetricsSummaryRequest
        {
            From = "2026-12-01T00:00:00Z", To = "2026-12-08T00:00:00+01:00", SourceIds = [source.ToString()], Refresh = true,
        });
        var fromOnly = Parse(new MetricsSummaryRequest { From = "2026-12-19T00:00:00Z" });
        var toOnly = Parse(new MetricsSummaryRequest { To = "2026-12-10T00:00:00Z" });

        (both.Period.From, both.Period.To).ShouldBe((new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 7, 23, 0, 0, TimeSpan.Zero)));
        (both.SourceIds.Single(), both.Refresh).ShouldBe((source, true));
        fromOnly.Period.To.ShouldBe(MetricsCriteria.DefaultEnd(Now));
        toOnly.Period.From.ShouldBe(new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void EveryProblem_IsExplained_UnderItsParameter()
    {
        ErrorsOf(new MetricsSummaryRequest { From = "yesterday", To = "2026-12-19", SourceIds = ["x"] })
            .ShouldBe(["from", "to", "sourceId"], ignoreOrder: true);
        ErrorsOf(new MetricsSummaryRequest { From = "2026-11-01T00:00:00Z", To = "2026-12-01T00:00:01Z" }).ShouldBe(["to"]);
        ErrorsOf(new MetricsSummaryRequest { From = "2026-12-19T10:00:00Z", To = "2026-12-19T10:00:00Z" }).ShouldBe(["from"]);
        ErrorsOf(new MetricsSummaryRequest { SourceIds = [.. Enumerable.Range(0, SourceFilter.MaxSources + 1).Select(_ => TestData.NewId().ToString())] })
            .ShouldBe(["sourceId"]);
    }

    [Fact]
    public async Task TheSummary_IsComputedWithinThePersonsScope()
    {
        var mine = TestData.NewId();
        var handler = new MetricsSummaryHandler(_queries, new SourceFilter(new FakeSourceDirectory(mine)), new FakeTimeProvider(Now));

        var result = await handler.HandleAsync(Person(mine), new MetricsSummaryRequest { SourceIds = [mine.ToString()], Refresh = true }, Cancel);

        result.Value.Period.To.ShouldBe(MetricsCriteria.DefaultEnd(Now));
        var (criteria, scope) = _queries.Requests.ShouldHaveSingleItem();
        (criteria.Refresh, scope.SourceIds.Single()).ShouldBe((true, mine));
    }

    [Fact]
    public async Task InvalidValues_AndSourcesOutsideTheScope_AreRefused_WithoutComputingAnything()
    {
        var mine = TestData.NewId();
        var theirs = TestData.NewId();
        var handler = new MetricsSummaryHandler(_queries, new SourceFilter(new FakeSourceDirectory(mine, theirs)), new FakeTimeProvider(Now));

        var invalid = await handler.HandleAsync(Person(mine), new MetricsSummaryRequest { From = "soon" }, Cancel);
        var outside = await handler.HandleAsync(Person(mine), new MetricsSummaryRequest { SourceIds = [theirs.ToString()] }, Cancel);

        invalid.Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe("from");
        outside.Error!.Message.ShouldBe(SourceFilter.UnavailableMessage(theirs));
        _queries.Requests.ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentNullException>(() => handler.HandleAsync(null!, new MetricsSummaryRequest(), Cancel));
        Should.Throw<ArgumentNullException>(() => MetricsCriteria.Parse(null!, Now));
    }

    /// <summary>Spec F6: the summary must not be presented as availability or overall health.</summary>
    [Fact]
    public void TheContract_NeverClaimsAvailabilityOrHealth()
    {
        string[] forbidden = ["health", "available", "availability", "uptime", "status", "sla"];
        var names = new[] { typeof(MetricsSummary), typeof(FailingEndpoint), typeof(RequestDuration) }
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(property => property.Name.ToLowerInvariant())
            .ToList();

        names.ShouldNotBeEmpty();
        names.ShouldAllBe(name => !forbidden.Any(word => name.Contains(word)));
        MetricsSummary.TopEndpointCount.ShouldBe(10);
    }

    private static MetricsCriteria Parse(MetricsSummaryRequest request)
    {
        var result = MetricsCriteria.Parse(request, Now);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static List<string?> ErrorsOf(MetricsSummaryRequest request)
    {
        var result = MetricsCriteria.Parse(request, Now);
        result.Error!.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        return [.. result.Error.Flatten().Select(error => error.Target)];
    }

    private static SignedInUser Person(params Guid[] sourceIds) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Olivia Operator",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { Role.Operator },
        Permissions = PermissionCatalog.For([Role.Operator]),
        AllSources = false,
        SourceIds = sourceIds.ToHashSet(),
        MfaAuthenticated = false,
    };
}
