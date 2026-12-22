using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Retention;

/// <summary>
/// The controlled cleanup of DATA-RETENTION.md (spec S8, AC-22, D-062), run as the operator runs it. Each test has its
/// own database, because a cleanup looks at every row.
/// </summary>
public sealed class RetentionCleanupTests(PostgresServerFixture server)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AsDelivered_TheScriptOnlyRehearses()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database, "Orders API");

        var shown = await RunAsync(database, commit: false);

        shown.ShouldBe(new Dictionary<string, long> { ["auditRecords"] = 1, ["events"] = 2, ["incidents"] = 1, ["incidentStatusChanges"] = 1 }, ignoreOrder: true);
        await RemainingAsync(database, events: 3, incidents: 2, changes: 2, audit: 2);
    }

    [Fact]
    public async Task Committed_ItRemovesExactlyWhatIsPastItsPeriod_AndRecordsItself()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database, "Orders API");

        await RunAsync(database, commit: true);

        await RemainingAsync(database, events: 1, incidents: 1, changes: 1, audit: 2);
        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);
        await using var context = database.CreateOwnerDbContext();
        (await context.Events.SingleAsync(Cancel)).ClientEventId.Value.ShouldBe("evt-89-days");
        (await context.Incidents.SingleAsync(Cancel)).OccurrenceCount.ShouldBe(1, "an incident keeps its count when its events are gone");
        var entry = await context.AuditLog.SingleAsync(candidate => candidate.Action == AuditActions.RetentionCleanup, Cancel);
        entry.Category.ShouldBe(AuditActions.CategoryOf(AuditActions.RetentionCleanup));
        (entry.ActorType, entry.ActorDisplay, entry.Outcome).ShouldBe((ActorType.System, AuditActor.System.Display, AuditOutcome.Success));
        entry.Note.ShouldBe($"Approved by Dana Data, run as database role {new NpgsqlConnectionStringBuilder(database.OwnerConnectionString).Username}");
        entry.After.ShouldBe("""{"events": 2, "incidents": 1, "legalHolds": 0, "auditRecords": 1, "incidentStatusChanges": 1}""");
        (await RunAsync(database, commit: true)).Values.ShouldAllBe(removed => removed == 0, "nothing is left to remove");
    }

    [Fact]
    public async Task AfterACleanup_TheHistoryTablesAreAppendOnlyAgain()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database, "Orders API");
        await RunAsync(database, commit: true);

        foreach (var table in new[] { "audit_log", "incident_status_changes" })
        {
            await PostgresAssert.RejectsAsync(
                () => Sql.ExecuteAsync(database.OwnerConnectionString, $"DELETE FROM {table}", Cancel), PostgresErrorCodes.RaiseException);
        }
    }

    [Fact]
    public async Task ALegalHold_KeepsTheSourcesRecords_AndTheWholeAuditLog()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var held = await ArrangeAsync(database, "Orders API");
        await ArrangeAsync(database, "Billing API");

        var removed = await RunAsync(database, commit: true, holds: held);

        removed.ShouldBe(new Dictionary<string, long> { ["auditRecords"] = 0, ["events"] = 2, ["incidents"] = 1, ["incidentStatusChanges"] = 1 }, ignoreOrder: true);
        await using var context = database.CreateOwnerDbContext();
        (await context.Events.CountAsync(stored => stored.SourceId == held, Cancel)).ShouldBe(3);
        (await context.Incidents.CountAsync(incident => incident.SourceId == held, Cancel)).ShouldBe(2);
        await RemainingAsync(database, events: 4, incidents: 3, changes: 3, audit: 5);
    }

    [Fact]
    public async Task WithoutAnApprover_OrWithAMistypedHold_NothingHappens()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database, "Orders API");

        var blank = await Should.ThrowAsync<PostgresException>(() => RunAsync(database, commit: true, approvedBy: "  "));
        var mistyped = await Should.ThrowAsync<PostgresException>(() => RunAsync(database, commit: true, holds: Guid.NewGuid()));

        blank.MessageText.ShouldBe("Fill in approved_by: every cleanup needs a responsible person");
        mistyped.MessageText.ShouldBe("A legal hold names a source that does not exist");
        await RemainingAsync(database, events: 3, incidents: 2, changes: 2, audit: 2);
    }

    /// <summary>The application itself can't clean up, even by accident.</summary>
    [Fact]
    public async Task TheApplicationRole_CantRunIt()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database, "Orders API");

        await PostgresAssert.RejectsAsync(
            () => RetentionCleanupScript.RunAsync(database.ApplicationConnectionString, commit: true, "Dana Data", [], Cancel),
            PostgresErrorCodes.InsufficientPrivilege);

        await RemainingAsync(database, events: 3, incidents: 2, changes: 2, audit: 2);
    }

    /// <summary>
    /// One source with a record on each side of every period: events of 401, 91 and 89 days ago; a reviewed incident of
    /// 401 days ago (with the oldest event) and one of 91 days ago; audit records just past and just within 7 years.
    /// </summary>
    private static async Task<Guid> ArrangeAsync(TestDatabase database, string sourceName)
    {
        var now = DateTimeOffset.UtcNow;
        var source = TestData.Source(sourceName);
        await using var context = database.CreateOwnerDbContext();
        context.Sources.Add(source);

        foreach (var (days, type) in new[] { (401, "Orders.OldException"), (91, "Orders.RecentException") })
        {
            var at = now.AddDays(-days);
            var incident = TestData.Incident(source.Id, TestData.Exception(type), occurredAt: at);
            context.Incidents.Add(incident);
            context.IncidentStatusChanges.Add(
                incident.ChangeStatus(IncidentStatus.Reviewed, 1, TestData.Operator, "Known.", TestData.NewId(), at.AddHours(1)).Value);
            var stored = TestData.Event(source.Id, TestData.FullEventDraft($"evt-{days}-days") with { OccurredAt = at, Exception = TestData.Exception(type) });
            context.Events.Add(stored);
            context.Entry(stored).Property(nameof(Event.IncidentId)).CurrentValue = incident.Id;
        }

        context.Events.Add(TestData.Event(source.Id, TestData.EventDraft("evt-89-days") with { OccurredAt = now.AddDays(-89) }));
        foreach (var at in new[] { now.AddYears(-7).AddDays(-1), now.AddYears(-7).AddDays(1) })
        {
            context.AuditLog.Add(AuditEntry.Record(TestData.NewId(), at, new AuditDraft
            {
                Action = AuditActions.SourceRegistered,
                Actor = AuditActor.System,
                TargetType = AuditTargets.Source,
                TargetId = source.Id.ToString(),
            }));
        }

        await context.SaveChangesAsync(Cancel);
        return source.Id;
    }

    private static Task<IReadOnlyDictionary<string, long>> RunAsync(
        TestDatabase database, bool commit, string approvedBy = "Dana Data", params Guid[] holds) =>
        RetentionCleanupScript.RunAsync(database.OwnerConnectionString, commit, approvedBy, holds, Cancel);

    private static async Task RemainingAsync(TestDatabase database, int events, int incidents, int changes, int audit)
    {
        await using var context = database.CreateOwnerDbContext();
        (await context.Events.CountAsync(Cancel)).ShouldBe(events);
        (await context.Incidents.CountAsync(Cancel)).ShouldBe(incidents);
        (await context.IncidentStatusChanges.CountAsync(Cancel)).ShouldBe(changes);
        (await context.AuditLog.CountAsync(Cancel)).ShouldBe(audit);
    }
}
