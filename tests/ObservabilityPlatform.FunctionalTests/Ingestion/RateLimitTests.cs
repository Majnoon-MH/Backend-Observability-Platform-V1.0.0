using System.Net;
using System.Text;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Ingestion;

/// <summary>
/// Per-source rate limiting of ingestion (spec S6, D-045), with a bucket of 2 requests that refills one per hour: the
/// third request of a source is refused with <c>429</c> and <c>Retry-After</c>, other sources keep their own bucket,
/// refused credentials take no tokens, and refusals are recorded as <c>security.rate_limited</c>.
/// </summary>
public sealed class RateLimitTests(RateLimitTests.TightRateLimitFixture api) : IClassFixture<RateLimitTests.TightRateLimitFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Body =>
        $$"""{ "events": [ { "eventId": "evt-1", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-1):O}}", "severity": "Error" } ] }""";

    [Fact]
    public async Task ASourceOverItsRate_Gets429WithRetryAfter_WhileOtherSourcesContinue()
    {
        var (_, busy) = await api.CreateSourceWithKeyAsync();
        var (_, quiet) = await api.CreateSourceWithKeyAsync();
        using var busyClient = api.CreateClientWithApiKey(busy.ApiKey);
        using var quietClient = api.CreateClientWithApiKey(quiet.ApiKey);

        using var first = await PostAsync(busyClient);
        using var second = await PostAsync(busyClient);
        using var third = await PostAsync(busyClient);
        using var other = await PostAsync(quietClient);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var problem = await third.ShouldBeProblemAsync(429, "rate-limited");
        third.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromHours(1));
        problem.GetProperty("detail").GetString().ShouldBe("This source sent too many requests. Retry after 3600 seconds.");
        other.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RefusedCredentials_TakeNoTokens()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        var wrongSecret = $"obs_{key.KeyId}_{new string('x', 43)}";
        using var impostor = api.CreateClientWithApiKey(wrongSecret);
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var refused = await PostAsync(impostor);
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var first = await PostAsync(client);
        using var second = await PostAsync(client);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refusals_AreRecordedPerSourceAndMinute()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await PostAsync(client);
        }

        await api.FlushSecurityRecordsAsync();

        var entries = (await api.AuditEntriesAsync(AuditActions.RateLimited)).Where(entry => entry.ActorId == source.Id.ToString()).ToList();
        entries.Sum(entry => entry.OccurrenceCount).ShouldBe(3);
        entries.ShouldAllBe(entry =>
            entry.ActorType == ActorType.Source
            && entry.ActorDisplay == source.Name
            && entry.Category == AuditCategory.Security
            && entry.Outcome == AuditOutcome.Denied
            && entry.TargetType == AuditTargets.Endpoint
            && entry.TargetId == "POST /api/v1/ingest/events"
            && entry.Note == "rate limit exceeded");
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client) =>
        client.PostAsync(IngestionTests.EventsPath, new StringContent(Body, Encoding.UTF8, "application/json"), Cancel);

    /// <summary>The API with an ingestion bucket of 2 requests that refills one request per hour.</summary>
    public sealed class TightRateLimitFixture(PostgresServerFixture server) : ApiFixture(server)
    {
        protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
        {
            ["RateLimits:Ingestion:TokenLimit"] = "2",
            ["RateLimits:Ingestion:TokensPerPeriod"] = "1",
            ["RateLimits:Ingestion:ReplenishmentPeriod"] = "01:00:00",
        };
    }
}
