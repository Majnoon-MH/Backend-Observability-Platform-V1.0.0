using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace ObservabilityPlatform.Testing.Database;

/// <summary>
/// One PostgreSQL container per test assembly (register it with <c>[assembly: AssemblyFixture]</c>).
/// Migrations run once into a template database; every test class then gets its own clone through
/// <see cref="CreateDatabaseAsync"/>, so test classes can run in parallel (TESTING.md section 2.1).
/// Two roles, as in production (D-030): the container's superuser owns the schema and applies migrations, and the
/// least-privilege application role <see cref="DatabaseRoles.Application"/> is what the API connects as.
/// </summary>
public sealed class PostgresServerFixture : IAsyncLifetime
{
    /// <summary>Same major version as production (D-008).</summary>
    public const string Image = "postgres:18-alpine";

    public const string TemplateDatabaseName = "observability_template";

    /// <summary>Password of the application role inside the throwaway test container. Not a real credential.</summary>
    public const string ApplicationRolePassword = "integration-only-app-password";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    // CREATE DATABASE ... TEMPLATE fails while another clone is being created from the same template.
    private readonly SemaphoreSlim _cloneLock = new(1, 1);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        // Roles are cluster-wide, and the initial migration grants to this one, so it must exist first.
        await ExecuteOnServerAsync($"CREATE ROLE {DatabaseRoles.Application} LOGIN PASSWORD '{ApplicationRolePassword}'");
        await ExecuteOnServerAsync($"CREATE DATABASE \"{TemplateDatabaseName}\"");

        // No pooling: a pooled idle connection to the template would block every clone.
        await using (var context = CreateDbContext(ConnectionStringFor(TemplateDatabaseName, pooling: false)))
        {
            await context.Database.MigrateAsync();
        }

        await ExecuteOnServerAsync($"ALTER DATABASE \"{TemplateDatabaseName}\" WITH IS_TEMPLATE true ALLOW_CONNECTIONS false");
    }

    /// <summary>Creates a new, migrated database cloned from the template. Dispose it to drop it.</summary>
    public async Task<TestDatabase> CreateDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var name = NewDatabaseName();

        await _cloneLock.WaitAsync(cancellationToken);
        try
        {
            await ExecuteOnServerAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{TemplateDatabaseName}\"", cancellationToken);
        }
        finally
        {
            _cloneLock.Release();
        }

        return new TestDatabase(this, name);
    }

    /// <summary>Creates an empty database (no migrations applied), for migration tests. Dispose it to drop it.</summary>
    public async Task<TestDatabase> CreateEmptyDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var name = NewDatabaseName();
        await ExecuteOnServerAsync($"CREATE DATABASE \"{name}\"", cancellationToken);
        return new TestDatabase(this, name);
    }

    /// <summary>
    /// How long opening a connection may take. Npgsql's default (15 s) was too short while other work saturated the
    /// shared 2-CPU Docker VM (IS-025, IS-031); a slow open is not what these tests check.
    /// </summary>
    public const int ConnectTimeoutSeconds = 60;

    /// <summary>
    /// Connection string for any database on this server, as the container's superuser: the schema owner, which
    /// applies migrations (<c>ConnectionStrings:PlatformMigrations</c>).
    /// </summary>
    public string ConnectionStringFor(string database, bool pooling = true) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Pooling = pooling,
            Timeout = ConnectTimeoutSeconds,
        }.ConnectionString;

    /// <summary>
    /// Connection string for any database on this server, as the least-privilege application role
    /// (<c>ConnectionStrings:Platform</c>).
    /// </summary>
    public string ApplicationConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Username = DatabaseRoles.Application,
            Password = ApplicationRolePassword,
            Timeout = ConnectTimeoutSeconds,
        }.ConnectionString;

    public static PlatformDbContext CreateDbContext(string connectionString) => PlatformDbContextFactory.Create(connectionString);

    internal Task DropDatabaseAsync(string name) =>
        ExecuteOnServerAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        _cloneLock.Dispose();
    }

    private static string NewDatabaseName() => "test_" + Guid.NewGuid().ToString("N");

    private async Task ExecuteOnServerAsync(string sql, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(ConnectionStringFor("postgres", pooling: false));
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
