using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ObservabilityPlatform.SmokeTests;

/// <summary>
/// Safe to run against production: read-only and without credentials, except the ingestion round trip, which runs only
/// when <c>SMOKE_INGEST_KEY</c> names a key of a source set aside for smoke tests, in environment <c>smoke</c> (docs/OPERATIONS.md).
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

    [Fact]
    public async Task AProtectedEndpoint_WithoutCredentials_Returns401WithABearerChallenge()
    {
        using var client = SmokeTarget.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), TestContext.Current.CancellationToken);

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
