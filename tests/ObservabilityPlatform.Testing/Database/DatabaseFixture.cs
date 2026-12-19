using Xunit;

namespace ObservabilityPlatform.Testing.Database;

/// <summary>
/// Class fixture: one cloned database per test class (<c>IClassFixture&lt;DatabaseFixture&gt;</c>).
/// Requires <see cref="PostgresServerFixture"/> registered as an assembly fixture.
/// </summary>
public sealed class DatabaseFixture(PostgresServerFixture server) : IAsyncLifetime
{
    private TestDatabase? _database;

    public PostgresServerFixture Server { get; } = server;

    public TestDatabase Database =>
        _database ?? throw new InvalidOperationException("The database is created in InitializeAsync.");

    public async ValueTask InitializeAsync() => _database = await Server.CreateDatabaseAsync();

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}
