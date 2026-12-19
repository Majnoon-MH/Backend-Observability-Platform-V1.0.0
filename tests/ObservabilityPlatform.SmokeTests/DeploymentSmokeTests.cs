using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ObservabilityPlatform.SmokeTests;

/// <summary>
/// Safe to run against production: read-only, no credentials. The "protected endpoint returns 401" check arrives
/// with authentication (Step 3) and the ingest round trip with ingestion (Step 4).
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
