using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Cors;

namespace ObservabilityPlatform.UnitTests.Api.Cors;

public sealed class ConfigurePlatformCorsTests
{
    [Fact]
    public void Configure_NoOrigins_AddsNoPolicy()
    {
        var options = new CorsOptions();

        new ConfigurePlatformCors(Options.Create(new CorsSettings())).Configure(options);

        options.GetPolicy(options.DefaultPolicyName).ShouldBeNull();
    }

    [Fact]
    public void Configure_WithOrigins_AddsARestrictiveDefaultPolicy()
    {
        var settings = new CorsSettings();
        settings.AllowedOrigins.Add("http://localhost:5173");
        var options = new CorsOptions();

        new ConfigurePlatformCors(Options.Create(settings)).Configure(options);

        var policy = options.GetPolicy(options.DefaultPolicyName).ShouldNotBeNull();
        policy.Origins.ShouldBe(["http://localhost:5173"]);
        policy.AllowAnyOrigin.ShouldBeFalse();
        policy.SupportsCredentials.ShouldBeFalse();
        policy.Methods.ShouldBe(["GET", "POST", "PUT", "PATCH", "DELETE"], ignoreOrder: true);
        policy.Headers.ShouldBe(["Authorization", "Content-Type", "X-Correlation-ID"], ignoreOrder: true);
        policy.ExposedHeaders.ShouldBe(["X-Correlation-ID", "Retry-After"], ignoreOrder: true);
        policy.PreflightMaxAge.ShouldBe(TimeSpan.FromMinutes(10));
    }
}
