using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Metrics;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Metrics;

/// <summary>
/// The summary metrics against PostgreSQL (spec F6, D-018, ARCHITECTURE 7.6): zero-filled counts over the half-open
/// period, the top failing endpoints with a fixed tie-break, the 95th percentile as defined by <c>percentile_cont</c>,
/// the scope, and the short-lived cache with <c>refresh</c>. Random periods compare the hourly counts' shortcut (D-067)
/// with plain counting.
/// </summary>
public sealed class MetricsQueriesTests(PostgresServerFixture server) : IDisposable
{
    private static readonly DateTimeOffset From = TestData.Now.AddHours(-24);
    private static readonly DateTimeOffset To = TestData.Now;

    private readonly ServiceProvider _services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
    private readonly FakeTimeProvider _time = new(TestData.Now);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task AnEmptyPeriod_HasZeroCounts_NoEndpoints_AndNoPercentile()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);

        var summary = await SummaryAsync(database);

        summary.EventsBySeverity.ShouldBe(
            new Dictionary<string, long> { ["Information"] = 0, ["Warning"] = 0, ["Error"] = 0, ["Critical"] = 0 });
        summary.EventsBySeverity.Keys.ShouldBe(["Information", "Warning", "Error", "Critical"]);
        summary.TopFailingEndpoints.ShouldBeEmpty();
        summary.RequestDuration.ShouldBe(new RequestDuration(null, 0));
        (summary.Period.From, summary.Period.To, summary.GeneratedAt, summary.FromCache).ShouldBe((From, To, TestData.Now, false));
    }

    [Fact]
    public async Task Counts_CoverExactlyTheHalfOpenPeriod()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await AddAsync(database, source.Id,
            (From, Severity.Error, null, null),
            (From.AddHours(1), Severity.Information, null, null),
            (From.AddHours(2), Severity.Information, null, null),
            (To.AddTicks(-10), Severity.Critical, null, null),
            (From.AddTicks(-10), Severity.Warning, null, null),
            (To, Severity.Warning, null, null));

        var summary = await SummaryAsync(database);

        summary.EventsBySeverity.ShouldBe(new Dictionary<string, long> { ["Information"] = 2, ["Warning"] = 0, ["Error"] = 1, ["Critical"] = 1 });
    }

    [Theory]
    [InlineData(new[] { 812.4 }, 812.4)]
    [InlineData(new[] { 100.0, 200.0 }, 195.0)]
    [InlineData(new[] { 5.0, 5.0, 5.0, 5.0 }, 5.0)]
    [InlineData(new[] { 0.0, 1.0, 1.0, 1.0, 1000.0 }, 800.2)]
    public async Task ThePercentile_IsPercentileContOverTheDurations(double[] durations, double expected)
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await AddAsync(database, source.Id, [.. durations.Select((duration, index) => (From.AddMinutes(index + 1), Severity.Information, (string?)null, (double?)duration))]);
        await AddAsync(database, source.Id, (From.AddMinutes(30), Severity.Error, null, null));

        var summary = await SummaryAsync(database);

        summary.RequestDuration.SampleSize.ShouldBe(durations.Length);
        summary.RequestDuration.P95Ms!.Value.ShouldBe(expected, tolerance: 1e-9);
    }

    [Fact]
    public async Task ThePercentile_MatchesTheDefinition_OnALargeRandomSet()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var random = new Random(7070);
        var durations = Enumerable.Range(0, 1_500).Select(_ => Math.Round(random.NextDouble() * 4_000, 3)).ToArray();
        await AddAsync(database, source.Id, [.. durations.Select((duration, index) => (From.AddSeconds(index + 1), Severity.Information, (string?)null, (double?)duration))]);

        var summary = await SummaryAsync(database);

        summary.RequestDuration.SampleSize.ShouldBe(1_500);
        summary.RequestDuration.P95Ms!.Value.ShouldBe(PercentileCont(durations, 0.95), tolerance: 1e-6);
    }

    /// <summary>
    /// 1,200 events of three sources over 40 hours, many exactly on an hour: for periods of any length and place, scopes
    /// and chosen sources, the summary equals counting the events one by one.
    /// </summary>
    [Fact]
    public async Task AnyPeriodScopeAndSources_GiveExactlyWhatCountingTheEventsGives()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var random = new Random(6700);
        var sources = new[] { (await Seed.SourceAsync(database, Cancel)).Id, (await Seed.SourceAsync(database, Cancel)).Id, (await Seed.SourceAsync(database, Cancel)).Id };
        string?[] endpoints = ["POST /api/orders", "GET /api/orders/{id}", "job:sync", null];
        var start = TestData.Now.AddHours(-40);
        DateTimeOffset AnyTime() => start.AddMinutes(random.Next(5) == 0 ? 60 * random.Next(40) : random.Next(40 * 60));
        var events = Enumerable.Range(0, 1_200).Select(_ => (
            Source: sources[random.Next(3)],
            OccurredAt: AnyTime(),
            Severity: (Severity)random.Next(4),
            Endpoint: endpoints[random.Next(4)],
            DurationMs: random.Next(6) == 0 ? (double?)null : Math.Round(Math.Exp(random.NextDouble() * 9), random.Next(4)))).ToList();
        foreach (var group in events.GroupBy(row => row.Source))
        {
            await AddAsync(database, group.Key, [.. group.Select(row => (row.OccurredAt, row.Severity, row.Endpoint, row.DurationMs))]);
        }

        for (var round = 0; round < 60; round++)
        {
            var (one, other) = (AnyTime(), AnyTime());
            var (from, to) = one < other ? (one, other) : (other, one.AddMinutes(1));
            var allowed = random.Next(2) == 0 ? sources : [.. sources.Take(1 + random.Next(2))];
            var chosen = random.Next(3) == 0 ? allowed.Take(1).ToList() : null;
            var expected = events.Where(row => row.OccurredAt >= from && row.OccurredAt < to && (chosen ?? [.. allowed]).Contains(row.Source)).ToList();
            var durations = expected.Where(row => row.DurationMs is not null).Select(row => row.DurationMs!.Value).ToArray();

            var summary = await SummaryAsync(
                database, allowed.Length == 3 ? SourceScope.All : SourceScope.Only(allowed), chosen, refresh: true, from: from, to: to);

            var context = $"{from:O} to {to:O}, {allowed.Length} sources allowed, {chosen?.Count} chosen";
            summary.EventsBySeverity.ShouldBe(
                Severities.All.ToDictionary(severity => severity.ToString(), severity => (long)expected.Count(row => row.Severity == severity)), context);
            summary.TopFailingEndpoints.ShouldBe(
                expected.Where(row => row.Severity >= Severity.Error && row.Endpoint is not null).GroupBy(row => row.Endpoint!)
                    .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => new FailingEndpoint(group.Key, group.Count())),
                context);
            summary.RequestDuration.SampleSize.ShouldBe(durations.Length, context);
            if (durations.Length == 0)
            {
                summary.RequestDuration.P95Ms.ShouldBeNull(context);
            }
            else
            {
                summary.RequestDuration.P95Ms!.Value.ShouldBe(PercentileCont(durations, 0.95), tolerance: 1e-9, context);
            }
        }
    }

    /// <summary>Ties are broken byte by byte (<c>COLLATE "C"</c>), so <c>job:Zeta</c> comes before <c>job:alpha</c> on every server.</summary>
    [Fact]
    public async Task TopFailingEndpoints_CountErrorAndCritical_TieBreakByName_AndStopAtTen()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var rows = new List<(DateTimeOffset, Severity, string?, double?)>();
        var minute = 0;
        void Add(string? endpoint, Severity severity, int count)
        {
            for (var index = 0; index < count; index++)
            {
                rows.Add((From.AddMinutes(++minute), severity, endpoint, null));
            }
        }

        Add("POST /api/orders", Severity.Error, 5);
        Add("POST /api/orders", Severity.Critical, 2);
        Add("POST /api/orders", Severity.Warning, 9);
        Add("job:beta", Severity.Error, 3);
        Add("job:alpha", Severity.Critical, 3);
        Add("job:Zeta", Severity.Error, 3);
        Add(null, Severity.Critical, 20);
        for (var index = 0; index < 9; index++)
        {
            Add($"GET /api/rare/{(char)('a' + index)}", Severity.Error, 1);
        }

        Add("GET /api/quiet", Severity.Information, 40);
        await AddAsync(database, source.Id, [.. rows]);

        var summary = await SummaryAsync(database);

        summary.TopFailingEndpoints.Count.ShouldBe(MetricsSummary.TopEndpointCount);
        summary.TopFailingEndpoints.Take(4).ShouldBe(
        [
            new FailingEndpoint("POST /api/orders", 7),
            new FailingEndpoint("job:Zeta", 3),
            new FailingEndpoint("job:alpha", 3),
            new FailingEndpoint("job:beta", 3),
        ]);
        summary.TopFailingEndpoints.Skip(4).Select(endpoint => endpoint.Endpoint).ShouldBe(
            ["GET /api/rare/a", "GET /api/rare/b", "GET /api/rare/c", "GET /api/rare/d", "GET /api/rare/e", "GET /api/rare/f"]);
        summary.TopFailingEndpoints.ShouldAllBe(endpoint => endpoint.Endpoint != "GET /api/quiet");
    }

    [Fact]
    public async Task TheScope_AndTheChosenSources_LimitEveryNumber()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var orders = await Seed.SaveAsync(database, TestData.Source(Seed.Unique("Orders")), Cancel);
        var payments = await Seed.SaveAsync(database, TestData.Source(Seed.Unique("Payments")), Cancel);
        await AddAsync(database, orders.Id, (From.AddHours(1), Severity.Error, "POST /api/orders", 100.0));
        await AddAsync(database, payments.Id, (From.AddHours(2), Severity.Critical, "POST /api/payments", 900.0), (From.AddHours(3), Severity.Critical, "POST /api/payments", 900.0));

        var onlyOrders = await SummaryAsync(database, scope: SourceScope.Only([orders.Id]));
        var choosePayments = await SummaryAsync(database, sources: [payments.Id]);
        var everything = await SummaryAsync(database);

        (onlyOrders.EventsBySeverity["Error"], onlyOrders.EventsBySeverity["Critical"], onlyOrders.RequestDuration.SampleSize).ShouldBe((1, 0, 1));
        onlyOrders.TopFailingEndpoints.ShouldHaveSingleItem().Endpoint.ShouldBe("POST /api/orders");
        (choosePayments.EventsBySeverity["Error"], choosePayments.EventsBySeverity["Critical"]).ShouldBe((0, 2));
        (everything.EventsBySeverity["Error"], everything.EventsBySeverity["Critical"], everything.RequestDuration.SampleSize).ShouldBe((1, 2, 3));
    }

    [Fact]
    public async Task AResult_IsReusedForTheSamePeriodAndScope_UntilRefreshed()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await AddAsync(database, source.Id, (From.AddHours(1), Severity.Error, null, null));

        var first = await SummaryAsync(database);
        await AddAsync(database, source.Id, (From.AddHours(2), Severity.Error, null, null));
        _time.Advance(TimeSpan.FromSeconds(5));
        var cached = await SummaryAsync(database);
        var otherScope = await SummaryAsync(database, scope: SourceScope.Only([source.Id]));
        var refreshed = await SummaryAsync(database, refresh: true);
        var afterRefresh = await SummaryAsync(database);

        (first.FromCache, first.EventsBySeverity["Error"]).ShouldBe((false, 1));
        (cached.FromCache, cached.EventsBySeverity["Error"], cached.GeneratedAt).ShouldBe((true, 1, first.GeneratedAt));
        (otherScope.FromCache, otherScope.EventsBySeverity["Error"]).ShouldBe((false, 2));
        (refreshed.FromCache, refreshed.EventsBySeverity["Error"], refreshed.GeneratedAt).ShouldBe((false, 2, TestData.Now.AddSeconds(5)));
        (afterRefresh.FromCache, afterRefresh.EventsBySeverity["Error"]).ShouldBe((true, 2));
    }

    [Fact]
    public void TheCacheKey_DependsOnThePeriodTheScopeAndTheSources_NotOnTheirOrder()
    {
        var a = TestData.NewId();
        var b = TestData.NewId();
        var all = Criteria();

        var keys = new[]
        {
            MetricsQueries.CacheKey(all, SourceScope.All),
            MetricsQueries.CacheKey(all, SourceScope.Only([a])),
            MetricsQueries.CacheKey(all, SourceScope.Only([a, b])),
            MetricsQueries.CacheKey(Criteria(sources: [a]), SourceScope.All),
            MetricsQueries.CacheKey(Criteria(from: From.AddMinutes(1)), SourceScope.All),
        };

        keys.ShouldBeUnique();
        MetricsQueries.CacheKey(all, SourceScope.Only([b, a])).ShouldBe(keys[2]);
        MetricsQueries.CacheKey(Criteria(sources: [b, a]), SourceScope.All).ShouldBe(MetricsQueries.CacheKey(Criteria(sources: [a, b]), SourceScope.All));
    }

    /// <summary>PostgreSQL's <c>percentile_cont</c>: linear interpolation at position <c>fraction × (n − 1)</c> of the sorted values.</summary>
    private static double PercentileCont(double[] values, double fraction)
    {
        var sorted = values.Order().ToArray();
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    private static MetricsCriteria Criteria(
        IReadOnlyList<Guid>? sources = null, bool refresh = false, DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        var request = new MetricsSummaryRequest
        {
            From = (from ?? From).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            To = (to ?? To).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            SourceIds = sources?.Select(id => id.ToString()).ToList(),
            Refresh = refresh,
        };
        var criteria = MetricsCriteria.Parse(request, TestData.Now);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);
        return criteria.Value;
    }

    private async Task<MetricsSummary> SummaryAsync(
        TestDatabase database,
        SourceScope? scope = null,
        IReadOnlyList<Guid>? sources = null,
        bool refresh = false,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        await using var context = database.CreateApplicationDbContext();
        var queries = new MetricsQueries(context, _services.GetRequiredService<HybridCache>(), _time, Options.Create(new MetricsOptions { CacheSeconds = 600 }));
        return await queries.SummaryAsync(Criteria(sources, refresh, from, to), scope ?? SourceScope.All, Cancel);
    }

    private static async Task AddAsync(TestDatabase database, Guid sourceId, params (DateTimeOffset OccurredAt, Severity Severity, string? Endpoint, double? DurationMs)[] rows)
    {
        await using var context = database.CreateApplicationDbContext();
        foreach (var (occurredAt, severity, endpoint, duration) in rows)
        {
            context.Events.Add(TestData.Event(sourceId, TestData.EventDraft($"m-{Guid.NewGuid():N}", severity) with
            {
                OccurredAt = occurredAt,
                Endpoint = endpoint is null ? null : Endpoint.Create(endpoint).Value,
                DurationMs = duration,
            }));
        }

        await context.SaveChangesAsync(Cancel);
    }
}
