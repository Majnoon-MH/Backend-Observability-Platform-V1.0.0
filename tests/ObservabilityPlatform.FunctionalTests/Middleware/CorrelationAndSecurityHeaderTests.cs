using ObservabilityPlatform.FunctionalTests.Support;

namespace ObservabilityPlatform.FunctionalTests.Middleware;

public sealed class CorrelationAndSecurityHeaderTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string CorrelationHeader = "X-Correlation-ID";

    [Fact]
    public async Task ValidIncomingCorrelationId_IsEchoed()
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(CorrelationHeader, "client-req-42");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.GetValues(CorrelationHeader).ShouldBe(["client-req-42"]);
    }

    [Fact]
    public async Task InvalidIncomingCorrelationId_IsReplaced()
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.TryAddWithoutValidation(CorrelationHeader, "not valid; <script>");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var correlationId = response.Headers.GetValues(CorrelationHeader).ShouldHaveSingleItem();
        correlationId.ShouldNotContain("script");
        correlationId.ShouldMatch("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task NoIncomingCorrelationId_OneIsGenerated()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        response.Headers.GetValues(CorrelationHeader).ShouldHaveSingleItem().ShouldMatch("^[0-9a-f]{32}$");
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/api/v1/does-not-exist")]
    [InlineData(FunctionalApiFactory.ThrowPath)]
    public async Task EveryResponse_CarriesTheSecurityHeaders(string path)
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        response.Headers.GetValues("Cross-Origin-Resource-Policy").ShouldBe(["same-origin"]);
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; frame-ancestors 'none'"]);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.Contains(CorrelationHeader).ShouldBeTrue();
    }
}
