using ObservabilityPlatform.Api.Cors;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Health;
using ObservabilityPlatform.Api.Middleware;
using ObservabilityPlatform.Api.OpenApi;
using ObservabilityPlatform.Api.RateLimiting;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Api.Telemetry;
using ObservabilityPlatform.Infrastructure;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>Composition root of the API host. Every setting is read through options so tests can override it.</summary>
public static class PlatformApiExtensions
{
    public static WebApplicationBuilder AddPlatformApi(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.AddPlatformLogging(builder.Environment);
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        builder.Services.AddPlatformReverseProxy(builder.Configuration);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.ConfigureHttpJsonOptions(options => JsonConventions.Apply(options.SerializerOptions));
        builder.Services.AddPlatformErrorHandling();
        builder.Services.AddPlatformCors(builder.Configuration);
        builder.Services.AddPlatformOpenApi(builder.Configuration);
        builder.Services.AddPlatformTelemetry(builder.Configuration);
        builder.Services.AddPlatformInfrastructure(builder.Configuration);
        builder.Services.AddPlatformApplication(builder.Configuration);
        builder.Services.AddPlatformSecurity(builder.Configuration);
        builder.Services.AddPlatformRequestLimits(builder.Configuration);
        builder.Services.AddPlatformRateLimiting(builder.Configuration);
        return builder;
    }

    public static WebApplication UsePlatformApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // First of all, who and how is the client really? Every later step (logs, audit, HSTS) uses this answer.
        app.UsePlatformReverseProxy();

        // Outermost first: every response (including errors) gets a correlation ID and security headers.
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseCors();

        // Oversized bodies are refused before authentication; rate limits apply to authenticated callers only.
        app.UseMiddleware<RequestBodyLimitMiddleware>();
        app.UseRequestTimeouts();
        app.UsePlatformSecurity();
        app.UseRateLimiter();

        app.MapPlatformHealthChecks();
        app.MapPlatformOpenApi();
        app.MapPlatformEndpoints();
        return app;
    }
}
