using System.Globalization;
using Npgsql;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>Runs the development seed script (properties/testing/seed/events.sql) the way properties/scripts/seed.ps1 does.</summary>
internal static class SeedScript
{
    public static string FilePath => RepositoryRoot.Combine("properties", "testing", "seed", "events.sql");

    /// <summary>The fixed IDs the script gives its three sources in a database that doesn't have them yet.</summary>
    public static IReadOnlyList<Guid> SourceIds { get; } =
    [
        Guid.Parse("0193f000-5eed-7000-8000-000000000001"),
        Guid.Parse("0193f000-5eed-7000-8000-000000000002"),
        Guid.Parse("0193f000-5eed-7000-8000-000000000003"),
    ];

    public static async Task RunAsync(string ownerConnectionString, int events, int days, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(cancellationToken);
        // Testcontainers turns this off. VACUUM then can't mark the new pages as visible, and index-only scans look expensive (IS-051).
        await ExecuteAsync(connection, "SET synchronous_commit = on", cancellationToken);
        await ExecuteAsync(connection, string.Create(CultureInfo.InvariantCulture, $"SET seed.events = '{events}'"), cancellationToken);
        await ExecuteAsync(connection, string.Create(CultureInfo.InvariantCulture, $"SET seed.days = '{days}'"), cancellationToken);
        await ExecuteAsync(connection, await File.ReadAllTextAsync(FilePath, cancellationToken), cancellationToken);
        await ExecuteAsync(connection, "VACUUM (ANALYZE) sources, events", cancellationToken);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
