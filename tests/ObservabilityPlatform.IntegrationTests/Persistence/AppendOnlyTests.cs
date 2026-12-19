using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>
/// The audit log and the incident status history are append-only (D-017), enforced by PostgreSQL itself: the
/// application role has no UPDATE, DELETE or TRUNCATE privilege, and a statement trigger stops every role, the owner
/// included, even when no row matches.
/// </summary>
public sealed class AppendOnlyTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly (string Table, string Operation, string Statement)[] Statements =
    [
        ("audit_log", "UPDATE", "UPDATE audit_log SET note = 'changed'"),
        ("audit_log", "DELETE", "DELETE FROM audit_log"),
        ("audit_log", "TRUNCATE", "TRUNCATE audit_log"),
        ("incident_status_changes", "UPDATE", "UPDATE incident_status_changes SET note = 'changed'"),
        ("incident_status_changes", "DELETE", "DELETE FROM incident_status_changes WHERE false"),
        ("incident_status_changes", "TRUNCATE", "TRUNCATE incident_status_changes"),
    ];

    public static TheoryData<string, string, string> ForbiddenStatements
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var (table, operation, statement) in Statements)
            {
                data.Add(table, operation, statement);
            }

            return data;
        }
    }

    public static TheoryData<string, string> ForbiddenStatementsByTable
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var (table, _, statement) in Statements)
            {
                data.Add(table, statement);
            }

            return data;
        }
    }

    private TestDatabase Database => fixture.Database;

    /// <summary>One row in each append-only table, written through EF Core as the application role.</summary>
    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var incident = await Seed.IncidentAsync(Database, source.Id, cancellationToken);

        await using var context = Database.CreateApplicationDbContext();
        context.Attach(incident);
        context.IncidentStatusChanges.Add(incident.ChangeStatus(
            IncidentStatus.Reviewed, incident.StatusVersion, TestData.Operator, "Seen.", TestData.NewId(), TestData.Now).Value);
        context.AuditLog.Add(Seed.AuditEntry());
        await context.SaveChangesAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [MemberData(nameof(ForbiddenStatements))]
    public async Task Owner_IsStoppedByTheTrigger(string table, string operation, string statement)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await PostgresAssert.RejectsAsync(
            () => Sql.ExecuteAsync(Database.OwnerConnectionString, statement, cancellationToken),
            PostgresErrorCodes.RaiseException);

        exception.MessageText.ShouldBe($"{table} is append-only: {operation} is not allowed");
    }

    [Theory]
    [MemberData(nameof(ForbiddenStatementsByTable))]
    public async Task ApplicationRole_LacksThePrivilege(string table, string statement)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await PostgresAssert.RejectsAsync(
            () => Sql.ExecuteAsync(Database.ApplicationConnectionString, statement, cancellationToken),
            PostgresErrorCodes.InsufficientPrivilege);

        exception.MessageText.ShouldBe($"permission denied for table {table}");
    }

    [Fact]
    public async Task Rows_AreStillThere_AfterEveryForbiddenStatement()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        foreach (var (_, _, statement) in Statements)
        {
            await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(Database.OwnerConnectionString, statement, cancellationToken));
        }

        await using var context = Database.CreateApplicationDbContext();
        (await context.AuditLog.CountAsync(cancellationToken)).ShouldBeGreaterThanOrEqualTo(1);
        (await context.IncidentStatusChanges.CountAsync(cancellationToken)).ShouldBeGreaterThanOrEqualTo(1);
        (await context.AuditLog.CountAsync(entry => entry.Note == "changed", cancellationToken)).ShouldBe(0);
    }
}
