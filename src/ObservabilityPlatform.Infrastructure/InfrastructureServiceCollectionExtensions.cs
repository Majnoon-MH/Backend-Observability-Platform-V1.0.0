using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Infrastructure.Administration;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Events;
using ObservabilityPlatform.Infrastructure.Identity;
using ObservabilityPlatform.Infrastructure.Incidents;
using ObservabilityPlatform.Infrastructure.Ingestion;
using ObservabilityPlatform.Infrastructure.Metrics;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Registers persistence (EF Core + Npgsql), its options and readiness check, the adapters of the Application ports,
    /// and the background flush of security events and key usage. The host registers <see cref="IRequestContext"/>;
    /// without one, audit entries get no correlation ID or client IP.
    /// </summary>
    public static IServiceCollection AddPlatformInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Configure(options =>
            {
                options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName) ?? string.Empty;
                options.MigrationsConnectionString = configuration.GetConnectionString(DatabaseOptions.MigrationsConnectionStringName);
            })
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"ConnectionStrings:{DatabaseOptions.ConnectionStringName} is required.")
            .ValidateOnStart();

        services.AddDbContext<PlatformDbContext>((provider, builder) =>
            PlatformDbContextFactory.Configure(builder, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));

        services.AddHealthChecks()
            .AddCheck<DatabaseReadinessCheck>(DatabaseReadinessCheck.Name, tags: [HealthCheckTags.Ready]);

        services.TryAddSingleton<IRequestContext>(NoRequestContext.Instance);
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IAuditTrail, AuditTrail>();
        services.AddScoped<IPlatformUserRepository, PlatformUserRepository>();
        services.AddScoped<ISourceRepository, SourceRepository>();
        services.AddScoped<ISourceQueries, SourceQueries>();
        services.AddScoped<ISourceCredentialStore, SourceCredentialStore>();
        services.AddScoped<IApiKeyUsageWriter, ApiKeyUsageWriter>();
        services.AddSingleton<TransientFailureRetry>();
        services.AddScoped<IEventStore, EventStore>();
        services.AddScoped<ISourceDirectory, SourceDirectory>();
        services.AddScoped<IEventQueries, EventQueries>();
        services.AddScoped<IIncidentQueries, IncidentQueries>();
        services.AddScoped<IIncidentRepository, IncidentRepository>();

        services.AddOptions<MetricsOptions>()
            .Bind(configuration.GetSection(MetricsOptions.SectionName))
            .Validate(options => options.IsValid, $"{MetricsOptions.SectionName}:CacheSeconds must be between 1 and {MetricsOptions.MaxCacheSeconds}.")
            .ValidateOnStart();
        services.AddHybridCache();
        services.AddScoped<IMetricsQueries, MetricsQueries>();
        services.AddScoped<IUserQueries, UserQueries>();
        services.AddScoped<IAuditQueries, AuditQueries>();
        services.AddSingleton<BackgroundAuditFlusher>();
        services.AddHostedService<BackgroundAuditFlushService>();

        return services;
    }
}
