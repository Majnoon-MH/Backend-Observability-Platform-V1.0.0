using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Incidents;
using ObservabilityPlatform.Infrastructure.Ingestion;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ContractIncidentStatus = ObservabilityPlatform.Contracts.Incidents.IncidentStatus;
using ContractSeverity = ObservabilityPlatform.Contracts.Events.Severity;
using DomainIncident = ObservabilityPlatform.Domain.Incidents.Incident;
using DomainIncidentStatus = ObservabilityPlatform.Domain.Incidents.IncidentStatus;

namespace ObservabilityPlatform.IntegrationTests.Incidents;

/// <summary>
/// Incident lists, details, events and history against PostgreSQL, as the application role (spec F4, F5, D-055):
/// every filter, both orders, paging, and the person's scope on every query.
/// </summary>
public sealed class IncidentQueriesTests(PostgresServerFixture server)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheList_IsMostRecentlySeenFirst_WithEveryField()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (orders, payments, incidents) = await ArrangeAsync(database);

        var result = await SearchAsync(database, new SearchIncidentsRequest());

        NamesOf(result, incidents).ShouldBe(["a1", "b1", "a2", "a3"]);
        (result.TotalCount, result.TotalPages).ShouldBe((4, 1));
        var a1 = incidents["a1"];
        result.Items[0].ShouldBe(new IncidentListItem(
            a1.Id, "PostgresException at Orders.OrderService.CreateAsync (POST /api/orders)", orders.Id, orders.Name, "production",
            "Npgsql.PostgresException", "Orders.OrderService.CreateAsync", "POST /api/orders",
            ContractSeverity.Error, ContractIncidentStatus.New, 1, a1.FirstSeenAt, a1.LastSeenAt, 5, null, 0));
        result.Items[1].SourceName.ShouldBe(payments.Name);
        result.Items.Single(item => item.Id == incidents["a3"].Id).Environment.ShouldBe("staging");
    }

    [Fact]
    public async Task EachFilter_KeepsOnlyMatchingIncidents_AndFiltersCombine()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (_, payments, incidents) = await ArrangeAsync(database);
        Task<List<string>> TitlesAsync(SearchIncidentsRequest request) => NamesAsync(database, incidents, request);

        (await TitlesAsync(new SearchIncidentsRequest { Statuses = ["New"] })).ShouldBe(["a1", "b1"]);
        (await TitlesAsync(new SearchIncidentsRequest { Statuses = ["Reviewed", "Muted"] })).ShouldBe(["a2", "a3"]);
        (await TitlesAsync(new SearchIncidentsRequest { Severities = ["Critical"] })).ShouldBe(["a2"]);
        (await TitlesAsync(new SearchIncidentsRequest { SourceIds = [payments.Id.ToString()] })).ShouldBe(["b1"]);
        (await TitlesAsync(new SearchIncidentsRequest { Endpoint = "post /api/orders" })).ShouldBe(["a1", "b1"]);
        (await TitlesAsync(new SearchIncidentsRequest { From = Iso(TestData.Now.AddHours(-2)) })).ShouldBe(["a1", "b1"]);
        (await TitlesAsync(new SearchIncidentsRequest { To = Iso(TestData.Now.AddHours(-2)) })).ShouldBe(["a2", "a3"]);
        (await TitlesAsync(new SearchIncidentsRequest { Statuses = ["New"], Severities = ["Error"], Endpoint = "POST /api/orders" }))
            .ShouldBe(["a1", "b1"]);
        (await TitlesAsync(new SearchIncidentsRequest { Statuses = ["Muted"], Severities = ["Critical"] })).ShouldBeEmpty();
    }

    [Fact]
    public async Task MostOccurrencesFirst_AndPagesSliceTheSameOrder()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (_, _, incidents) = await ArrangeAsync(database);

        (await NamesAsync(database, incidents, new SearchIncidentsRequest { Sort = "Occurrences" })).ShouldBe(["a2", "a1", "b1", "a3"]);
        var page = await SearchAsync(database, new SearchIncidentsRequest { PageSize = 3, Page = 2 });
        page.Items.ShouldHaveSingleItem().Id.ShouldBe(incidents["a3"].Id);
        (page.Page, page.PageSize, page.TotalCount, page.TotalPages).ShouldBe((2, 3, 4, 2));
    }

    [Fact]
    public async Task TheScope_LimitsEveryQuery()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (_, payments, incidents) = await ArrangeAsync(database);
        var onlyPayments = SourceScope.Only([payments.Id]);
        await using var context = database.CreateApplicationDbContext();
        var queries = new IncidentQueries(context);

        (await NamesAsync(database, incidents, new SearchIncidentsRequest(), onlyPayments)).ShouldBe(["b1"]);
        (await queries.FindAsync(incidents["a1"].Id, onlyPayments, Cancel)).ShouldBeNull();
        (await queries.EventsAsync(incidents["a1"].Id, onlyPayments, PageRequest.First, Cancel)).ShouldBeNull();
        (await queries.HistoryAsync(incidents["a2"].Id, onlyPayments, PageRequest.First, Cancel)).ShouldBeNull();
        (await queries.FindAsync(incidents["b1"].Id, onlyPayments, Cancel)).ShouldNotBeNull();
        (await queries.FindAsync(TestData.NewId(), SourceScope.All, Cancel)).ShouldBeNull();
        (await queries.EventsAsync(TestData.NewId(), SourceScope.All, PageRequest.First, Cancel)).ShouldBeNull();
        (await queries.HistoryAsync(TestData.NewId(), SourceScope.All, PageRequest.First, Cancel)).ShouldBeNull();
    }

    [Fact]
    public async Task Details_SayWhoChangedTheStatusLast_AndWhereItCanGoNext()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (orders, _, incidents) = await ArrangeAsync(database);
        await using var context = database.CreateApplicationDbContext();
        var queries = new IncidentQueries(context);

        var reviewed = await queries.FindAsync(incidents["a2"].Id, SourceScope.All, Cancel);
        var untouched = await queries.FindAsync(incidents["a1"].Id, SourceScope.All, Cancel);

        reviewed.ShouldNotBeNull();
        (reviewed.Status, reviewed.StatusVersion, reviewed.SourceName).ShouldBe((ContractIncidentStatus.Reviewed, 3, orders.Name));
        reviewed.StatusChangedBy.ShouldBe(new ChangedBy(TestData.Operator.UserId, TestData.Operator.DisplayName));
        reviewed.StatusChangedAt.ShouldBe(TestData.Now.AddHours(-3).AddMinutes(30));
        reviewed.LastReviewedAt.ShouldBe(reviewed.StatusChangedAt);
        reviewed.AllowedNextStatuses.ShouldBe([ContractIncidentStatus.Muted, ContractIncidentStatus.Reopened]);
        (untouched!.StatusChangedBy, untouched.StatusChangedAt).ShouldBe((null, null));
        untouched.AllowedNextStatuses.ShouldBe([ContractIncidentStatus.Reviewed, ContractIncidentStatus.Muted]);
    }

    [Fact]
    public async Task TheHistory_IsNewestFirst_WithWhoWhenAndTheNote()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (_, _, incidents) = await ArrangeAsync(database);
        await using var context = database.CreateApplicationDbContext();

        var history = await new IncidentQueries(context).HistoryAsync(incidents["a2"].Id, SourceScope.All, PageRequest.First, Cancel);
        var secondPage = await new IncidentQueries(context).HistoryAsync(incidents["a2"].Id, SourceScope.All, PageRequest.Create(2, 1).Value, Cancel);

        history.ShouldNotBeNull();
        history.Items.Select(item => (item.FromStatus, item.ToStatus, item.Note)).ShouldBe(
        [
            (ContractIncidentStatus.Muted, ContractIncidentStatus.Reviewed, "back on it"),
            (ContractIncidentStatus.New, ContractIncidentStatus.Muted, null),
        ]);
        history.Items[0].ChangedBy.ShouldBe(new ChangedBy(TestData.Operator.UserId, TestData.Operator.DisplayName));
        history.Items[0].ChangedAt.ShouldBe(TestData.Now.AddHours(-3).AddMinutes(30));
        (history.TotalCount, secondPage!.Items.ShouldHaveSingleItem().ToStatus).ShouldBe((2, ContractIncidentStatus.Muted));
    }

    [Fact]
    public async Task AnIncidentsEvents_AreItsOwn_NewestFirst_AndPaged()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var failure = TestData.FullEventDraft();
        await using (var context = database.CreateApplicationDbContext())
        {
            await new EventStore(context, new TransientFailureRetry(TimeProvider.System, NullLogger<TransientFailureRetry>.Instance)).StoreNewAsync(
            [
                TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("f1").Value, OccurredAt = TestData.Now.AddMinutes(-3) }),
                TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("f2").Value, OccurredAt = TestData.Now.AddMinutes(-1) }),
                TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("f3").Value, OccurredAt = TestData.Now.AddMinutes(-2) }),
                TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("other").Value, Endpoint = null }),
                TestData.Event(source.Id, TestData.EventDraft("plain")),
            ],
            Cancel);
        }

        await using var reading = database.CreateApplicationDbContext();
        var incident = await reading.Incidents.SingleAsync(item => item.Endpoint != null, Cancel);
        var queries = new IncidentQueries(reading);
        var events = await queries.EventsAsync(incident.Id, SourceScope.All, PageRequest.First, Cancel);
        var page = await queries.EventsAsync(incident.Id, SourceScope.All, PageRequest.Create(2, 2).Value, Cancel);

        events!.Items.Select(item => item.EventId).ShouldBe(["f2", "f3", "f1"]);
        events.Items.ShouldAllBe(item => item.IncidentId == incident.Id && item.HasException);
        (events.TotalCount, events.TotalPages, events.TotalCountCapped).ShouldBe((3, 1, false));
        (page!.Items.ShouldHaveSingleItem().EventId, page.TotalPages).ShouldBe(("f1", 2));
    }

    /// <summary>
    /// Four incidents: a1 (orders, New, Error, 5 occurrences, seen an hour ago), b1 (payments, New, Error, 2, two hours
    /// ago), a2 (orders, Muted then Reviewed, Critical, 10, three hours ago, other endpoint) and a3 (orders, staging,
    /// Muted, Warning, 1, 30 hours ago), by the names the tests use.
    /// </summary>
    private static async Task<(Domain.Sources.Source Orders, Domain.Sources.Source Payments, Dictionary<string, DomainIncident> Incidents)> ArrangeAsync(
        TestDatabase database)
    {
        var orders = await Seed.SaveAsync(database, TestData.Source(Seed.Unique("Orders")), Cancel);
        var payments = await Seed.SaveAsync(database, TestData.Source(Seed.Unique("Payments")), Cancel);
        var ordersEndpoint = Endpoint.Create("POST /api/orders").Value;

        var a1 = Incident(orders.Id, ordersEndpoint, EnvironmentName.Create("production").Value, Severity.Error, TestData.Now.AddHours(-6), 5, TestData.Now.AddHours(-1));
        var b1 = Incident(payments.Id, ordersEndpoint, EnvironmentName.None, Severity.Error, TestData.Now.AddHours(-7), 2, TestData.Now.AddHours(-2));
        var a2 = Incident(orders.Id, Endpoint.Create("GET /api/orders/{id}").Value, EnvironmentName.None, Severity.Critical, TestData.Now.AddDays(-2), 10, TestData.Now.AddHours(-3));
        var a3 = Incident(orders.Id, null, EnvironmentName.Create("staging").Value, Severity.Warning, TestData.Now.AddHours(-30), 1, TestData.Now.AddHours(-30));
        var muted = a2.ChangeStatus(DomainIncidentStatus.Muted, 1, TestData.Operator, null, TestData.NewId(), TestData.Now.AddHours(-4)).Value;
        var reviewed = a2.ChangeStatus(DomainIncidentStatus.Reviewed, 2, TestData.Operator, "back on it", TestData.NewId(), TestData.Now.AddHours(-3).AddMinutes(30)).Value;
        var mutedA3 = a3.ChangeStatus(DomainIncidentStatus.Muted, 1, TestData.Operator, null, TestData.NewId(), TestData.Now.AddHours(-29)).Value;

        await using var context = database.CreateApplicationDbContext();
        context.Incidents.AddRange(a1, b1, a2, a3);
        await context.SaveChangesAsync(Cancel);
        context.IncidentStatusChanges.AddRange(muted, reviewed, mutedA3);
        await context.SaveChangesAsync(Cancel);
        return (orders, payments, new Dictionary<string, DomainIncident> { ["a1"] = a1, ["b1"] = b1, ["a2"] = a2, ["a3"] = a3 });
    }

    /// <summary>An incident with <paramref name="occurrences"/> occurrences, last seen at <paramref name="lastSeen"/>.</summary>
    private static DomainIncident Incident(
        Guid sourceId, Endpoint? endpoint, EnvironmentName environment, Severity severity, DateTimeOffset firstSeen, int occurrences, DateTimeOffset lastSeen)
    {
        var incident = TestData.Incident(sourceId, endpoint: endpoint, environment: environment, severity: severity, occurredAt: firstSeen);
        for (var index = 1; index < occurrences; index++)
        {
            incident.RecordOccurrence(Severity.Information, index == occurrences - 1 ? lastSeen : firstSeen);
        }

        return incident;
    }

    private static string Iso(DateTimeOffset time) => time.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<Contracts.Common.PagedResponse<IncidentListItem>> SearchAsync(
        TestDatabase database, SearchIncidentsRequest request, SourceScope? scope = null)
    {
        var criteria = IncidentSearchCriteria.Parse(request);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);
        await using var context = database.CreateApplicationDbContext();
        return await new IncidentQueries(context).SearchAsync(criteria.Value, scope ?? SourceScope.All, Cancel);
    }

    /// <summary>The names of the listed incidents, in the order of the list.</summary>
    private static async Task<List<string>> NamesAsync(
        TestDatabase database, Dictionary<string, DomainIncident> incidents, SearchIncidentsRequest request, SourceScope? scope = null) =>
        NamesOf(await SearchAsync(database, request, scope), incidents);

    private static List<string> NamesOf(Contracts.Common.PagedResponse<IncidentListItem> result, Dictionary<string, DomainIncident> incidents) =>
        [.. result.Items.Select(item => incidents.Single(named => named.Value.Id == item.Id).Key)];
}

/// <summary>
/// A status change through the real handler, repository, unit of work and audit trail against PostgreSQL (ARCHITECTURE
/// 7.4): the incident, its history and the audit entry are stored together or not at all, and stale writers lose.
/// </summary>
public sealed class IncidentReviewTests(PostgresServerFixture server)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReview_StoresTheIncidentItsHistoryAndTheAudit_Together()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var incident = await ArrangeIncidentAsync(database);
        var person = Person(incident.SourceId);

        await using var context = database.CreateApplicationDbContext();
        var result = await Handler(context).HandleAsync(person, incident.Id, new ChangeIncidentStatusRequest("Reviewed", "Known issue", 1), Cancel);

        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        (result.Value.Status, result.Value.StatusVersion, result.Value.StatusChangedBy).ShouldBe(
            (ContractIncidentStatus.Reviewed, 2, new ChangedBy(person.Id, person.DisplayName)));
        await using var check = database.CreateApplicationDbContext();
        var stored = await check.Incidents.AsNoTracking().SingleAsync(Cancel);
        (stored.Status, stored.StatusVersion, stored.LastReviewedAt, stored.OccurrencesSinceReview).ShouldBe((DomainIncidentStatus.Reviewed, 2, TestData.Now, 0));
        var change = await check.IncidentStatusChanges.AsNoTracking().SingleAsync(Cancel);
        (change.FromStatus, change.ToStatus, change.ChangedByDisplay, change.Note).ShouldBe((DomainIncidentStatus.New, DomainIncidentStatus.Reviewed, person.DisplayName, "Known issue"));
        var audit = await check.AuditLog.AsNoTracking().SingleAsync(entry => entry.Action == AuditActions.IncidentStatusChanged, Cancel);
        (audit.TargetType, audit.TargetId, audit.ActorId, audit.Note).ShouldBe((AuditTargets.Incident, incident.Id.ToString(), person.Id.ToString(), "Known issue"));
        StoredRecordsJson(audit.Before).ShouldBe("""{"status": "New", "statusVersion": 1}""");
        StoredRecordsJson(audit.After).ShouldBe("""{"status": "Reviewed", "statusVersion": 2}""");
    }

    [Fact]
    public async Task TwoPeopleChangingTheSameIncident_TheSecondGetsAConflict_AndOnlyOneChangeIsKept()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var incident = await ArrangeIncidentAsync(database);
        await using var first = database.CreateApplicationDbContext();
        await using var second = database.CreateApplicationDbContext();
        var firstRepository = new IncidentRepository(first);
        var secondRepository = new IncidentRepository(second);
        var firstCopy = (await firstRepository.FindAsync(incident.Id, Cancel))!;
        var secondCopy = (await secondRepository.FindAsync(incident.Id, Cancel))!;

        firstRepository.AddStatusChange(firstCopy, firstCopy.ChangeStatus(DomainIncidentStatus.Reviewed, 1, TestData.Operator, null, TestData.NewId(), TestData.Now).Value);
        secondRepository.AddStatusChange(secondCopy, secondCopy.ChangeStatus(DomainIncidentStatus.Muted, 1, TestData.Operator, null, TestData.NewId(), TestData.Now).Value);
        var firstSave = await new UnitOfWork(first).SaveChangesAsync(Cancel);
        var secondSave = await new UnitOfWork(second).SaveChangesAsync(Cancel);

        firstSave.IsSuccess.ShouldBeTrue();
        secondSave.Error!.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);
        await using var check = database.CreateApplicationDbContext();
        (await check.Incidents.AsNoTracking().SingleAsync(Cancel)).Status.ShouldBe(DomainIncidentStatus.Reviewed);
        (await check.IncidentStatusChanges.CountAsync(Cancel)).ShouldBe(1);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused_AndNothingIsStored()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var incident = await ArrangeIncidentAsync(database);

        await using var context = database.CreateApplicationDbContext();
        var result = await Handler(context).HandleAsync(Person(incident.SourceId), incident.Id, new ChangeIncidentStatusRequest("Muted", null, 7), Cancel);

        result.Error!.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);
        await using var check = database.CreateApplicationDbContext();
        (await check.IncidentStatusChanges.CountAsync(Cancel)).ShouldBe(0);
        (await check.AuditLog.CountAsync(entry => entry.Action == AuditActions.IncidentStatusChanged, Cancel)).ShouldBe(0);
    }

    /// <summary>
    /// Ingestion counts an occurrence after the previous review while a person is reviewing the incident again: the new
    /// review resets the counter, even though the person's copy still said 0 (IncidentRepository writes it anyway).
    /// </summary>
    [Fact]
    public async Task AReview_ResetsTheCounter_EvenWhenIngestionCountedSinceTheIncidentWasRead()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var failure = TestData.FullEventDraft();
        await StoreAsync(database, TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("first").Value, OccurredAt = TestData.Now.AddHours(-5) }));
        await using (var context = database.CreateApplicationDbContext())
        {
            var incident = await context.Incidents.SingleAsync(Cancel);
            context.IncidentStatusChanges.Add(incident.ChangeStatus(DomainIncidentStatus.Reviewed, 1, TestData.Operator, null, TestData.NewId(), TestData.Now.AddHours(-4)).Value);
            context.IncidentStatusChanges.Add(incident.ChangeStatus(DomainIncidentStatus.Reopened, 2, TestData.Operator, null, TestData.NewId(), TestData.Now.AddHours(-3)).Value);
            await context.SaveChangesAsync(Cancel);
        }

        await using var reviewing = database.CreateApplicationDbContext();
        var repository = new IncidentRepository(reviewing);
        var copy = (await repository.FindAsync((await reviewing.Incidents.AsNoTracking().SingleAsync(Cancel)).Id, Cancel))!;
        copy.OccurrencesSinceReview.ShouldBe(0);
        await StoreAsync(database, TestData.Event(source.Id, failure with { ClientEventId = ClientEventId.Create("meanwhile").Value, OccurredAt = TestData.Now.AddHours(-2) }));
        repository.AddStatusChange(copy, copy.ChangeStatus(DomainIncidentStatus.Reviewed, 3, TestData.Operator, null, TestData.NewId(), TestData.Now).Value);
        (await new UnitOfWork(reviewing).SaveChangesAsync(Cancel)).IsSuccess.ShouldBeTrue();

        await using var check = database.CreateApplicationDbContext();
        var stored = await check.Incidents.AsNoTracking().SingleAsync(Cancel);
        (stored.OccurrenceCount, stored.OccurrencesSinceReview, stored.LastReviewedAt).ShouldBe((2, 0, TestData.Now));
    }

    private static ChangeIncidentStatusHandler Handler(PlatformDbContext context)
    {
        var clock = new FakeTimeProvider(TestData.Now);
        return new ChangeIncidentStatusHandler(
            new IncidentRepository(context), new IncidentQueries(context), new UnitOfWork(context), new AuditTrail(context, NoRequestContext.Instance, clock), clock);
    }

    private static async Task<DomainIncident> ArrangeIncidentAsync(TestDatabase database)
    {
        var source = await Seed.SourceAsync(database, Cancel);
        return await Seed.SaveAsync(database, TestData.Incident(source.Id), Cancel);
    }

    private static async Task StoreAsync(TestDatabase database, Event occurrence)
    {
        await using var context = database.CreateApplicationDbContext();
        await new EventStore(context, new TransientFailureRetry(TimeProvider.System, NullLogger<TransientFailureRetry>.Instance)).StoreNewAsync([occurrence], Cancel);
    }

    /// <summary><c>jsonb</c> as PostgreSQL writes it back (normalized spacing and key order).</summary>
    private static string? StoredRecordsJson(string? json) => json;

    private static SignedInUser Person(Guid sourceId) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Olivia Operator",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { Role.Operator },
        Permissions = PermissionCatalog.For([Role.Operator]),
        AllSources = false,
        SourceIds = new HashSet<Guid> { sourceId },
        MfaAuthenticated = false,
    };
}
