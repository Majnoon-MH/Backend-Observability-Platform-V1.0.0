using Microsoft.AspNetCore.Http;
using ObservabilityPlatform.Api.Middleware;

namespace ObservabilityPlatform.UnitTests.Api.Middleware;

public sealed class SecurityHeadersTests
{
    [Fact]
    public void Apply_ApiResponse_SetsAllHeaders()
    {
        IHeaderDictionary headers = new HeaderDictionary();

        SecurityHeaders.Apply(headers, isDocumentation: false);

        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        headers.XFrameOptions.ToString().ShouldBe("DENY");
        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers["Cross-Origin-Resource-Policy"].ToString().ShouldBe("same-origin");
        headers.ContainsKey("Strict-Transport-Security").ShouldBeFalse();
        headers.ContentSecurityPolicy.ToString().ShouldBe(SecurityHeaders.ApiContentSecurityPolicy);
        headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    public void Apply_DocumentationResponse_LeavesScriptsAndCachingAllowed()
    {
        IHeaderDictionary headers = new HeaderDictionary();

        SecurityHeaders.Apply(headers, isDocumentation: true);

        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        headers.XFrameOptions.ToString().ShouldBe("DENY");
        headers.ContainsKey("Content-Security-Policy").ShouldBeFalse();
        headers.ContainsKey("Cache-Control").ShouldBeFalse();
    }

    [Fact]
    public void Apply_WhenHttpsIsRequired_TellsBrowsersForAYear()
    {
        IHeaderDictionary headers = new HeaderDictionary();

        SecurityHeaders.Apply(headers, isDocumentation: false, requireHttps: true);

        headers.StrictTransportSecurity.ToString().ShouldBe("max-age=31536000");
    }

    [Theory]
    [InlineData("https", "observability.example", true)]
    [InlineData("https", "observability.example:8443", true)]
    [InlineData("https", "10.1.2.3", true)]
    [InlineData("http", "observability.example", false)]
    [InlineData("https", "localhost", false)]
    [InlineData("https", "LOCALHOST:5080", false)]
    [InlineData("https", "127.0.0.1:5080", false)]
    [InlineData("https", "[::1]:5080", false)]
    public void HttpsIsRequired_OnlyForAnHttpsRequestToARealHost(string scheme, string host, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);

        SecurityHeaders.ShouldRequireHttps(context.Request).ShouldBe(expected);
        Should.Throw<ArgumentNullException>(() => SecurityHeaders.ShouldRequireHttps(null!));
    }

    [Theory]
    [InlineData("/scalar", true)]
    [InlineData("/scalar/v1", true)]
    [InlineData("/SCALAR", true)]
    [InlineData("/openapi/v1.json", true)]
    [InlineData("/scalarx", false)]
    [InlineData("/api/v1/events", false)]
    [InlineData("/health/live", false)]
    [InlineData("/", false)]
    public void IsDocumentationPath_RecognizesDocumentationRoutes(string path, bool expected) =>
        SecurityHeaders.IsDocumentationPath(new PathString(path)).ShouldBe(expected);
}
