using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ObservabilityPlatform.Api.Telemetry;

/// <summary>
/// OpenTelemetry traces and metrics for the platform itself (D-022). Export is optional: set the standard
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> setting to send data to an OTLP collector.
/// </summary>
internal static class TelemetrySetup
{
    public const string ServiceName = "observability-platform-api";
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public static IServiceCollection AddPlatformTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options => options.Filter = static context => !IsHealthRequest(context.Request.Path))
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation());

        if (IsOtlpExportEnabled(configuration))
        {
            telemetry.UseOtlpExporter();
        }

        return services;
    }

    internal static bool IsOtlpExportEnabled(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]);

    internal static bool IsHealthRequest(PathString path) =>
        path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
}
