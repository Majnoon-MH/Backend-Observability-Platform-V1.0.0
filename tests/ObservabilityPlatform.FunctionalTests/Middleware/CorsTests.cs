using System.Net;
using ObservabilityPlatform.FunctionalTests.Support;

namespace ObservabilityPlatform.FunctionalTests.Middleware;

/// <summary>Browsers may call the API only from the configured origins (<c>Cors:AllowedOrigins</c>).</summary>
public sealed class CorsTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Preflight_AllowedOrigin_IsAllowed()
    {
        using var client = api.CreateClient();

        using var response = await client.SendAsync(Preflight(ApiFixture.AllowedOrigin), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([ApiFixture.AllowedOrigin]);
        response.Headers.GetValues("Access-Control-Allow-Headers").ShouldHaveSingleItem().ShouldContain("Authorization", Case.Insensitive);
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Fact]
    public async Task Preflight_UnknownOrigin_GetsNoCorsHeaders()
    {
        using var client = api.CreateClient();

        using var response = await client.SendAsync(Preflight("https://evil.example"), TestContext.Current.CancellationToken);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Fact]
    public async Task Request_AllowedOrigin_ExposesTheCorrelationHeader()
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("Origin", ApiFixture.AllowedOrigin);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([ApiFixture.AllowedOrigin]);
        response.Headers.GetValues("Access-Control-Expose-Headers").ShouldHaveSingleItem().ShouldContain("X-Correlation-ID", Case.Insensitive);
    }

    [Fact]
    public async Task Startup_InvalidOrigin_FailsFast()
    {
        await using var factory = new FunctionalApiFactory(
            api.Server.ConnectionStringFor("postgres"),
            new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = "*" });

        var exception = Should.Throw<Exception>(() => factory.CreateClient());

        exception.ToString().ShouldContain("Cors:AllowedOrigins contains an invalid origin '*'");
    }

    private static HttpRequestMessage Preflight(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/health/live");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");
        return request;
    }
}
