using System.Globalization;
using System.Net;
using System.Text.Json;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Metrics;

/// <summary>
/// <c>GET /api/v1/metrics/summary</c> through the whole pipeline (spec F6, D-018, D-057; AC-13 to AC-16): the numbers of
/// a clearly echoed period, the short-lived cache and <c>refresh</c>, each person's own sources only, explained
/// refusals, and wording that never claims availability or health.
/// </summary>
public sealed class MetricsSummaryTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public const string SummaryPath = "/api/v1/metrics/summary";

    private static readonly DateTimeOffset Start =
        new DateTimeOffset(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero).AddMinutes(-30);

    private static readonly TestPersona ScopedAuditor = new("metrics-auditor-1", "Mia Metrics", [], AllSources: false);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSummary_CountsBySeverity_ListsTheFailingEndpoints_AndGivesTheP95_ForTheEchoedPeriod()
    {
        var sourceId = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var (from, to) = (Iso(Start), Iso(Start.AddHours(1)));

        var summary = await GetAsync(client, $"{SummaryPath}?sourceId={sourceId}&from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");

        (summary.Period.From, summary.Period.To).ShouldBe((Start, Start.AddHours(1)));
        summary.EventsBySeverity.ShouldBe(new Dictionary<string, long> { ["Information"] = 4, ["Warning"] = 1, ["Error"] = 3, ["Critical"] = 2 });
        summary.TopFailingEndpoints.ShouldBe([new FailingEndpoint("POST /api/payments/{id}", 3), new FailingEndpoint("GET /api/orders/{id}", 1)]);
        summary.RequestDuration.ShouldBe(new RequestDuration(385, 4));
        summary.GeneratedAt.ShouldBeInRange(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
        summary.FromCache.ShouldBeFalse();
    }

    [Fact]
    public async Task TheDefaultPeriod_IsThe24HoursEndingAtTheNextWholeMinute()
    {
        using var client = api.CreateClientFor(TestPersonas.Auditor);

        var summary = await GetAsync(client, SummaryPath);

        summary.Period.To.ShouldBeInRange(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1));
        (summary.Period.To.Second, summary.Period.To.Millisecond).ShouldBe((0, 0));
        (summary.Period.To - summary.Period.From).ShouldBe(TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task ASecondRequest_ReusesTheResult_UntilRefreshIsAskedFor()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(key.ApiKey, Event("first", 1, "Error", "GET /api/cache"));
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var path = $"{SummaryPath}?sourceId={source.Id}";

        var first = await GetAsync(client, path);
        await api.IngestAsync(key.ApiKey, Event("second", 2, "Error", "GET /api/cache"));
        var cached = await GetAsync(client, path);
        var refreshed = await GetAsync(client, path + "&refresh=true");
        var afterRefresh = await GetAsync(client, path);

        (first.FromCache, first.EventsBySeverity["Error"]).ShouldBe((false, 1));
        (cached.FromCache, cached.EventsBySeverity["Error"], cached.GeneratedAt).ShouldBe((true, 1, first.GeneratedAt));
        (refreshed.FromCache, refreshed.EventsBySeverity["Error"]).ShouldBe((false, 2));
        refreshed.GeneratedAt.ShouldBeGreaterThanOrEqualTo(first.GeneratedAt);
        (afterRefresh.FromCache, afterRefresh.EventsBySeverity["Error"]).ShouldBe((true, 2));
    }

    [Fact]
    public async Task APersonLimitedToSomeSources_GetsOnlyTheirNumbers_EvenRightAfterSomeoneSeesEverything()
    {
        var mine = await ArrangeAsync();
        var theirs = await ArrangeAsync();
        await TestUsers.GrantAsync(api, ScopedAuditor, [Role.Auditor], [mine]);
        using var everyone = api.CreateClientFor(TestPersonas.Operator);
        using var limited = api.CreateClientFor(ScopedAuditor);
        var period = $"from={Uri.EscapeDataString(Iso(Start))}&to={Uri.EscapeDataString(Iso(Start.AddHours(1)))}";

        var all = await GetAsync(everyone, $"{SummaryPath}?{period}");
        var own = await GetAsync(limited, $"{SummaryPath}?{period}");
        using var other = await limited.GetAsync($"{SummaryPath}?{period}&sourceId={theirs}", Cancel);

        all.EventsBySeverity["Error"].ShouldBeGreaterThanOrEqualTo(6);
        (own.FromCache, own.EventsBySeverity["Error"], own.EventsBySeverity["Critical"]).ShouldBe((false, 3, 2));
        (await other.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("sourceId")[0].GetString()
            .ShouldBe($"The source {theirs} doesn't exist or isn't one you can see.");
    }

    [Fact]
    public async Task InvalidValues_AreExplained()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var invalid = await client.GetAsync($"{SummaryPath}?from=yesterday&sourceId=orders", Cancel);
        using var tooLong = await client.GetAsync($"{SummaryPath}?from=2026-11-01T00:00:00Z&to=2026-12-01T00:00:01Z", Cancel);
        using var notABoolean = await client.GetAsync($"{SummaryPath}?refresh=maybe", Cancel);

        (await invalid.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").EnumerateObject().Select(field => field.Name)
            .ShouldBe(["from", "sourceId"], ignoreOrder: true);
        (await tooLong.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("to")[0].GetString()
            .ShouldBe("The period cannot exceed 30 days.");
        await notABoolean.ShouldBeProblemAsync(400, "bad-request");
    }

    /// <summary>Spec F6: the summary is never presented as availability or overall health.</summary>
    [Fact]
    public async Task TheAnswer_NeverClaimsAvailabilityOrHealth()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync(SummaryPath, Cancel);
        var body = await response.Content.ReadAsStringAsync(Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(body);
        json.RootElement.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["period", "generatedAt", "fromCache", "eventsBySeverity", "topFailingEndpoints", "requestDuration"]);
        foreach (var word in new[] { "health", "availab", "uptime", "status" })
        {
            body.ShouldNotContain(word, Case.Insensitive);
        }
    }

    /// <summary>
    /// A fresh source reports, within the first hour after <see cref="Start"/>: 4 Information (durations 100, 200, 300 and
    /// 400 ms), a Warning, 3 Errors (two on one endpoint, one without an endpoint) and 2 Criticals; returns its ID.
    /// </summary>
    private async Task<Guid> ArrangeAsync()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(
            key.ApiKey,
            Event("i1", 1, "Information", "GET /api/orders/1", """ "durationMs": 100 """),
            Event("i2", 2, "Information", "GET /api/orders/2", """ "durationMs": 200 """),
            Event("i3", 3, "Information", "GET /api/orders/3", """ "durationMs": 300 """),
            Event("i4", 4, "Information", "GET /api/orders/4", """ "durationMs": 400 """),
            Event("w1", 5, "Warning", "GET /api/orders/5"),
            Event("e1", 6, "Error", "POST /api/payments/7"),
            Event("e2", 7, "Error", "POST /api/payments/8"),
            Event("e3", 8, "Error", null),
            Event("c1", 9, "Critical", "POST /api/payments/9"),
            Event("c2", 10, "Critical", "GET /api/orders/6"));
        return source.Id;
    }

    private static string Event(string eventId, int minute, string severity, string? endpoint, string? extra = null) =>
        $$"""
        { "eventId": "{{eventId}}", "occurredAt": "{{Iso(Start.AddMinutes(minute))}}", "severity": "{{severity}}"
          {{(endpoint is null ? "" : $", \"endpoint\": \"{endpoint}\"")}}{{(extra is null ? "" : ", " + extra)}} }
        """;

    private static string Iso(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static async Task<MetricsSummary> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<MetricsSummary>();
    }
}
