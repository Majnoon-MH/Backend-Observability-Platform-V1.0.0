using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>
/// The database's own guards behind the domain rules: every check constraint rejects a row the domain would never
/// write (raw SQL as the owner), and unique and foreign keys reject duplicates and dangling references with the
/// constraint names that later steps map to API errors.
/// </summary>
public sealed class ConstraintTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly (string Constraint, string Statement)[] CheckViolations =
    [
        ("ck_sources_status", "UPDATE sources SET status = 3"),
        ("ck_source_api_keys_secret_hash_length", "UPDATE source_api_keys SET secret_hash = decode('00', 'hex')"),
        ("ck_source_api_keys_revocation", "UPDATE source_api_keys SET revoked_at = now(), revoked_by_user_id = NULL"),
        ("ck_events_severity", "UPDATE events SET severity = 4"),
        ("ck_events_error_category", "UPDATE events SET error_category = 11"),
        ("ck_events_http_status", "UPDATE events SET http_status = 99"),
        ("ck_events_duration_ms", "UPDATE events SET duration_ms = -1"),
        ("ck_events_duration_ms", "UPDATE events SET duration_ms = 'Infinity'"),
        ("ck_events_duration_ms", "UPDATE events SET duration_ms = 'NaN'"),
        ("ck_events_redaction_count", "UPDATE events SET redaction_count = -1"),
        ("ck_events_exception_fingerprint", "UPDATE events SET fingerprint = NULL, incident_id = NULL WHERE exception_type IS NOT NULL"),
        ("ck_events_incident_fingerprint", "UPDATE events SET exception_type = NULL, fingerprint = NULL, incident_id = (SELECT id FROM incidents LIMIT 1)"),
        ("ck_events_fingerprint_format", "UPDATE events SET fingerprint = repeat('g', 64) WHERE fingerprint IS NOT NULL"),
        ("ck_event_hourly_counts_severity", "UPDATE event_hourly_counts SET severity = 4"),
        ("ck_event_hourly_counts_event_count", "UPDATE event_hourly_counts SET event_count = 0"),
        ("ck_event_hourly_durations_bucket", "UPDATE event_hourly_durations SET bucket = 0"),
        ("ck_event_hourly_durations_event_count", "UPDATE event_hourly_durations SET event_count = 0"),
        ("ck_incidents_severity", "UPDATE incidents SET severity = -1"),
        ("ck_incidents_status", "UPDATE incidents SET status = 4"),
        ("ck_incidents_seen_period", "UPDATE incidents SET first_seen_at = last_seen_at + interval '1 second'"),
        ("ck_incidents_occurrence_count", "UPDATE incidents SET occurrence_count = 0, occurrences_since_review = 0"),
        ("ck_incidents_status_version", "UPDATE incidents SET status_version = 0"),
        ("ck_incidents_occurrences_since_review", "UPDATE incidents SET occurrences_since_review = occurrence_count + 1"),
        ("ck_incidents_occurrences_since_review", "UPDATE incidents SET occurrences_since_review = -1"),
        ("ck_incidents_fingerprint_format", "UPDATE incidents SET fingerprint = repeat('g', 64)"),
        ("ck_incident_status_changes_from_status", InsertStatusChange(from: 7, to: 1)),
        ("ck_incident_status_changes_to_status", InsertStatusChange(from: 1, to: 7)),
        ("ck_incident_status_changes_transition", InsertStatusChange(from: 1, to: 1)),
        ("ck_platform_users_status", "UPDATE platform_users SET status = 2"),
        ("ck_user_roles_role", "UPDATE user_roles SET role = 4"),
        ("ck_audit_log_category", InsertAuditEntry(category: 3, actorType: 0, outcome: 0, occurrenceCount: 1)),
        ("ck_audit_log_actor_type", InsertAuditEntry(category: 0, actorType: 4, outcome: 0, occurrenceCount: 1)),
        ("ck_audit_log_outcome", InsertAuditEntry(category: 0, actorType: 0, outcome: 3, occurrenceCount: 1)),
        ("ck_audit_log_occurrence_count", InsertAuditEntry(category: 0, actorType: 0, outcome: 0, occurrenceCount: 0)),
    ];

    public static TheoryData<string, string> CheckViolationCases
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var (constraint, statement) in CheckViolations)
            {
                data.Add(constraint, statement);
            }

            return data;
        }
    }

    private TestDatabase Database => fixture.Database;

    /// <summary>At least one valid row in every table, stored once per class database through the domain.</summary>
    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using (var probe = Database.CreateApplicationDbContext())
        {
            if (await probe.Sources.AnyAsync(cancellationToken))
            {
                return;
            }
        }

        var source = TestData.Source(Seed.Unique("Seeded"));
        TestData.AddKey(source, keyId: "seeded1");
        var incident = TestData.Incident(source.Id);
        var change = incident.ChangeStatus(
            IncidentStatus.Reviewed, incident.StatusVersion, TestData.Operator, null, TestData.NewId(), TestData.Now).Value;
        var user = Seed.User();
        user.SetRoles([Role.Operator]).IsSuccess.ShouldBeTrue();
        user.SetSourceScope(allSources: false, [source.Id]).IsSuccess.ShouldBeTrue();

        await using var context = Database.CreateApplicationDbContext();
        context.AddRange(source, incident, change, user, Seed.AuditEntry());
        context.Add(TestData.Event(source.Id, TestData.FullEventDraft()));
        await context.SaveChangesAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [MemberData(nameof(CheckViolationCases))]
    public async Task CheckConstraint_RejectsARowTheDomainWouldNeverWrite(string constraint, string statement) =>
        await PostgresAssert.RejectsAsync(
            () => Sql.ExecuteAsync(Database.OwnerConnectionString, statement, TestContext.Current.CancellationToken),
            PostgresErrorCodes.CheckViolation,
            constraint);

    [Fact]
    public async Task EveryCheckConstraint_HasAViolationCase()
    {
        var constraints = await Sql.QueryAsync(
            Database.OwnerConnectionString,
            "SELECT conname FROM pg_constraint WHERE contype = 'c' AND connamespace = 'public'::regnamespace ORDER BY conname COLLATE \"C\"",
            TestContext.Current.CancellationToken);

        constraints.ShouldBe(CheckViolations.Select(violation => violation.Constraint).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task SourceNames_AreUniqueIgnoringCase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var name = Seed.Unique("Billing");
        await Seed.SaveAsync(Database, TestData.Source(name), cancellationToken);

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, TestData.Source(name.ToUpperInvariant()), cancellationToken),
            PostgresErrorCodes.UniqueViolation,
            "ux_sources_name_key");
    }

    [Fact]
    public async Task KeyIds_AreUniqueAcrossSources()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyId = "k" + Guid.NewGuid().ToString("N")[..12];
        var first = TestData.Source(Seed.Unique("First"));
        TestData.AddKey(first, keyId);
        await Seed.SaveAsync(Database, first, cancellationToken);
        var second = TestData.Source(Seed.Unique("Second"));
        TestData.AddKey(second, keyId);

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, second, cancellationToken),
            PostgresErrorCodes.UniqueViolation,
            "ux_source_api_keys_key_id");
    }

    [Fact]
    public async Task ClientEventIds_AreUniquePerSource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var otherSource = await Seed.SourceAsync(Database, cancellationToken);
        var eventId = Seed.Unique("evt");
        await Seed.SaveAsync(Database, TestData.Event(source.Id, TestData.EventDraft(eventId)), cancellationToken);
        await Seed.SaveAsync(Database, TestData.Event(otherSource.Id, TestData.EventDraft(eventId)), cancellationToken);

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, TestData.Event(source.Id, TestData.EventDraft(eventId)), cancellationToken),
            PostgresErrorCodes.UniqueViolation,
            "ux_events_source_id_client_event_id");
    }

    [Fact]
    public async Task IncidentKeys_AreUniquePerSourceAndEnvironment()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        var exception = TestData.Exception(type: $"App.Failure{Guid.NewGuid():N}");
        await Seed.SaveAsync(Database, TestData.Incident(source.Id, exception), cancellationToken);
        await Seed.SaveAsync(Database, TestData.Incident(source.Id, exception, environment: EnvironmentName.Create("staging").Value), cancellationToken);

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, TestData.Incident(source.Id, exception), cancellationToken),
            PostgresErrorCodes.UniqueViolation,
            "ux_incidents_source_id_environment_fingerprint");
    }

    [Fact]
    public async Task Users_AreUniquePerIssuerAndSubject()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = Seed.Unique("user");
        await Seed.SaveAsync(Database, TestData.User(subject), cancellationToken);
        await Seed.SaveAsync(Database, TestData.User(subject, issuer: "https://other-issuer.example"), cancellationToken);

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, TestData.User(subject), cancellationToken),
            PostgresErrorCodes.UniqueViolation,
            "ux_platform_users_issuer_subject");
    }

    [Fact]
    public async Task ForeignKeys_RejectUnknownSources()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = Seed.User();
        user.SetSourceScope(allSources: false, [TestData.NewId()]).IsSuccess.ShouldBeTrue();

        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, TestData.Event(TestData.NewId()), cancellationToken),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_events_sources_source_id");
        await PostgresAssert.RejectsAsync(
            () => Seed.SaveAsync(Database, user, cancellationToken),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_user_source_access_sources_source_id");
    }

    [Fact]
    public async Task ReferencedSource_CannotBeDeleted_EvenByTheOwner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await Seed.SourceAsync(Database, cancellationToken);
        await Seed.SaveAsync(Database, TestData.Event(source.Id, TestData.EventDraft(Seed.Unique("evt"))), cancellationToken);

        // ON DELETE RESTRICT reports 23001 (restrict_violation), not 23503 like a missing referenced row.
        await PostgresAssert.RejectsAsync(
            () => Sql.ExecuteAsync(Database.OwnerConnectionString, $"DELETE FROM sources WHERE id = '{source.Id}'", cancellationToken),
            PostgresErrorCodes.RestrictViolation,
            "fk_events_sources_source_id");
    }

    private static string InsertStatusChange(int from, int to) => FormattableString.Invariant(
        $"""
        INSERT INTO incident_status_changes (id, incident_id, from_status, to_status, changed_at, changed_by_user_id, changed_by_display)
        VALUES (gen_random_uuid(), (SELECT id FROM incidents LIMIT 1), {from}, {to}, now(), gen_random_uuid(), 'probe')
        """);

    private static string InsertAuditEntry(int category, int actorType, int outcome, int occurrenceCount) => FormattableString.Invariant(
        $"""
        INSERT INTO audit_log (id, occurred_at, category, action, actor_type, outcome, occurrence_count)
        VALUES (gen_random_uuid(), now(), {category}, 'probe', {actorType}, {outcome}, {occurrenceCount})
        """);
}
