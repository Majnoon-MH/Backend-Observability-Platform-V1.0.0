using Microsoft.Extensions.Options;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Application.Audit;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Application.Ingestion.Sanitization;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Application.Security;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>Registers the use cases. Handlers are plain classes (no mediator, D-020); the collectors are singletons.</summary>
internal static class ApplicationServices
{
    public static IServiceCollection AddPlatformApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<BootstrapOptions>()
            .Bind(configuration.GetSection(BootstrapOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<BootstrapOptions>, BootstrapOptionsValidator>();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<BootstrapOptions>>().Value);

        services.AddSingleton<ApiKeyUsageTracker>();
        services.AddSingleton<SecurityEventAggregator>();
        services.AddScoped<SourceAuthenticator>();
        services.AddScoped<SignInHandler>();

        services.AddScoped<ListSourcesHandler>();
        services.AddScoped<GetSourceHandler>();
        services.AddScoped<RegisterSourceHandler>();
        services.AddScoped<ChangeSourceStatusHandler>();
        services.AddScoped<CreateSourceKeyHandler>();
        services.AddScoped<RevokeSourceKeyHandler>();

        services.AddOptions<IngestionOptions>()
            .Bind(configuration.GetSection(IngestionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<IngestionOptions>, IngestionOptionsValidator>();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<IngestionOptions>>().Value);
        services.AddSingleton<AttributeNamePolicy>();
        services.AddSingleton(SecretRedactor.Default);
        services.AddSingleton<EventPayloadReader>();
        services.AddScoped<IngestEventsHandler>();

        services.AddScoped<SourceFilter>();
        services.AddScoped<SearchEventsHandler>();
        services.AddScoped<GetEventDetailsHandler>();
        services.AddScoped<ListVisibleSourcesHandler>();
        services.AddScoped<SearchIncidentsHandler>();
        services.AddScoped<GetIncidentHandler>();
        services.AddScoped<ListIncidentEventsHandler>();
        services.AddScoped<GetIncidentHistoryHandler>();
        services.AddScoped<ChangeIncidentStatusHandler>();
        services.AddScoped<MetricsSummaryHandler>();
        services.AddScoped<ListUsersHandler>();
        services.AddScoped<GetUserHandler>();
        services.AddScoped<SetUserRolesHandler>();
        services.AddScoped<SetUserSourceAccessHandler>();
        services.AddScoped<ChangeUserStatusHandler>();
        services.AddScoped<SearchAuditHandler>();
        services.AddScoped<SecurityActivityHandler>();
        return services;
    }
}

/// <summary>Fails startup on a broken <c>Ingestion</c> section instead of accepting events with wrong limits.</summary>
public sealed class IngestionOptionsValidator : IValidateOptions<IngestionOptions>
{
    public ValidateOptionsResult Validate(string? name, IngestionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = options.Validate();
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>Fails startup on a broken <c>Bootstrap</c> section instead of failing at someone's first sign-in.</summary>
public sealed class BootstrapOptionsValidator : IValidateOptions<BootstrapOptions>
{
    public ValidateOptionsResult Validate(string? name, BootstrapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = options.Validate();
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
