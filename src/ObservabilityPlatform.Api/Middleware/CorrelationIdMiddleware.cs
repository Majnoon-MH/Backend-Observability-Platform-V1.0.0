using System.Diagnostics;

namespace ObservabilityPlatform.Api.Middleware;

/// <summary>
/// Assigns every request a correlation ID, echoes it in the response header, tags the trace and adds it to the
/// logging scope. Registered first so that error responses carry it too.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var correlationId = CorrelationIds.Resolve(context.Request.Headers[CorrelationIds.HeaderName], Activity.Current);
        context.Items[CorrelationIds.HttpContextItemKey] = correlationId;
        Activity.Current?.SetTag("correlation.id", correlationId);

        context.Response.OnStarting(
            static state =>
            {
                var (httpContext, id) = ((HttpContext, string))state;
                httpContext.Response.Headers[CorrelationIds.HeaderName] = id;
                return Task.CompletedTask;
            },
            (context, correlationId));

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}
