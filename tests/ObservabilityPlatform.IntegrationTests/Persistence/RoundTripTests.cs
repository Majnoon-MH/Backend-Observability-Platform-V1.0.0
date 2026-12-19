using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>
/// Every aggregate is stored and read back through EF Core as the application role, and every public property comes
/// back unchanged (<see cref="StateComparison"/>): value conversions, the optional complex type, jsonb, inet, owned
/// collections and the private secret hash. Later changes (UPDATE, owned-row DELETE) are stored too.
/// </summary>
public sealed class RoundTripTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private TestDatabase Database => fixture.Database;

    [Fact]
    public async Task Source_WithUsableAndRevokedKeys_RoundTrips()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = TestData.Source(Seed.Unique("Orders"));
        var usable = TestData.AddKey(source, NewKeyId(), secret: "first-secret", expiresAt: TestData.Now.AddDays(30));
        var revoked = TestData.AddKey(source, NewKeyId(), secret: "second-secret");
        source.RevokeKey(revoked.Id, TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        usable.RecordUse(TestData.Now).ShouldBeTrue();

        await Seed.SaveAsync(Database, source, cancellationToken);

        var loaded = await LoadSourceAsync(source.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(source);
        var loadedKey = loaded.Keys.Single(key => key.Id == usable.Id);
        loadedKey.SecretHashMatches(TestData.SecretHash("first-secret")).ShouldBeTrue();
        loadedKey.SecretHashMatches(TestData.SecretHash("second-secret")).ShouldBeFalse();
    }

    [Fact]
    public async Task SourceApiKey_IsFoundByItsKeyIdAlone()
    {
        // The lookup that API-key authentication needs (Step 3): by the public key ID, without loading the source.
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = TestData.Source(Seed.Unique("Orders"));
        var wanted = TestData.AddKey(source, NewKeyId(), secret: "wanted-secret");
        TestData.AddKey(source, NewKeyId(), secret: "other-secret");
        await Seed.SaveAsync(Database, source, cancellationToken);

        await using var reader = Database.CreateApplicationDbContext();
        var found = await reader.SourceApiKeys.AsNoTracking().SingleAsync(key => key.KeyId == wanted.KeyId, cancellationToken);

        found.ShouldHaveSameStateAs(wanted);
        found.SourceId.ShouldBe(source.Id);
        found.SecretHashMatches(TestData.SecretHash("wanted-secret")).ShouldBeTrue();
    }

    [Fact]
    public async Task Source_ChangedLater_StoresTheStatusAndTheNewKey()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await Seed.SourceAsync(Database, cancellationToken);

        Source changed;
        await using (var context = Database.CreateApplicationDbContext())
        {
            changed = await context.Sources.Include(source => source.Keys).SingleAsync(source => source.Id == stored.Id, cancellationToken);
            TestData.AddKey(changed, NewKeyId());
            changed.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(cancellationToken);
        }

        var loaded = await LoadSourceAsync(stored.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(changed);
        loaded.Status.ShouldBe(SourceStatus.Disabled);
        loaded.Keys.Count.ShouldBe(1);
    }

    [Fact]
    public async Task FullEvent_RoundTripsEveryField()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var occurrence = TestData.Event(source.Id, TestData.FullEventDraft(Seed.Unique("evt")) with
        {
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["quote"] = "say \"hi\"",
                ["path"] = @"C:\logs\app.log",
                ["emoji"] = "\U0001F680 launched",
                ["empty"] = string.Empty,
                ["json.like"] = """{"not":"parsed"}""",
            },
        });

        await Seed.SaveAsync(Database, occurrence, cancellationToken);

        var loaded = await LoadEventAsync(occurrence.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(occurrence);
        loaded.Exception.ShouldNotBeNull();
        loaded.Fingerprint.ShouldNotBeNull();
    }

    [Fact]
    public async Task MinimalEvent_RoundTripsWithoutItsOptionalParts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var occurrence = TestData.Event(source.Id, TestData.EventDraft(Seed.Unique("evt")));

        await Seed.SaveAsync(Database, occurrence, cancellationToken);

        var loaded = await LoadEventAsync(occurrence.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(occurrence);
        loaded.Exception.ShouldBeNull();
        loaded.Endpoint.ShouldBeNull();
        loaded.Attributes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Event_WithNulAndLoneSurrogates_IsStoredWithReplacementCharacters()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        const string unstorable = "bad\0text\uD83D";
        var occurrence = TestData.Event(source.Id, TestData.EventDraft(Seed.Unique("evt")) with
        {
            Message = unstorable,
            Exception = ExceptionDetails.Create("App.Failure", unstorable, "   at App.Run" + unstorable, null).Value,
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal) { ["note"] = unstorable },
        });

        await Seed.SaveAsync(Database, occurrence, cancellationToken);

        var loaded = await LoadEventAsync(occurrence.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(occurrence);
        loaded.Message.ShouldBe("bad\uFFFDtext\uFFFD");
        loaded.Attributes["note"].ShouldBe("bad\uFFFDtext\uFFFD");
    }

    [Fact]
    public async Task Incident_WithItsStatusHistory_RoundTrips()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var incident = TestData.Incident(
            source.Id,
            TestData.Exception(type: $"App.Failure{Guid.NewGuid():N}"),
            Endpoint.Create("GET /api/orders/{id}").Value,
            EnvironmentName.Create("production").Value);
        incident.RecordOccurrence(Severity.Critical, TestData.Now);
        var change = incident.ChangeStatus(
            IncidentStatus.Muted, incident.StatusVersion, TestData.Operator, "Known issue.", TestData.NewId(), TestData.Now).Value;

        await using (var context = Database.CreateApplicationDbContext())
        {
            context.AddRange(incident, change);
            await context.SaveChangesAsync(cancellationToken);
        }

        await using var reader = Database.CreateApplicationDbContext();
        (await reader.Incidents.SingleAsync(row => row.Id == incident.Id, cancellationToken)).ShouldHaveSameStateAs(incident);
        (await reader.IncidentStatusChanges.SingleAsync(row => row.IncidentId == incident.Id, cancellationToken)).ShouldHaveSameStateAs(change);
    }

    [Fact]
    public async Task Incident_StatusChangeOnAStaleCopy_IsRejected_AndLeavesNoHistory()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var incident = await Seed.IncidentAsync(Database, source.Id, cancellationToken);
        await using var first = Database.CreateApplicationDbContext();
        await using var second = Database.CreateApplicationDbContext();
        var firstCopy = await first.Incidents.SingleAsync(row => row.Id == incident.Id, cancellationToken);
        var secondCopy = await second.Incidents.SingleAsync(row => row.Id == incident.Id, cancellationToken);

        first.IncidentStatusChanges.Add(firstCopy.ChangeStatus(
            IncidentStatus.Reviewed, firstCopy.StatusVersion, TestData.Operator, null, TestData.NewId(), TestData.Now).Value);
        await first.SaveChangesAsync(cancellationToken);
        second.IncidentStatusChanges.Add(secondCopy.ChangeStatus(
            IncidentStatus.Muted, secondCopy.StatusVersion, TestData.Operator, null, TestData.NewId(), TestData.Now).Value);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(cancellationToken));

        await using var reader = Database.CreateApplicationDbContext();
        var stored = await reader.Incidents.SingleAsync(row => row.Id == incident.Id, cancellationToken);
        stored.Status.ShouldBe(IncidentStatus.Reviewed);
        stored.StatusVersion.ShouldBe(Incident.InitialStatusVersion + 1);
        (await reader.IncidentStatusChanges.Where(row => row.IncidentId == incident.Id).Select(row => row.ToStatus).ToListAsync(cancellationToken))
            .ShouldBe([IncidentStatus.Reviewed]);
    }

    [Fact]
    public async Task User_WithRolesAndSourceScope_RoundTrips()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var user = Seed.User();
        user.SetRoles([Role.Operator, Role.Auditor]).IsSuccess.ShouldBeTrue();
        user.SetSourceScope(allSources: false, [source.Id]).IsSuccess.ShouldBeTrue();

        await Seed.SaveAsync(Database, user, cancellationToken);

        (await LoadUserAsync(user.Id, cancellationToken)).ShouldHaveSameStateAs(user);
    }

    [Fact]
    public async Task User_ChangedLater_ReplacesRolesAndScope()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var user = Seed.User();
        user.SetRoles([Role.Operator]).IsSuccess.ShouldBeTrue();
        user.SetSourceScope(allSources: false, [source.Id]).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(Database, user, cancellationToken);

        PlatformUser changed;
        await using (var context = Database.CreateApplicationDbContext())
        {
            changed = await context.PlatformUsers.SingleAsync(row => row.Id == user.Id, cancellationToken);
            changed.SetRoles([Role.Administrator]).IsSuccess.ShouldBeTrue();
            changed.SetSourceScope(allSources: true, []).IsSuccess.ShouldBeTrue();
            changed.UpdateProfile("new@example.com", "New Name").ShouldBeTrue();
            changed.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(cancellationToken);
        }

        var loaded = await LoadUserAsync(user.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(changed);
        loaded.Roles.ShouldBe([Role.Administrator]);
        loaded.ExplicitSourceIds.ShouldBeEmpty();
        loaded.AllSources.ShouldBeTrue();
    }

    [Fact]
    public async Task AuditEntry_RoundTrips_WithItsJsonComparedByMeaning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = Seed.AuditEntry();

        await Seed.SaveAsync(Database, entry, cancellationToken);

        await using var reader = Database.CreateApplicationDbContext();
        var loaded = await reader.AuditLog.SingleAsync(row => row.Id == entry.Id, cancellationToken);
        loaded.ShouldHaveSameStateAs(entry, nameof(AuditEntry.Before), nameof(AuditEntry.After));
        JsonNode.DeepEquals(JsonNode.Parse(loaded.Before!), JsonNode.Parse(entry.Before!)).ShouldBeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(loaded.After!), JsonNode.Parse(entry.After!)).ShouldBeTrue();
    }

    [Fact]
    public async Task AuditEntry_ForAnAnonymousFailure_RoundTripsItsEmptyParts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = AuditEntry.Record(TestData.NewId(), TestData.Now, new AuditDraft
        {
            Action = AuditActions.AuthenticationFailed,
            Actor = AuditActor.Anonymous,
            Outcome = AuditOutcome.Failure,
        });

        await Seed.SaveAsync(Database, entry, cancellationToken);

        await using var reader = Database.CreateApplicationDbContext();
        (await reader.AuditLog.SingleAsync(row => row.Id == entry.Id, cancellationToken)).ShouldHaveSameStateAs(entry);
    }

    private static string NewKeyId() => "k" + Guid.NewGuid().ToString("N")[..12];

    private async Task<Source> LoadSourceAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var reader = Database.CreateApplicationDbContext();
        return await reader.Sources.Include(source => source.Keys).SingleAsync(source => source.Id == id, cancellationToken);
    }

    private async Task<Event> LoadEventAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var reader = Database.CreateApplicationDbContext();
        return await reader.Events.SingleAsync(row => row.Id == id, cancellationToken);
    }

    private async Task<PlatformUser> LoadUserAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var reader = Database.CreateApplicationDbContext();
        return await reader.PlatformUsers.SingleAsync(row => row.Id == id, cancellationToken);
    }
}
