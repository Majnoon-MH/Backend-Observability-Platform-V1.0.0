using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ObservabilityPlatform.SmokeTests;

/// <summary>
/// Safe to run against production: read-only and without credentials, except the ingestion round trip, which runs only
/// when <c>SMOKE_INGEST_KEY</c> names a key of a source set aside for smoke tests, in environment <c>smoke</c>, and the
/// read-back, which also needs <c>SMOKE_ACCESS_TOKEN</c> of a smoke user who may read that source (docs/OPERATIONS.md).
/// </summary>
public sealed class DeploymentSmokeTests
{
    [Fact]
    public async Task Health_LiveAndReady_Return200()
    {
        using var client = SmokeTarget.CreateClient();

        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/events")]
    public async Task AProtectedEndpoint_WithoutCredentials_Returns401WithABearerChallenge(string path)
    {
        using var client = SmokeTarget.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("code").GetString().ShouldBe("unauthorized");
    }

    [Fact]
    public async Task Ingestion_WithoutAKey_Returns401WithAnApiKeyChallenge()
    {
        using var client = SmokeTarget.CreateClient();

        using var response = await client.PostAsync(
            new Uri(SmokeTarget.EventsPath, UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey");
    }

    [Fact]
    public async Task Ingestion_StoresAnEventOnce_WhenASmokeKeyIsConfigured()
    {
        using var client = SmokeTarget.CreateIngestionClient();
        var occurredAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var body = $$"""{ "events": [ { "eventId": "smoke-{{Guid.NewGuid():N}}", "occurredAt": "{{occurredAt}}", "severity": "Information", "environment": "smoke", "message": "Smoke test" } ] }""";

        using var first = await client.PostAsync(
            new Uri(SmokeTarget.EventsPath, UriKind.Relative), new StringContent(body, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        using var again = await client.PostAsync(
            new Uri(SmokeTarget.EventsPath, UriKind.Relative), new StringContent(body, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("results")[0]
            .GetProperty("status").GetString().ShouldBe("Accepted");
        (await again.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("results")[0]
            .GetProperty("status").GetString().ShouldBe("Duplicate");
    }

    [Fact]
    public async Task AReportedEvent_IsFoundBySearch_AndOpens_WhenASmokeUserIsConfigured()
    {
        using var person = SmokeTarget.CreatePersonClient();
        using var source = SmokeTarget.CreateIngestionClient();
        var eventId = $"smoke-read-{Guid.NewGuid():N}";
        var correlationId = $"smoke-{Guid.NewGuid():N}";
        var occurredAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var body = $$"""{ "events": [ { "eventId": "{{eventId}}", "occurredAt": "{{occurredAt}}", "severity": "Information", "environment": "smoke", "correlationId": "{{correlationId}}", "message": "Smoke read-back" } ] }""";

        using var reported = await source.PostAsync(
            new Uri(SmokeTarget.EventsPath, UriKind.Relative), new StringContent(body, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        using var found = await person.GetAsync(new Uri($"/api/v1/events?correlationId={correlationId}", UriKind.Relative), TestContext.Current.CancellationToken);

        reported.StatusCode.ShouldBe(HttpStatusCode.OK);
        found.StatusCode.ShouldBe(HttpStatusCode.OK);
        var item = (await found.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("items")
            .EnumerateArray().ShouldHaveSingleItem();
        item.GetProperty("eventId").GetString().ShouldBe(eventId);
        item.GetProperty("environment").GetString().ShouldBe("smoke");

        using var opened = await person.GetAsync(
            new Uri($"/api/v1/events/{item.GetProperty("id").GetGuid()}", UriKind.Relative), TestContext.Current.CancellationToken);
        opened.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await opened.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("message").GetString()
            .ShouldBe("Smoke read-back");
    }

    [Fact]
    public async Task UnknownRoute_ReturnsTheErrorContractWithSecurityHeaders()
    {
        using var client = SmokeTarget.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/smoke-unknown-route", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("code").GetString().ShouldBe("not-found");
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
    }
}
