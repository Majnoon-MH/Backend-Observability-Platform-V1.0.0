using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Administration;
using ObservabilityPlatform.Api.Audit;
using ObservabilityPlatform.Api.Events;
using ObservabilityPlatform.Api.Identity;
using ObservabilityPlatform.Api.Incidents;
using ObservabilityPlatform.Api.Ingestion;
using ObservabilityPlatform.Api.Metrics;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>Every business endpoint lives under <c>/api/v1</c> (D-007).</summary>
public static class ApiRoutes
{
    public const string V1 = "/api/v1";

    public static WebApplication MapPlatformEndpoints(this WebApplication app)
    {
        var api = app.MapGroup(V1);
        api.MapIdentityEndpoints();
        api.MapSourceEndpoints();
        api.MapEventEndpoints();
        api.MapIncidentEndpoints();
        api.MapMetricsEndpoints();
        api.MapUserEndpoints();
        api.MapAuditEndpoints();
        api.MapIngestionEndpoints(app.Services.GetRequiredService<IOptions<RequestLimitSettings>>().Value);
        return app;
    }
}
