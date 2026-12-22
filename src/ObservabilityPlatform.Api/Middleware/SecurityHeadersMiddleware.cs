namespace ObservabilityPlatform.Api.Middleware;

/// <summary>Adds <see cref="SecurityHeaders"/> just before the response starts, so error responses get them too.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var isDocumentation = SecurityHeaders.IsDocumentationPath(context.Request.Path);
        context.Response.OnStarting(
            static state =>
            {
                var (httpContext, documentation) = ((HttpContext, bool))state;
                SecurityHeaders.Apply(httpContext.Response.Headers, documentation, SecurityHeaders.ShouldRequireHttps(httpContext.Request));
                return Task.CompletedTask;
            },
            (context, isDocumentation));

        return next(context);
    }
}
