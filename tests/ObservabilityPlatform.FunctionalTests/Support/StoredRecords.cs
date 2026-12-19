using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>Reads what the API stored, as the database owner (sees every row).</summary>
public static class StoredRecords
{
    // Every table, each row as text: a canary found here was stored somewhere.
    private const string RowsContainingSql = """
        SELECT (SELECT count(*) FROM sources AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM source_api_keys AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM events AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM incidents AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM incident_status_changes AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM platform_users AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM user_roles AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM user_source_access AS t WHERE strpos(t::text, @text) > 0)
             + (SELECT count(*) FROM audit_log AS t WHERE strpos(t::text, @text) > 0)
        """;

    public static async Task<List<AuditEntry>> AuditEntriesAsync(this ApiFixture api, string action)
    {
        ArgumentNullException.ThrowIfNull(api);
        await using var context = api.Database.CreateOwnerDbContext();
        return await context.AuditLog.AsNoTracking()
            .Where(entry => entry.Action == action)
            .OrderBy(entry => entry.OccurredAt)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>How many stored rows, in any table, contain <paramref name="text"/>.</summary>
    public static async Task<long> RowsContainingAsync(this ApiFixture api, string text)
    {
        ArgumentNullException.ThrowIfNull(api);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(api.Database.OwnerConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RowsContainingSql, connection);
        command.Parameters.AddWithValue("text", text);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>An audit <c>before</c>/<c>after</c> value. They are <c>jsonb</c>, so PostgreSQL normalizes their formatting.</summary>
    public static JsonElement Json(string? stored)
    {
        stored.ShouldNotBeNull();
        using var document = JsonDocument.Parse(stored);
        return document.RootElement.Clone();
    }

    /// <summary>A problem response without its per-request members, to compare two refusals.</summary>
    public static string WithoutRequestIds(JsonElement problem) =>
        JsonSerializer.Serialize(problem.EnumerateObject()
            .Where(property => property.Name is not ("traceId" or "correlationId"))
            .ToDictionary(property => property.Name, property => property.Value.ToString()));
}
