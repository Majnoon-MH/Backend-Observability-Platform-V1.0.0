using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using ObservabilityPlatform.Api.Middleware;

namespace ObservabilityPlatform.Api.Cors;

/// <summary>Builds the default CORS policy from <see cref="CorsSettings"/>; no origins means no policy at all.</summary>
public sealed class ConfigurePlatformCors(IOptions<CorsSettings> settings) : IConfigureOptions<CorsOptions>
{
    public void Configure(CorsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var origins = settings.Value.AllowedOrigins;
        if (origins.Count == 0)
        {
            return;
        }

        options.AddDefaultPolicy(policy => policy
            .WithOrigins([.. origins])
            .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete)
            .WithHeaders(HeaderNames.Authorization, HeaderNames.ContentType, CorrelationIds.HeaderName)
            .WithExposedHeaders(CorrelationIds.HeaderName, HeaderNames.RetryAfter)
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10)));
    }
}
