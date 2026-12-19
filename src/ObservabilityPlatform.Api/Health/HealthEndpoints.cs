using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using ObservabilityPlatform.Infrastructure;

namespace ObservabilityPlatform.Api.Health;

/// <summary>Anonymous health endpoints that return only Healthy/Unhealthy, never details (ARCHITECTURE section 10).</summary>
internal static class HealthEndpoints
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    public static WebApplication MapPlatformHealthChecks(this WebApplication app)
    {
        // Liveness: the process answers. No dependency checks, so a database outage never restarts the API.
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = static _ => false })
            .AllowAnonymous();

        // Readiness: dependencies tagged "ready" (the database) must be reachable.
        app.MapHealthChecks(ReadyPath, new HealthCheckOptions { Predicate = static check => check.Tags.Contains(HealthCheckTags.Ready) })
            .AllowAnonymous();

        return app;
    }
}
