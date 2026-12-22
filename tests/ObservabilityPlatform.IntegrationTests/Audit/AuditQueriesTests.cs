using System.Globalization;
using System.Net;
using ObservabilityPlatform.Application.Audit;
using ObservabilityPlatform.Contracts.Audit;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Audit;

/// <summary>
/// The audit log and the security view against PostgreSQL (spec F8, S9, D-061): every filter, newest first, the capped
/// total, and security sums that add the per-minute counts.
/// </summary>
public sealed class AuditQueriesTests(PostgresServerFixture server)
{
    private static readonly DateTimeOffset From = TestData.Now.AddHours(-24);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAuditLog_IsNewestFirst_AndEveryFilterNarrowsIt()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var user = TestData.NewId().ToString();
        await AddAsync(database,
            Entry(1, AuditActions.SourceRegistered, AuditActor.ForUser(new(Guid.Parse(user), "Ada")), AuditTargets.Source, "s-1", after: """{"name":"Orders"}"""),
            Entry(2, AuditActions.IncidentStatusChanged, AuditActor.ForUser(new(Guid.Parse(user), "Ada")), AuditTargets.Incident, "i-1", note: "known"),
            Entry(3, AuditActions.AccessDenied, AuditActor.Unidentified("key-7"), AuditTargets.Endpoint, "GET /api/v1/audit", count: 4),
            Entry(-30, AuditActions.SourceDisabled, AuditActor.System, AuditTargets.Source, "s-1"));

        var all = await SearchAsync(database, new SearchAuditRequest());

        all.Items.Select(item => item.Action).ShouldBe([AuditActions.AccessDenied, AuditActions.IncidentStatusChanged, AuditActions.SourceRegistered]);
        var denied = all.Items[0];
        (denied.Category, denied.Actor, denied.Target, denied.OccurrenceCount, denied.ClientIp).ShouldBe(
            ("Security", new AuditActorItem("Anonymous", "key-7", null), new AuditTargetItem(AuditTargets.Endpoint, "GET /api/v1/audit"), 4, "203.0.113.7"));
        all.Items[2].After!.Value.GetProperty("name").GetString().ShouldBe("Orders");
        (all.Items[1].Note, all.Items[1].Outcome, all.TotalCount, all.TotalCountCapped).ShouldBe(("known", "Success", 3, false));

        (await ActionsAsync(database, new SearchAuditRequest { Categories = ["Administration"] })).ShouldBe([AuditActions.SourceRegistered]);
        (await ActionsAsync(database, new SearchAuditRequest { Actions = ["incident.status_changed", "security.access_denied"] }))
            .ShouldBe([AuditActions.AccessDenied, AuditActions.IncidentStatusChanged]);
        (await ActionsAsync(database, new SearchAuditRequest { ActorId = user })).ShouldBe([AuditActions.IncidentStatusChanged, AuditActions.SourceRegistered]);
        (await ActionsAsync(database, new SearchAuditRequest { TargetType = "source", TargetId = "s-1" })).ShouldBe([AuditActions.SourceRegistered]);
        (await ActionsAsync(database, new SearchAuditRequest { From = Iso(From.AddDays(-2)) })).Count.ShouldBe(4);
    }

    [Fact]
    public async Task TheTotal_StopsAtTenThousand()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await Sql.ExecuteAsync(
            database.OwnerConnectionString,
            string.Create(CultureInfo.InvariantCulture, $"""
                INSERT INTO audit_log (id, occurred_at, category, action, actor_type, outcome, occurrence_count)
                SELECT uuidv7(), '{Iso(TestData.Now.AddMinutes(-5))}'::timestamptz - n * interval '1 second', 1, 'source.enabled', 2, 0, 1
                FROM generate_series(1, {AuditQueries.MaxTotalCount + 1}) AS n
                """),
            Cancel);

        var result = await SearchAsync(database, new SearchAuditRequest { PageSize = 200, Page = 50 });

        (result.TotalCount, result.TotalCountCapped, result.Items.Count).ShouldBe((AuditQueries.MaxTotalCount, true, 200));
    }

    [Fact]
    public async Task SecurityActivity_AddsTheCountsPerMinute_AndNamesTheBusiestCallersAndAddresses()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var person = new UserReference(TestData.NewId(), "Olivia Operator");
        await AddAsync(database,
            Entry(1, AuditActions.AuthenticationFailed, AuditActor.Unidentified("kQ7x2mP9"), null, null, count: 40, ip: "198.51.100.9"),
            Entry(2, AuditActions.AuthenticationFailed, AuditActor.Unidentified("kQ7x2mP9"), null, null, count: 25, ip: "198.51.100.9"),
            Entry(3, AuditActions.AuthenticationFailed, AuditActor.Anonymous, null, null, count: 7, ip: "192.0.2.1"),
            Entry(4, AuditActions.AccessDenied, AuditActor.ForUser(person), AuditTargets.Endpoint, "GET /api/v1/audit", count: 3, ip: "192.0.2.1"),
            Entry(5, AuditActions.MfaRequired, AuditActor.ForUser(person), AuditTargets.Endpoint, "POST /api/v1/admin/sources", count: 1, ip: "192.0.2.1"),
            Entry(6, AuditActions.SourceRegistered, AuditActor.ForUser(person), AuditTargets.Source, "s-1"));

        var activity = await ActivityAsync(database, new SecurityActivityRequest());
        var deniedOnly = await ActivityAsync(database, new SecurityActivityRequest { Actions = ["security.access_denied"] });

        activity.Totals.ShouldBe(new Dictionary<string, long>
        {
            [AuditActions.AuthenticationFailed] = 72, [AuditActions.AccessDenied] = 3, [AuditActions.MfaRequired] = 1, [AuditActions.RateLimited] = 0,
        });
        activity.TopActors.ShouldBe(
        [
            new SecurityActorCount("Anonymous", "kQ7x2mP9", null, 65),
            new SecurityActorCount("User", person.UserId.ToString(), "Olivia Operator", 4),
        ]);
        activity.TopClientIps.ShouldBe([new SecurityClientIpCount("198.51.100.9", 65), new SecurityClientIpCount("192.0.2.1", 11)]);
        activity.Items.Count.ShouldBe(5);
        activity.Items.ShouldAllBe(item => item.Category == "Security");
        (deniedOnly.Items.ShouldHaveSingleItem().Action, deniedOnly.Totals[AuditActions.AuthenticationFailed]).ShouldBe((AuditActions.AccessDenied, 0));
    }

    private static AuditEntry Entry(
        int minutesAfterStart, string action, AuditActor actor, string? targetType, string? targetId,
        string? after = null, string? note = null, int count = 1, string ip = "203.0.113.7") =>
        AuditEntry.Record(TestData.NewId(), From.AddMinutes(minutesAfterStart), new AuditDraft
        {
            Action = action,
            Actor = actor,
            Outcome = AuditActions.CategoryOf(action) == AuditCategory.Security ? AuditOutcome.Denied : AuditOutcome.Success,
            TargetType = targetType,
            TargetId = targetId,
            After = after,
            Note = note,
            ClientIp = IPAddress.Parse(ip),
            OccurrenceCount = count,
        });

    private static string Iso(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static async Task AddAsync(TestDatabase database, params AuditEntry[] entries)
    {
        await using var context = database.CreateApplicationDbContext();
        context.AuditLog.AddRange(entries);
        await context.SaveChangesAsync(Cancel);
    }

    private static async Task<AuditSearchResponse> SearchAsync(TestDatabase database, SearchAuditRequest request)
    {
        var criteria = AuditSearchCriteria.Parse(request, TestData.Now);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);
        await using var context = database.CreateApplicationDbContext();
        return await new AuditQueries(context).SearchAsync(criteria.Value, Cancel);
    }

    private static async Task<List<string>> ActionsAsync(TestDatabase database, SearchAuditRequest request) =>
        [.. (await SearchAsync(database, request)).Items.Select(item => item.Action)];

    private static async Task<SecurityActivityResponse> ActivityAsync(TestDatabase database, SecurityActivityRequest request)
    {
        var criteria = SecurityActivityCriteria.Parse(request, TestData.Now);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);
        await using var context = database.CreateApplicationDbContext();
        return await new AuditQueries(context).SecurityActivityAsync(criteria.Value, Cancel);
    }
}
