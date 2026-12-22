using Npgsql;

namespace ObservabilityPlatform.Testing.Database;

/// <summary>
/// Runs the real <c>properties/scripts/retention-cleanup.sql</c>, filled in the way its instructions say, so the
/// documented procedure is what the tests prove (D-062).
/// </summary>
public static class RetentionCleanupScript
{
    private const string BlankApproval = "SELECT ''  ";
    private const string HoldExample = "-- INSERT INTO retention_holds VALUES ('00000000-0000-0000-0000-000000000000', 'Case 2027-014');";
    private const string Rehearsal = "ROLLBACK;";

    /// <summary>The script's text, as an operator finds it.</summary>
    public static string Text => File.ReadAllText(RepositoryRoot.Combine("properties", "scripts", "retention-cleanup.sql"));

    /// <summary>Runs the script and returns the numbers it shows. Only with <paramref name="commit"/> does anything change.</summary>
    public static async Task<IReadOnlyDictionary<string, long>> RunAsync(
        string connectionString, bool commit, string approvedBy, IEnumerable<Guid> holds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approvedBy);
        ArgumentNullException.ThrowIfNull(holds);
        var script = Fill(Text, BlankApproval, $"SELECT '{approvedBy}'  ");
        script = Fill(script, HoldExample, string.Concat(holds.Select(id => $"INSERT INTO retention_holds VALUES ('{id}', 'Test hold');")));
        if (commit)
        {
            script = Fill(script.TrimEnd(), "\n" + Rehearsal, "\nCOMMIT;");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(script, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0), reader.GetInt64(1));
        }

        // Later statements (the audit row, COMMIT) must succeed too.
        while (await reader.NextResultAsync(cancellationToken))
        {
        }

        return result;
    }

    private static string Fill(string script, string marker, string value) =>
        script.Split(marker).Length == 2
            ? script.Replace(marker, value, StringComparison.Ordinal)
            : throw new InvalidOperationException($"The script must contain '{marker}' exactly once.");
}
