using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Administration;
using ObservabilityPlatform.Infrastructure.Events;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ContractErrorCategory = ObservabilityPlatform.Contracts.Events.ErrorCategory;
using ContractSeverity = ObservabilityPlatform.Contracts.Events.Severity;
using DomainErrorCategory = ObservabilityPlatform.Domain.Events.ErrorCategory;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.IntegrationTests.Events;

/// <summary>
/// Event search and details against PostgreSQL, as the application role (ARCHITECTURE section 7.5, D-048): the
/// half-open period, every filter alone and combined, both orders, paging with the total, and the source scope
/// applied to every query.
/// </summary>
public sealed class EventQueriesTests(PostgresServerFixture server)
{
    private static readonly DateTimeOffset From = TestData.Now.AddHours(-24);
    private static readonly DateTimeOffset To = TestData.Now;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSearch_CoversTheHalfOpenPeriod_NewestFirst_AndListsEveryField()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var full = TestData.Event(source.Id, TestData.FullEventDraft("evt-full") with { OccurredAt = To.AddMinutes(-10) });
        var atStart = Event(source.Id, "evt-start", From);
        var beforeStart = Event(source.Id, "evt-before", From.AddTicks(-10));
        var atEnd = Event(source.Id, "evt-end", To);
        // Same time: the ID breaks the tie. UUIDv7s made in one millisecond have no order, so these get their own times.
        var sameTimeFirst = TestData.Event(source.Id, Draft("evt-same-1", To.AddMinutes(-30)), Guid.CreateVersion7(TestData.Now.AddSeconds(1)));
        var sameTimeSecond = TestData.Event(source.Id, Draft("evt-same-2", To.AddMinutes(-30)), Guid.CreateVersion7(TestData.Now.AddSeconds(2)));
        await SaveAsync(database, full, atStart, beforeStart, atEnd, sameTimeFirst, sameTimeSecond);

        var response = await SearchAsync(database, new SearchEventsRequest { From = Iso(From), To = Iso(To) });

        response.Period.ShouldBe(new Contracts.Common.Period(From, To));
        response.Items.Select(item => item.EventId).ShouldBe(["evt-full", "evt-same-2", "evt-same-1", "evt-start"]);
        (response.TotalCount, response.TotalPages, response.Page, response.PageSize).ShouldBe((4L, 1L, 1, 50));

        var listed = response.Items[0];
        listed.ShouldBe(new EventListItem(
            full.Id,
            "evt-full",
            source.Id,
            source.Name,
            full.OccurredAt,
            full.ReceivedAt,
            ContractSeverity.Error,
            "production",
            "POST /api/orders",
            500,
            812.4,
            "Order creation failed",
            ContractErrorCategory.Database,
            "c0a8012e-7f3b-4d2a",
            null,
            HasException: true,
            "Npgsql.PostgresException",
            1));
        var minimal = response.Items[^1];
        (minimal.Environment, minimal.Endpoint, minimal.HttpStatus, minimal.DurationMs, minimal.Message).ShouldBe((null, null, null, null, null));
        (minimal.ErrorCategory, minimal.CorrelationId, minimal.HasException, minimal.ExceptionType).ShouldBe((null, null, false, null));
    }

    [Fact]
    public async Task EachFilter_KeepsOnlyTheEventsThatMatch_AndSeveralValuesOfOneFilterAddUp()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var orders = await Seed.SourceAsync(database, Cancel);
        var payments = await Seed.SourceAsync(database, Cancel);
        var time = To.AddHours(-1);
        await SaveAsync(
            database,
            Event(orders.Id, "info", time),
            Event(orders.Id, "warning", time, DomainSeverity.Warning),
            TestData.Event(orders.Id, Draft("error-db", time, DomainSeverity.Error) with
            {
                ErrorCategory = DomainErrorCategory.Database,
                Endpoint = Endpoint.Create("POST /api/orders/42").Value,
                CorrelationId = CorrelationId.Create("corr-1").Value,
            }),
            TestData.Event(orders.Id, Draft("critical-timeout", time, DomainSeverity.Critical) with
            {
                ErrorCategory = DomainErrorCategory.Timeout,
                Endpoint = Endpoint.Create("GET /api/orders").Value,
                CorrelationId = CorrelationId.Create("corr-1").Value,
            }),
            TestData.Event(payments.Id, Draft("payments-error", time, DomainSeverity.Error) with
            {
                ErrorCategory = DomainErrorCategory.ExternalService,
                Endpoint = Endpoint.Create("POST /api/orders/7").Value,
            }));

        (await EventIdsAsync(database, new SearchEventsRequest { Severities = ["Error", "critical"] }))
            .ShouldBe(["critical-timeout", "error-db", "payments-error"], ignoreOrder: true);
        (await EventIdsAsync(database, new SearchEventsRequest { Severities = ["Warning"] })).ShouldBe(["warning"]);
        (await EventIdsAsync(database, new SearchEventsRequest { ErrorCategories = ["Database", "ExternalService"] }))
            .ShouldBe(["error-db", "payments-error"], ignoreOrder: true);
        (await EventIdsAsync(database, new SearchEventsRequest { Endpoint = "post /api/Orders/99?retry=1" }))
            .ShouldBe(["error-db", "payments-error"], ignoreOrder: true);
        (await EventIdsAsync(database, new SearchEventsRequest { CorrelationId = "corr-1" }))
            .ShouldBe(["critical-timeout", "error-db"], ignoreOrder: true);
        (await EventIdsAsync(database, new SearchEventsRequest { SourceIds = [payments.Id.ToString()] })).ShouldBe(["payments-error"]);
        (await EventIdsAsync(database, new SearchEventsRequest { SourceIds = [payments.Id.ToString(), orders.Id.ToString()] }))
            .Count.ShouldBe(5);

        // Different filters must all match.
        (await EventIdsAsync(database, new SearchEventsRequest
        {
            Severities = ["Error", "Critical"],
            Endpoint = "POST /api/orders/{id}",
            SourceIds = [orders.Id.ToString()],
        })).ShouldBe(["error-db"]);
        (await EventIdsAsync(database, new SearchEventsRequest { Severities = ["Information"], CorrelationId = "corr-1" })).ShouldBeEmpty();
    }

    [Fact]
    public async Task Longest_PutsTheLongestDurationFirst_AndEventsWithoutADurationLast()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await SaveAsync(
            database,
            Timed(source.Id, "no-duration-old", To.AddHours(-3), null),
            Timed(source.Id, "fast", To.AddHours(-2), 12.5),
            Timed(source.Id, "no-duration-new", To.AddHours(-1), null),
            Timed(source.Id, "slow", To.AddHours(-5), 30_000),
            Timed(source.Id, "medium-old", To.AddHours(-6), 800),
            Timed(source.Id, "medium-new", To.AddHours(-4), 800),
            Timed(source.Id, "instant", To.AddMinutes(-1), 0));

        (await EventIdsAsync(database, new SearchEventsRequest { Sort = "longest" }))
            .ShouldBe(["slow", "medium-new", "medium-old", "fast", "instant", "no-duration-new", "no-duration-old"]);
        (await EventIdsAsync(database, new SearchEventsRequest { Sort = "Newest" }))
            .ShouldBe(["instant", "no-duration-new", "fast", "no-duration-old", "medium-new", "slow", "medium-old"]);
    }

    [Fact]
    public async Task Paging_ReturnsTheRequestedSlice_AndTheTotalOverEveryPage()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await SaveAsync(database, [.. Enumerable.Range(1, 7).Select(minutes => Event(source.Id, $"evt-{minutes}", To.AddMinutes(-minutes)))]);

        var second = await SearchAsync(database, new SearchEventsRequest { Page = 2, PageSize = 3 });
        var last = await SearchAsync(database, new SearchEventsRequest { Page = 3, PageSize = 3 });
        var beyond = await SearchAsync(database, new SearchEventsRequest { Page = 4, PageSize = 3 });

        second.Items.Select(item => item.EventId).ShouldBe(["evt-4", "evt-5", "evt-6"]);
        (second.Page, second.PageSize, second.TotalCount, second.TotalPages).ShouldBe((2, 3, 7L, 3L));
        last.Items.Select(item => item.EventId).ShouldBe(["evt-7"]);
        beyond.Items.ShouldBeEmpty();
        (beyond.TotalCount, beyond.TotalPages).ShouldBe((7L, 3L));
    }

    [Fact]
    public async Task TheTotal_IsExactUpToTheDepthCap_AndBeyondItSaysThatMoreMatch()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await AddMinimalEventsAsync(database, source.Id, EventSearchResponse.MaxTotalCount);

        var exact = await SearchAsync(database, new SearchEventsRequest());
        await AddMinimalEventsAsync(database, source.Id, 1);
        var capped = await SearchAsync(database, new SearchEventsRequest());
        var deepest = await SearchAsync(database, new SearchEventsRequest { Page = 50, PageSize = 200 });

        (exact.TotalCount, exact.TotalPages, exact.TotalCountCapped).ShouldBe((10_000L, 200L, false));
        (capped.TotalCount, capped.TotalPages, capped.TotalCountCapped).ShouldBe((10_000L, 200L, true));
        deepest.Items.Count.ShouldBe(200);
        (deepest.TotalPages, deepest.TotalCountCapped).ShouldBe((50L, true));
    }

    [Fact]
    public async Task TheScope_LimitsEverySearchAndEveryLookup()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var visible = await Seed.SourceAsync(database, Cancel);
        var hidden = await Seed.SourceAsync(database, Cancel);
        var mine = Event(visible.Id, "mine", To.AddMinutes(-5));
        var theirs = Event(hidden.Id, "theirs", To.AddMinutes(-4));
        await SaveAsync(database, mine, theirs);
        var onlyVisible = SourceScope.Only([visible.Id]);
        var nothing = SourceScope.Only([]);

        (await EventIdsAsync(database, new SearchEventsRequest(), onlyVisible)).ShouldBe(["mine"]);
        (await SearchAsync(database, new SearchEventsRequest(), onlyVisible)).TotalCount.ShouldBe(1);
        (await EventIdsAsync(database, new SearchEventsRequest(), nothing)).ShouldBeEmpty();
        (await EventIdsAsync(database, new SearchEventsRequest(), SourceScope.All)).ShouldBe(["theirs", "mine"]);

        // A source filter never widens the scope, even if a caller skipped the check.
        (await EventIdsAsync(database, new SearchEventsRequest { SourceIds = [hidden.Id.ToString()] }, onlyVisible)).ShouldBeEmpty();

        await using var context = database.CreateApplicationDbContext();
        var queries = new EventQueries(context);
        (await queries.FindAsync(theirs.Id, onlyVisible, Cancel)).ShouldBeNull();
        (await queries.FindAsync(mine.Id, nothing, Cancel)).ShouldBeNull();
        (await queries.FindAsync(mine.Id, onlyVisible, Cancel))!.Event.Id.ShouldBe(mine.Id);
        (await queries.FindAsync(theirs.Id, SourceScope.All, Cancel))!.Event.Id.ShouldBe(theirs.Id);
    }

    [Fact]
    public async Task Find_LoadsTheWholeEvent_WithTheCurrentNameOfItsSource()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var full = TestData.Event(source.Id, TestData.FullEventDraft("evt-full"));
        await SaveAsync(database, full);
        await using var context = database.CreateApplicationDbContext();
        var queries = new EventQueries(context);

        var found = await queries.FindAsync(full.Id, SourceScope.All, Cancel);
        var missing = await queries.FindAsync(TestData.NewId(), SourceScope.All, Cancel);

        found.ShouldNotBeNull();
        found.SourceName.ShouldBe(source.Name);
        found.Event.ShouldHaveSameStateAs(full);
        missing.ShouldBeNull();
    }

    [Fact]
    public async Task TheSourceDirectory_KnowsRegisteredSources_WhateverTheirStatus()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var active = await Seed.SourceAsync(database, Cancel);
        var revoked = TestData.Source(Seed.Unique("Revoked"));
        revoked.Revoke(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(database, revoked, Cancel);
        var unknown = TestData.NewId();
        await using var context = database.CreateApplicationDbContext();
        var directory = new SourceDirectory(context);

        (await directory.FindExistingAsync([active.Id, revoked.Id, unknown], Cancel)).ShouldBe([active.Id, revoked.Id], ignoreOrder: true);
        (await directory.FindExistingAsync([], Cancel)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheVisibleSources_AreTheScopesSources_ByNameIgnoringCase_WithTheirStatus()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var beta = TestData.Source("beta Payments");
        var alpha = TestData.Source("Alpha Orders");
        var gamma = TestData.Source("Gamma Inventory");
        gamma.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        foreach (var source in new[] { beta, alpha, gamma })
        {
            await Seed.SaveAsync(database, source, Cancel);
        }
        await using var context = database.CreateApplicationDbContext();
        var directory = new SourceDirectory(context);

        var everything = await directory.ListVisibleAsync(SourceScope.All, PageRequest.First, Cancel);
        var some = await directory.ListVisibleAsync(SourceScope.Only([gamma.Id, beta.Id]), PageRequest.First, Cancel);
        var none = await directory.ListVisibleAsync(SourceScope.Only([]), PageRequest.First, Cancel);
        var secondPage = await directory.ListVisibleAsync(SourceScope.All, PageRequest.Create(2, 2).Value, Cancel);

        everything.Items.ShouldBe(
        [
            new VisibleSource(alpha.Id, "Alpha Orders", SourceStatus.Active),
            new VisibleSource(beta.Id, "beta Payments", SourceStatus.Active),
            new VisibleSource(gamma.Id, "Gamma Inventory", SourceStatus.Disabled),
        ]);
        (everything.TotalCount, everything.TotalPages).ShouldBe((3, 1));
        some.Items.Select(source => source.Id).ShouldBe([beta.Id, gamma.Id]);
        (none.Items.Count, none.TotalCount).ShouldBe((0, 0));
        (secondPage.Items.ShouldHaveSingleItem().Id, secondPage.Page, secondPage.TotalPages).ShouldBe((gamma.Id, 2, 2));
    }

    private static string Iso(DateTimeOffset time) => time.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    private static EventDraft Draft(string eventId, DateTimeOffset occurredAt, DomainSeverity severity = DomainSeverity.Information) =>
        TestData.EventDraft(eventId, severity) with { OccurredAt = occurredAt };

    private static Event Event(Guid sourceId, string eventId, DateTimeOffset occurredAt, DomainSeverity severity = DomainSeverity.Information) =>
        TestData.Event(sourceId, Draft(eventId, occurredAt, severity));

    private static Event Timed(Guid sourceId, string eventId, DateTimeOffset occurredAt, double? durationMs) =>
        TestData.Event(sourceId, Draft(eventId, occurredAt) with { DurationMs = durationMs });

    /// <summary>Plain events one second apart, ending a minute before the test's "now", written in one statement.</summary>
    private static Task AddMinimalEventsAsync(TestDatabase database, Guid sourceId, int count) =>
        Sql.ExecuteAsync(
            database.OwnerConnectionString,
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $$"""
                INSERT INTO events (id, source_id, client_event_id, occurred_at, received_at, severity, environment, attributes, redaction_count)
                SELECT uuidv7(), '{{sourceId}}', 'bulk-' || gen_random_uuid(), '{{Iso(To)}}'::timestamptz - interval '1 minute' - n * interval '1 second',
                       '{{Iso(To)}}'::timestamptz, 0, '', '{}', 0
                FROM generate_series(1, {{count}}) AS n
                """),
            Cancel);

    private static async Task SaveAsync(TestDatabase database, params IEnumerable<Event> events)
    {
        await using var context = database.CreateApplicationDbContext();
        context.Events.AddRange(events);
        await context.SaveChangesAsync(Cancel);
    }

    /// <summary>Searches as the API would, with every source in scope unless told otherwise; the period defaults to the test's day.</summary>
    private static async Task<EventSearchResponse> SearchAsync(TestDatabase database, SearchEventsRequest request, SourceScope? scope = null)
    {
        var criteria = EventSearchCriteria.Parse(request with { From = request.From ?? Iso(From), To = request.To ?? Iso(To) }, TestData.Now);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);
        await using var context = database.CreateApplicationDbContext();
        return await new EventQueries(context).SearchAsync(criteria.Value, scope ?? SourceScope.All, Cancel);
    }

    private static async Task<List<string>> EventIdsAsync(TestDatabase database, SearchEventsRequest request, SourceScope? scope = null) =>
        [.. (await SearchAsync(database, request, scope)).Items.Select(item => item.EventId)];
}
