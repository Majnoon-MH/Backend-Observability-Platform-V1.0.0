using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.RateLimiting;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Api.Security;

/// <summary>
/// Two authentication schemes that are never interchangeable (D-001, D-012): people's policies use only
/// <c>Bearer</c>, the ingestion policy only <c>ApiKey</c>. There is no default scheme.
/// </summary>
internal static class SecuritySetup
{
    public static IServiceCollection AddPlatformSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuthenticationSettings>()
            .Bind(configuration.GetSection(AuthenticationSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthenticationSettings>, AuthenticationSettingsValidator>();

        services.AddHttpContextAccessor();
        services.Replace(ServiceDescriptor.Singleton<IRequestContext, HttpRequestContext>());
        services.AddSingleton<SecurityEventRecorder>();
        services.AddScoped<CurrentUser>();
        services.AddScoped<PlatformJwtBearerEvents>();

        services.AddAuthentication()
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, _ => { })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyDefaults.AuthenticationScheme, _ => { });
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthenticationSettings>>((options, settings) => ConfigureJwtBearer(options, settings.Value));

        services.AddScoped<IAuthorizationHandler, PlatformAccessHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, PlatformAuthorizationResultHandler>();
        var authorization = services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .AddRequirements(new DeclaredPolicyRequirement())
                .Build())
            .AddPolicy(PlatformPolicies.SignedIn, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformAccessRequirement(permission: null)))
            .AddPolicy(PlatformPolicies.SourceApiKey, policy => policy
                .AddAuthenticationSchemes(ApiKeyDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(PlatformClaimTypes.SourceId));
        foreach (var permission in PlatformPermissions.All.Where(permission => !PermissionCatalog.SourcePermissions.Contains(permission)))
        {
            authorization.AddPolicy(PlatformPolicies.ForPermission(permission), policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformAccessRequirement(permission)));
        }

        return services;
    }

    public static WebApplication UsePlatformSecurity(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }

    internal static void ConfigureJwtBearer(JwtBearerOptions options, AuthenticationSettings settings)
    {
        options.Authority = settings.Authority;
        if (settings.MetadataAddress is { } metadataAddress)
        {
            options.MetadataAddress = metadataAddress;
        }

        options.Audience = settings.Audience;
        options.RequireHttpsMetadata = settings.RequireHttpsMetadata;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.EventsType = typeof(PlatformJwtBearerEvents);
        options.TokenValidationParameters.ValidIssuer = settings.Authority;
        options.TokenValidationParameters.ValidAudience = settings.Audience;
        options.TokenValidationParameters.ClockSkew = settings.ClockSkew;
        options.TokenValidationParameters.RequireExpirationTime = true;
        options.TokenValidationParameters.RequireSignedTokens = true;
    }
}

/// <summary>Endpoint conventions: every endpoint states who may call it. Endpoints for people also get the per-person rate limit.</summary>
public static class EndpointAccess
{
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PlatformPolicies.ForPermission(permission)).RequireRateLimiting(RateLimitingSetup.PeoplePolicy);

    public static TBuilder RequireSignedInUser<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PlatformPolicies.SignedIn).RequireRateLimiting(RateLimitingSetup.PeoplePolicy);

    public static TBuilder RequireSourceApiKey<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PlatformPolicies.SourceApiKey);
}
