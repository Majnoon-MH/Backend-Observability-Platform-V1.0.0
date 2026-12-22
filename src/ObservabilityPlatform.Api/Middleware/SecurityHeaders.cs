using System.Net;

namespace ObservabilityPlatform.Api.Middleware;

/// <summary>Security headers for every response (ARCHITECTURE section 9.7, D-063).</summary>
internal static class SecurityHeaders
{
    public const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>One year. Subdomains are left to whoever owns the domain.</summary>
    public const string StrictTransportSecurity = "max-age=31536000";

    /// <summary>The interactive API documentation needs scripts and styles, so it gets no restrictive CSP.</summary>
    public static bool IsDocumentationPath(PathString path) =>
        path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether browsers should be told to use HTTPS only: the client's own connection was HTTPS (behind a proxy, as the
    /// trusted proxy says). Never for localhost, where it would also cover every other local application.
    /// </summary>
    public static bool ShouldRequireHttps(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var host = request.Host.Host;
        return request.IsHttps
            && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !(IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
    }

    public static void Apply(IHeaderDictionary headers, bool isDocumentation, bool requireHttps = false)
    {
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        if (requireHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }

        if (!isDocumentation)
        {
            headers.ContentSecurityPolicy = ApiContentSecurityPolicy;
            headers.CacheControl = "no-store";
        }
    }
}
