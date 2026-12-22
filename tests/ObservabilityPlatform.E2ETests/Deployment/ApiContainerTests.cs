using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Deployment;

/// <summary>The production image starts, migrates its database and serves with production defaults.</summary>
public sealed class ApiContainerTests(E2EEnvironment environment)
{
    [Fact]
    public async Task Image_StartsAndBecomesReady()
    {
        using var client = environment.ApiClient();

        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task ProductionDefaults_HideTheApiDocumentation()
    {
        using var client = environment.ApiClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("code").GetString().ShouldBe("not-found");
    }

    [Fact]
    public async Task Responses_CarrySecurityHeadersAndACorrelationId()
    {
        using var client = environment.ApiClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Cross-Origin-Resource-Policy").ShouldBe(["same-origin"]);
        response.Headers.Contains("Server").ShouldBeFalse("nobody needs to know which server answers");
        response.Headers.GetValues("X-Correlation-ID").ShouldHaveSingleItem().ShouldNotBeNullOrWhiteSpace();
    }
}
