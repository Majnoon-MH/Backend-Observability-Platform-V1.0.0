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
