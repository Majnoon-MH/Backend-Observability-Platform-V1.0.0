using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>Proves the test-database wiring: clones are migrated, reachable and isolated from each other.</summary>
public sealed class TemplateDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    [Fact]
    public async Task ClonedDatabase_IsReachableAndFullyMigrated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = fixture.Database.CreateApplicationDbContext();

        (await context.Database.CanConnectAsync(cancellationToken)).ShouldBeTrue();
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await TableExistsAsync(context, "__EFMigrationsHistory", cancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task ClonedDatabases_AreIsolatedFromEachOther()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var other = await fixture.Server.CreateDatabaseAsync(cancellationToken);
        await using var otherContext = other.CreateOwnerDbContext();
        await using var ownContext = fixture.Database.CreateOwnerDbContext();

        await otherContext.Database.ExecuteSqlRawAsync("CREATE TABLE isolation_probe (id int)", cancellationToken);

        (await TableExistsAsync(otherContext, "isolation_probe", cancellationToken)).ShouldBeTrue();
        (await TableExistsAsync(ownContext, "isolation_probe", cancellationToken)).ShouldBeFalse();
    }

    private static async Task<bool> TableExistsAsync(DbContext context, string table, CancellationToken cancellationToken) =>
        await context.Database
            .SqlQuery<bool>($"SELECT to_regclass({"\"" + table + "\""}) IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken);
}
