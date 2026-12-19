using ObservabilityPlatform.Api.Administration;
using ObservabilityPlatform.Api.Identity;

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
        return app;
    }
}
