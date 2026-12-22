using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ObservabilityPlatform.Infrastructure;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>Migrate-on-startup and the readiness check against a real server, with the production role split (D-030).</summary>
public sealed class DatabaseStartupTests(PostgresServerFixture server)
{
    [Fact]
    public async Task ApplyMigrationsOnStartup_EmptyDatabase_AppliesEveryMigrationAsTheOwner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(
            database.ApplicationConnectionString, database.OwnerConnectionString, applyMigrations: true);

        var applied = await provider.ApplyDatabaseMigrationsIfEnabledAsync(cancellationToken);

        applied.ShouldBeTrue();
        await using var context = database.CreateApplicationDbContext();
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken))
            .ShouldBe(context.Database.GetMigrations());
        (await WaitForNoOwnerSessionAsync(database, cancellationToken)).ShouldBe(0, "the owner's migration connection must not stay open");
    }

    [Fact]
    public async Task ApplyMigrationsOnStartup_WithOnlyTheApplicationRole_FailsBecauseItCannotCreateTables()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(database.ApplicationConnectionString, migrationsConnectionString: null, applyMigrations: true);

        var exception = await Should.ThrowAsync<Npgsql.PostgresException>(
            () => provider.ApplyDatabaseMigrationsIfEnabledAsync(cancellationToken));

        exception.SqlState.ShouldBe(Npgsql.PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task ApplyMigrationsOnStartup_Disabled_DoesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(
            database.ApplicationConnectionString, database.OwnerConnectionString, applyMigrations: false);

        var applied = await provider.ApplyDatabaseMigrationsIfEnabledAsync(cancellationToken);

        applied.ShouldBeFalse();
        await using var context = database.CreateOwnerDbContext();
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadinessCheck_MigratedDatabaseAsTheApplicationRole_IsHealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(database.ApplicationConnectionString, migrationsConnectionString: null, applyMigrations: false);

        var report = await CheckReadinessAsync(provider, cancellationToken);

        report.Status.ShouldBe(HealthStatus.Healthy);
        report.Entries.Keys.ShouldBe([DatabaseReadinessCheck.Name]);
    }

    [Fact]
    public async Task ReadinessCheck_PendingMigrations_IsUnhealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var provider = BuildProvider(database.ApplicationConnectionString, migrationsConnectionString: null, applyMigrations: false);

        var report = await CheckReadinessAsync(provider, cancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
        report.Entries[DatabaseReadinessCheck.Name].Description.ShouldBe("The database schema is not up to date.");
    }

    [Fact]
    public async Task ReadinessCheck_MissingDatabase_IsUnhealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var provider = BuildProvider(
            server.ApplicationConnectionStringFor("database_that_does_not_exist"), migrationsConnectionString: null, applyMigrations: false);

        var report = await CheckReadinessAsync(provider, cancellationToken);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    /// <summary>Owner sessions left on the database; a closed connection can take a moment to leave the server's view.</summary>
    private static async Task<int> WaitForNoOwnerSessionAsync(TestDatabase database, CancellationToken cancellationToken)
    {
        var owner = new Npgsql.NpgsqlConnectionStringBuilder(database.OwnerConnectionString).Username;
        var sql = $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND usename = '{owner}' AND pid <> pg_backend_pid()";
        var sessions = int.MaxValue;
        for (var attempt = 0; attempt < 50 && sessions > 0; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(100, cancellationToken);
            }

            sessions = int.Parse((await Support.Sql.QueryAsync(database.ApplicationConnectionString, sql, cancellationToken)).Single(), System.Globalization.CultureInfo.InvariantCulture);
        }

        return sessions;
    }

    private static Task<HealthReport> CheckReadinessAsync(ServiceProvider provider, CancellationToken cancellationToken) =>
        provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Tags.Contains(HealthCheckTags.Ready), cancellationToken);

    private static ServiceProvider BuildProvider(string connectionString, string? migrationsConnectionString, bool applyMigrations)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = connectionString,
                ["ConnectionStrings:PlatformMigrations"] = migrationsConnectionString,
                ["Database:ApplyMigrationsOnStartup"] = applyMigrations ? "true" : "false",
                ["Database:RequireTls"] = "false",
            })
            .Build();

        return new ServiceCollection().AddLogging().AddPlatformInfrastructure(configuration).BuildServiceProvider();
    }
}
