using Npgsql;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Testing.Database;

/// <summary>
/// A database owned by one test class or test. Disposing it drops the database. It can be reached as the schema owner
/// (DDL, migrations, setting up rows the application may not write) or as the least-privilege application role, which
/// is how the API connects (D-030).
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly PostgresServerFixture _server;

    internal TestDatabase(PostgresServerFixture server, string name)
    {
        _server = server;
        Name = name;
        OwnerConnectionString = server.ConnectionStringFor(name);
        ApplicationConnectionString = server.ApplicationConnectionStringFor(name);
    }

    public string Name { get; }

    /// <summary>As the schema owner (the container's superuser), like <c>ConnectionStrings:PlatformMigrations</c>.</summary>
    public string OwnerConnectionString { get; }

    /// <summary>As the application role, like <c>ConnectionStrings:Platform</c>.</summary>
    public string ApplicationConnectionString { get; }

    public PlatformDbContext CreateOwnerDbContext() => PostgresServerFixture.CreateDbContext(OwnerConnectionString);

    public PlatformDbContext CreateApplicationDbContext() => PostgresServerFixture.CreateDbContext(ApplicationConnectionString);

    public async ValueTask DisposeAsync()
    {
        foreach (var connectionString in new[] { OwnerConnectionString, ApplicationConnectionString })
        {
            await using var connection = new NpgsqlConnection(connectionString);
            NpgsqlConnection.ClearPool(connection);
        }

        await _server.DropDatabaseAsync(Name);
    }
}
