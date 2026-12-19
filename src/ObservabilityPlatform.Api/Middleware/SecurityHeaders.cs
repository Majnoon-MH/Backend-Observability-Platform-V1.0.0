namespace ObservabilityPlatform.Api.Middleware;

/// <summary>Baseline security headers for every response (ARCHITECTURE section 9; hardened further in Step 9).</summary>
internal static class SecurityHeaders
{
    public const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>The interactive API documentation needs scripts and styles, so it gets no restrictive CSP.</summary>
    public static bool IsDocumentationPath(PathString path) =>
        path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase);

    public static void Apply(IHeaderDictionary headers, bool isDocumentation)
    {
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";

        if (!isDocumentation)
        {
            headers.ContentSecurityPolicy = ApiContentSecurityPolicy;
            headers.CacheControl = "no-store";
        }
    }
}
