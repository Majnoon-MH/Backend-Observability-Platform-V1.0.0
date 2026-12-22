using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>
/// The least-privilege application role (D-030): exactly the privileges the API needs, on every table. A new table
/// without a grant fails <see cref="TablePrivileges_AreExactlyTheLeastPrivilegeMatrix"/> until the matrix and its
/// migration are updated together.
/// </summary>
public sealed class ApplicationRoleTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Table → privileges of observability_app. Keep in step with ARCHITECTURE section 6.3.</summary>
    private static readonly Dictionary<string, string[]> Matrix = new(StringComparer.Ordinal)
    {
        ["__EFMigrationsHistory"] = ["SELECT"],
        ["audit_log"] = ["INSERT", "SELECT"],
        ["event_hourly_counts"] = ["SELECT"],
        ["event_hourly_durations"] = ["SELECT"],
        ["events"] = ["INSERT", "SELECT"],
        ["incident_status_changes"] = ["INSERT", "SELECT"],
        ["incidents"] = ["INSERT", "SELECT", "UPDATE"],
        ["platform_users"] = ["INSERT", "SELECT", "UPDATE"],
        ["source_api_keys"] = ["INSERT", "SELECT", "UPDATE"],
        ["sources"] = ["INSERT", "SELECT", "UPDATE"],
        ["user_roles"] = ["DELETE", "INSERT", "SELECT"],
        ["user_source_access"] = ["DELETE", "INSERT", "SELECT"],
    };

    private TestDatabase Database => fixture.Database;

    [Fact]
    public async Task TablePrivileges_AreExactlyTheLeastPrivilegeMatrix()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var granted = await Sql.QueryAsync(
            Database.OwnerConnectionString,
            """
            SELECT c.relname || ' ' || coalesce(string_agg(acl.privilege_type, ',' ORDER BY acl.privilege_type), '-')
            FROM pg_class c
            LEFT JOIN LATERAL aclexplode(c.relacl) acl ON acl.grantee = 'observability_app'::regrole
            WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p', 'v', 'm', 'S')
            GROUP BY c.relname
            ORDER BY c.relname COLLATE "C"
            """,
            cancellationToken);

        granted.ShouldBe(Matrix.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{entry.Key} {string.Join(',', entry.Value)}"));
    }

    [Fact]
    public async Task ColumnPrivileges_OnlyAllowLinkingAnEventToItsIncident()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var granted = await Sql.QueryAsync(
            Database.OwnerConnectionString,
            """
            SELECT c.relname || '.' || a.attname || ' ' || acl.privilege_type
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            CROSS JOIN LATERAL aclexplode(a.attacl) acl
            WHERE c.relnamespace = 'public'::regnamespace AND acl.grantee = 'observability_app'::regrole
            """,
            cancellationToken);

        granted.ShouldBe(["events.incident_id UPDATE"]);
    }

    [Fact]
    public async Task ApplicationRole_CanLinkAnEventToAnIncident_ButCannotRewriteTheEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var incident = await Seed.IncidentAsync(Database, source.Id, cancellationToken);
        var occurrence = await Seed.SaveAsync(
            Database, TestData.Event(source.Id, TestData.FullEventDraft(Seed.Unique("evt"))), cancellationToken);

        await using (var context = Database.CreateApplicationDbContext())
        {
            context.Attach(occurrence);
            occurrence.LinkToIncident(incident.Id);
            await context.SaveChangesAsync(cancellationToken);
        }

        await PostgresAssert.RejectsAsync(
            () => Sql.ExecuteAsync(Database.ApplicationConnectionString, $"UPDATE events SET message = 'rewritten' WHERE id = '{occurrence.Id}'", cancellationToken),
            PostgresErrorCodes.InsufficientPrivilege);
        await using var reader = Database.CreateApplicationDbContext();
        var stored = await reader.Events.SingleAsync(row => row.Id == occurrence.Id, cancellationToken);
        stored.IncidentId.ShouldBe(incident.Id);
        stored.Message.ShouldBe(occurrence.Message);
    }

    [Theory]
    [InlineData("CREATE TABLE probe (id int)")]
    [InlineData("ALTER TABLE events ADD COLUMN probe int")]
    [InlineData("DROP TABLE audit_log")]
    [InlineData("DROP TRIGGER audit_log_append_only ON audit_log")]
    [InlineData("DELETE FROM sources")]
    [InlineData("DELETE FROM events")]
    [InlineData("TRUNCATE events")]
    [InlineData("UPDATE event_hourly_counts SET event_count = 1")]
    [InlineData("INSERT INTO \"__EFMigrationsHistory\" VALUES ('99990101000000_Probe', 'probe')")]
    public async Task ApplicationRole_CannotChangeTheSchemaOrDeleteHistory(string statement)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await Should.ThrowAsync<PostgresException>(
            () => Sql.ExecuteAsync(Database.ApplicationConnectionString, statement, cancellationToken));

        // A missing privilege and DDL on a table the role doesn't own ("must be owner") are both 42501.
        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, exception.MessageText);
    }
}
