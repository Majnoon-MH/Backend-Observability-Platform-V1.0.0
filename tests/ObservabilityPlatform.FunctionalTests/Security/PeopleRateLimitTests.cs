using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Api.RateLimiting;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>
/// Per-person rate limiting (spec S6, D-063), with a bucket of 3 requests that refills one per hour. One bucket covers
/// every endpoint and token of a person; other people keep theirs, and refused requests take nothing from it.
/// </summary>
public sealed class PeopleRateLimitTests(PeopleRateLimitTests.TightRateLimitFixture api) : IClassFixture<PeopleRateLimitTests.TightRateLimitFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APersonOverTheirRate_Gets429_OnEveryEndpointAndToken_WhileOthersContinue()
    {
        var busy = TestUsers.NewPerson("Busy Person");
        using var firstTab = api.CreateClientFor(busy);
        using var secondTab = api.CreateClientFor(busy, mfa: true);
        using var other = api.CreateClientFor(TestUsers.NewPerson("Quiet Person"));

        using var first = await firstTab.GetAsync(TestUsers.MePath, Cancel);
        using var second = await firstTab.GetAsync("/api/v1/me/sources", Cancel);
        using var third = await secondTab.GetAsync(TestUsers.MePath, Cancel);
        using var fourth = await secondTab.GetAsync(TestUsers.MePath, Cancel);
        using var othersFirst = await other.GetAsync(TestUsers.MePath, Cancel);

        new[] { first, second, third, othersFirst }.ShouldAllBe(response => response.StatusCode == HttpStatusCode.OK);
        var problem = await fourth.ShouldBeProblemAsync(429, "rate-limited");
        fourth.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromHours(1));
        problem.GetProperty("detail").GetString().ShouldBe("You sent too many requests. Retry after 3600 seconds.");
    }

    [Fact]
    public async Task ForbiddenRequests_TakeNoTokens()
    {
        using var client = api.CreateClientFor(TestUsers.NewPerson("Curious Person"));
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var refused = await client.GetAsync(EventSetup.EventsPath, Cancel);
            await refused.ShouldBeProblemAsync(403, "forbidden");
        }

        using var allowed = await client.GetAsync(TestUsers.MePath, Cancel);

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refusals_AreRecordedForThePerson()
    {
        var person = TestUsers.NewPerson("Hasty Person");
        var id = await TestUsers.IdOfAsync(api, person);
        using var client = api.CreateClientFor(person);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await client.GetAsync(TestUsers.MePath, Cancel);
        }

        await api.FlushSecurityRecordsAsync();

        var entries = (await api.AuditEntriesAsync(AuditActions.RateLimited)).Where(entry => entry.ActorId == id.ToString()).ToList();
        entries.Sum(entry => entry.OccurrenceCount).ShouldBe(3);
        entries.ShouldAllBe(entry =>
            entry.ActorType == ActorType.User
            && entry.ActorDisplay == "Hasty Person"
            && entry.Outcome == AuditOutcome.Denied
            && entry.TargetId == "GET /api/v1/me"
            && entry.Note == "rate limit exceeded");
    }

    /// <summary>Deny by default for limits too: an endpoint that needs a caller must limit how often they call.</summary>
    [Fact]
    public void EveryEndpointThatNeedsACaller_HasARateLimit()
    {
        var endpoints = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .ToList();

        endpoints.Count.ShouldBeGreaterThan(20);
        foreach (var endpoint in endpoints)
        {
            var expected = endpoint.RoutePattern.RawText == EventSetup.IngestPath ? RateLimitingSetup.IngestionPolicy : RateLimitingSetup.PeoplePolicy;
            endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull(endpoint.DisplayName).PolicyName.ShouldBe(expected, endpoint.DisplayName);
        }
    }

    /// <summary>The API with a bucket of 3 requests per person that refills one request per hour.</summary>
    public sealed class TightRateLimitFixture(PostgresServerFixture server) : ApiFixture(server)
    {
        protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
        {
            ["RateLimits:People:TokenLimit"] = "3",
            ["RateLimits:People:TokensPerPeriod"] = "1",
            ["RateLimits:People:ReplenishmentPeriod"] = "01:00:00",
        };
    }
}
