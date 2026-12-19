using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Registers persistence (EF Core + Npgsql), its options and its readiness check.</summary>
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

        return services;
    }
}
