using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>
/// Class fixture: the API with default test settings and its own cloned database, connected as the least-privilege
/// application role like production (D-030). A derived fixture adds settings for classes that need other limits.
/// </summary>
public class ApiFixture(PostgresServerFixture server) : IAsyncLifetime
{
    /// <summary>The allowlisted browser origin used by the default fixture.</summary>
    public const string AllowedOrigin = "http://localhost:5173";

    private TestDatabase? _database;
    private FunctionalApiFactory? _factory;

    public PostgresServerFixture Server { get; } = server;

    public FunctionalApiFactory Factory =>
        _factory ?? throw new InvalidOperationException("The factory is created in InitializeAsync.");

    /// <summary>The class's own database, for arranging data and checking what the API stored.</summary>
    public TestDatabase Database =>
        _database ?? throw new InvalidOperationException("The database is created in InitializeAsync.");

    public HttpClient CreateClient() => Factory.CreateClient();

    public HttpClient CreateClientFor(TestPersona persona, bool mfa = false) => Factory.CreateClientFor(persona, mfa);

    /// <summary>Writes the security events and key usage collected in memory, as the background service would.</summary>
    public Task FlushSecurityRecordsAsync() =>
        Factory.Services.GetRequiredService<BackgroundAuditFlusher>().FlushAsync(includeCurrentMinute: true, TestContext.Current.CancellationToken);

    public async ValueTask InitializeAsync()
    {
        _database = await Server.CreateDatabaseAsync();
        var settings = new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = AllowedOrigin };
        foreach (var (key, value) in ExtraSettings)
        {
            settings[key] = value;
        }

        _factory = new FunctionalApiFactory(_database.ApplicationConnectionString, settings);
    }

    /// <summary>Settings on top of the defaults, for a derived fixture.</summary>
    protected virtual IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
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
