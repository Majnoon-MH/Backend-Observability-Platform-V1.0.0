using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>
/// Class fixture: the API with default test settings and its own cloned database, connected as the least-privilege
/// application role like production (D-030).
/// </summary>
public sealed class ApiFixture(PostgresServerFixture server) : IAsyncLifetime
{
    /// <summary>The allowlisted browser origin used by the default fixture.</summary>
    public const string AllowedOrigin = "http://localhost:5173";

    private TestDatabase? _database;
    private FunctionalApiFactory? _factory;

    public PostgresServerFixture Server { get; } = server;

    public FunctionalApiFactory Factory =>
        _factory ?? throw new InvalidOperationException("The factory is created in InitializeAsync.");

    public HttpClient CreateClient() => Factory.CreateClient();

    public async ValueTask InitializeAsync()
    {
        _database = await Server.CreateDatabaseAsync();
        _factory = new FunctionalApiFactory(
            _database.ApplicationConnectionString,
            new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = AllowedOrigin });
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}
