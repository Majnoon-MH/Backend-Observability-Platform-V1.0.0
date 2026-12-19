using Npgsql;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Testing.Database;

/// <summary>A migrated database owned by one test class. Disposing it drops the database.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly PostgresServerFixture _server;

    internal TestDatabase(PostgresServerFixture server, string name, string connectionString)
    {
        _server = server;
        Name = name;
        ConnectionString = connectionString;
    }

    public string Name { get; }

    public string ConnectionString { get; }

    public PlatformDbContext CreateDbContext() => PostgresServerFixture.CreateDbContext(ConnectionString);

    public async ValueTask DisposeAsync()
    {
        await using (var connection = new NpgsqlConnection(ConnectionString))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        await _server.DropDatabaseAsync(Name);
    }
}
