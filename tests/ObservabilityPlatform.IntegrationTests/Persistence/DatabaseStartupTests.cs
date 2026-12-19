using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ObservabilityPlatform.Infrastructure;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>Migrate-on-startup and the readiness check against a real server.</summary>
public sealed class DatabaseStartupTests(PostgresServerFixture server)
{
    [Fact]
    public async Task ApplyMigrationsOnStartup_EmptyDatabase_AppliesEveryMigration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(database.ConnectionString, applyMigrations: true);

        var applied = await provider.ApplyDatabaseMigrationsIfEnabledAsync(cancellationToken);

        applied.ShouldBeTrue();
        await using var context = database.CreateDbContext();
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken))
            .ShouldBe(context.Database.GetMigrations());
    }

    [Fact]
    public async Task ReadinessCheck_ReachableDatabase_IsHealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(database.ConnectionString, applyMigrations: false);

        var report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Tags.Contains(HealthCheckTags.Ready), cancellationToken);

        report.Status.ShouldBe(HealthStatus.Healthy);
        report.Entries.Keys.ShouldBe(["database"]);
    }

    [Fact]
    public async Task ReadinessCheck_MissingDatabase_IsUnhealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var provider = BuildProvider(server.ConnectionStringFor("database_that_does_not_exist"), applyMigrations: false);

        var report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Tags.Contains(HealthCheckTags.Ready), cancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    private static ServiceProvider BuildProvider(string connectionString, bool applyMigrations)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = connectionString,
                ["Database:ApplyMigrationsOnStartup"] = applyMigrations ? "true" : "false",
            })
            .Build();

        return new ServiceCollection().AddLogging().AddPlatformInfrastructure(configuration).BuildServiceProvider();
    }
}
