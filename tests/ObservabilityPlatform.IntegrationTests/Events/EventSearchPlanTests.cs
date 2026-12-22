using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Infrastructure.Events;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Events;

/// <summary>
/// Classes that load the database heavily run alone, after the others: seeding tens of thousands of events next to the
/// parallel classes starved them of CPU until their connections timed out (IS-025).
/// </summary>
[CollectionDefinition(nameof(HeavyDatabaseWork), DisableParallelization = true)]
public sealed class HeavyDatabaseWork;

/// <summary>A database filled once by the development seed script, with fresh statistics.</summary>
public sealed class SeededEventsFixture(PostgresServerFixture server) : IAsyncLifetime
{
    public const int Events = 60_000;
    public const int Days = 30;

    private TestDatabase? _database;

    public TestDatabase Database => _database ?? throw new InvalidOperationException("The database is created in InitializeAsync.");

    public async ValueTask InitializeAsync()
    {
        _database = await server.CreateDatabaseAsync();
        await SeedScript.RunAsync(_database.OwnerConnectionString, Events, Days, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}

/// <summary>
/// The seed script produces what the platform itself would store (D-049), and the event search uses an index for its
/// common shapes on that data (Step 5, ARCHITECTURE section 6.1). The plans are those of the exact SQL that EF Core
/// sends, with its parameter values. A count over most of the table may scan it; a page of results never does.
/// </summary>
[Collection(nameof(HeavyDatabaseWork))]
public sealed class EventSearchPlanTests(SeededEventsFixture seeded) : IClassFixture<SeededEventsFixture>
{
    private const string TimeIndex = "ix_events_occurred_at_id";
    private const string EndpointIndex = "ix_events_endpoint_occurred_at";
    private const string SeverityIndex = "ix_events_severity_occurred_at";
    private const string CategoryIndex = "ix_events_error_category_occurred_at";
    private const string DurationIndex = "ix_events_duration_sort_occurred_at_id";

    private static readonly IReadOnlyDictionary<string, PlanCase> Cases = new Dictionary<string, PlanCase>(StringComparer.Ordinal)
    {
        ["the default: last 24 hours, newest first"] = new(new PlanSearch(), [TimeIndex], CountUsesAnIndex: true),
        ["errors and critical failures of the last 24 hours"] =
            new(new PlanSearch { Severities = ["Error", "Critical"] }, [SeverityIndex, TimeIndex], CountUsesAnIndex: true),
        ["database errors of the last 24 hours"] =
            new(new PlanSearch { ErrorCategories = ["Database"] }, [CategoryIndex, TimeIndex], CountUsesAnIndex: true),
        ["the newest page of 30 days"] = new(new PlanSearch { Days = 30 }, [TimeIndex], CountUsesAnIndex: false),

        // A busy endpoint fills a page quickly while walking the time index; a rare one is found through its own index.
        ["a busy endpoint over 30 days"] =
            new(new PlanSearch { Days = 30, Endpoint = "POST /api/payments/{id}/refunds" }, [EndpointIndex, TimeIndex], CountUsesAnIndex: true),
        ["a rare endpoint over 30 days"] =
            new(new PlanSearch { Days = 30, Endpoint = "GET /api/never-called" }, [EndpointIndex], CountUsesAnIndex: true),
        ["one correlation ID over 30 days"] =
            new(new PlanSearch { Days = 30, CorrelationId = "corr-unknown-activity" }, ["ix_events_correlation_id"], CountUsesAnIndex: true),
        ["one source of the last 24 hours"] =
            new(new PlanSearch { SourceIds = [SeedScript.SourceIds[2].ToString()] }, AcceptedIndexes: [], CountUsesAnIndex: true),
        ["longest first in the last 24 hours"] = new(new PlanSearch { Sort = "Longest" }, AcceptedIndexes: [], CountUsesAnIndex: true),
        ["longest first over 30 days"] = new(new PlanSearch { Days = 30, Sort = "Longest" }, [DurationIndex], CountUsesAnIndex: false),
        ["critical failures over 30 days"] =
            new(new PlanSearch { Days = 30, Severities = ["Critical"] }, [SeverityIndex, TimeIndex], CountUsesAnIndex: true),
        ["a category that never occurs, over 30 days"] =
            new(new PlanSearch { Days = 30, ErrorCategories = ["Authentication"] }, [CategoryIndex], CountUsesAnIndex: true),
    };

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task EverySearch_ReadsItsPageThroughAnIndex(string caseName)
    {
        var plan = Cases[caseName];
        foreach (var scope in new[] { SourceScope.All, SourceScope.Only(SeedScript.SourceIds.Take(2)) })
        {
            var (count, page) = await ExplainSearchAsync(plan.Request, scope);

            page.ScansSequentially("events").ShouldBeFalse(page.ToString());
            if (plan.AcceptedIndexes.Count > 0 && scope.AllSources)
            {
                page.Indexes.Intersect(plan.AcceptedIndexes).ShouldNotBeEmpty(page.ToString());
            }

            // The count stops one past the cap (D-051), so even a scan of the table reads a bounded number of rows.
            count.Nodes[0].NodeType.ShouldBe("Aggregate", count.ToString());
            count.Nodes.ShouldContain(node => node.NodeType == "Limit", count.ToString());
            if (plan.CountUsesAnIndex)
            {
                count.ScansSequentially("events").ShouldBeFalse(count.ToString());
            }
        }
    }

    /// <summary>
    /// Filters combined with a scope or with each other are checked inside the index (D-068): neither the count nor the
    /// search for the page's IDs reads events that don't match. Reading them took 30 seconds at ten million events.
    /// </summary>
    [Theory]
    [InlineData("GET /api/never-called", null, null, new[] { EndpointIndex })]
    [InlineData("POST /api/orders", "Information", null, new[] { EndpointIndex })]
    [InlineData(null, "Critical", "Database", new[] { CategoryIndex, SeverityIndex })]
    [InlineData(null, null, "Authentication", new[] { CategoryIndex })]
    public async Task CombinedFilters_AreCheckedInsideTheIndex(string? endpoint, string? severity, string? category, string[] indexes)
    {
        var request = new PlanSearch
        {
            Days = 30,
            Endpoint = endpoint,
            Severities = severity is null ? null : [severity],
            ErrorCategories = category is null ? null : [category],
        };

        var (count, page) = await ExplainSearchAsync(request, SourceScope.Only([SeedScript.SourceIds[1]]));

        count.Nodes.ShouldContain(node => node.NodeType == "Index Only Scan" && indexes.Contains(node.Index), count.ToString());
        page.Nodes.Where(node => node.Index is not null && node.Index != "pk_events" && !node.Index.Contains("sources", StringComparison.Ordinal))
            .ShouldAllBe(node => node.NodeType == "Index Only Scan", page.ToString());
    }

    [Fact]
    public async Task OneEvent_IsReadByItsPrimaryKey()
    {
        var capture = new CapturedCommands();
        await using (var context = CreateContext(capture))
        {
            var id = await context.Events.Select(occurrence => occurrence.Id).FirstAsync(Cancel);
            capture.Clear();
            (await new EventQueries(context).FindAsync(id, SourceScope.Only(SeedScript.SourceIds), Cancel)).ShouldNotBeNull();
        }

        var plan = await capture.Commands.ShouldHaveSingleItem().ExplainAsync(seeded.Database.OwnerConnectionString, Cancel);
        plan.ScansSequentially("events").ShouldBeFalse(plan.ToString());
        plan.Indexes.ShouldContain("pk_events", plan.ToString());
    }

    [Fact]
    public async Task TheSeed_StoresWhatThePlatformWouldStore()
    {
        await using var context = seeded.Database.CreateApplicationDbContext();
        var events = await context.Events.AsNoTracking().OrderBy(occurrence => occurrence.Id).Take(5_000).ToListAsync(Cancel);
        var sources = await context.Sources.AsNoTracking().Select(source => source.Id).ToListAsync(Cancel);

        (await context.Events.LongCountAsync(Cancel)).ShouldBe(SeededEventsFixture.Events);
        sources.ShouldBe(SeedScript.SourceIds, ignoreOrder: true);
        events.ShouldContain(occurrence => occurrence.Exception != null);
        events.ShouldContain(occurrence => occurrence.Endpoint == null);
        events.ShouldContain(occurrence => occurrence.RedactionCount > 0);
        foreach (var occurrence in events)
        {
            ClientEventId.Create(occurrence.ClientEventId.Value).IsSuccess.ShouldBeTrue();
            Enum.IsDefined(occurrence.Severity).ShouldBeTrue();
            occurrence.ReceivedAt.ShouldBeGreaterThanOrEqualTo(occurrence.OccurredAt);
            occurrence.Id.Version.ShouldBe(7);
            if (occurrence.Endpoint is { } endpoint)
            {
                Endpoint.Create(endpoint.Value).Value.ShouldBe(endpoint);
            }

            if (occurrence.CorrelationId is { } correlationId)
            {
                CorrelationId.Create(correlationId.Value).IsSuccess.ShouldBeTrue();
            }

            if (occurrence.Exception is { } exception)
            {
                // The fingerprint the script computed in SQL is the one the platform computes (D-014).
                occurrence.Fingerprint.ShouldBe(occurrence.Signature!.Fingerprint);
                ExceptionDetails.Create(exception.Type, exception.Message, exception.StackTrace, exception.Location).Value.ShouldBe(exception);
                occurrence.Severity.IsFailure().ShouldBeTrue();
            }
            else
            {
                occurrence.Fingerprint.ShouldBeNull();
            }

            occurrence.Attributes.Keys.ShouldAllBe(key => Event.IsValidAttributeKey(key));
        }
    }

    /// <summary>The seed groups its exception events into incidents exactly as ingestion and the domain model would (D-054).</summary>
    [Fact]
    public async Task TheSeedsIncidents_AreWhatTheDomainModelBuildsFromItsEvents()
    {
        await using var context = seeded.Database.CreateApplicationDbContext();
        var incidents = await context.Incidents.AsNoTracking().ToListAsync(Cancel);
        var failures = await context.Events.AsNoTracking().Where(occurrence => occurrence.Fingerprint != null).ToListAsync(Cancel);

        failures.ShouldNotBeEmpty();
        failures.ShouldAllBe(occurrence => occurrence.IncidentId != null);
        var groups = failures.GroupBy(occurrence => (occurrence.SourceId, Environment: occurrence.Environment.Value, Fingerprint: occurrence.Fingerprint!.Value)).ToList();
        incidents.Count.ShouldBe(groups.Count);
        foreach (var group in groups)
        {
            var first = group.MinBy(occurrence => occurrence.OccurredAt)!;
            var expected = Incident.Open(Guid.Empty, first.SourceId, first.Environment, first.Signature!, first.Severity, first.OccurredAt);
            foreach (var later in group.Where(occurrence => occurrence.Id != first.Id))
            {
                expected.RecordOccurrence(later.Severity, later.OccurredAt);
            }

            var incident = incidents.Single(candidate => candidate.SourceId == group.Key.SourceId
                && candidate.Environment.Value == group.Key.Environment && candidate.Fingerprint.Value == group.Key.Fingerprint);
            incident.ShouldHaveSameStateAs(expected, nameof(Incident.Id));
            incident.Id.Version.ShouldBe(7);
            group.ShouldAllBe(occurrence => occurrence.IncidentId == incident.Id);
        }
    }

    private async Task<(QueryPlan Count, QueryPlan Page)> ExplainSearchAsync(PlanSearch request, SourceScope scope)
    {
        var now = DateTimeOffset.UtcNow;
        var criteria = EventSearchCriteria.Parse(
            request.ToRequest() with { From = Iso(now.AddDays(-request.Days)), To = Iso(now) }, now);
        criteria.IsSuccess.ShouldBeTrue(criteria.Error?.Message);

        var capture = new CapturedCommands();
        await using (var context = CreateContext(capture))
        {
            await new EventQueries(context).SearchAsync(criteria.Value, scope, Cancel);
        }

        capture.Commands.Count.ShouldBe(2);
        var connection = seeded.Database.OwnerConnectionString;
        return (await capture.Commands[0].ExplainAsync(connection, Cancel), await capture.Commands[1].ExplainAsync(connection, Cancel));
    }

    private PlatformDbContext CreateContext(CapturedCommands capture)
    {
        var builder = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextFactory.Configure(builder, seeded.Database.ApplicationConnectionString);
        builder.AddInterceptors(capture);
        return new PlatformDbContext(builder.Options);
    }

    private static string Iso(DateTimeOffset time) => time.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A search over the last <see cref="Days"/> days.</summary>
    private sealed record PlanSearch
    {
        public int Days { get; init; } = 1;

        public IReadOnlyList<string>? Severities { get; init; }

        public IReadOnlyList<string>? ErrorCategories { get; init; }

        public IReadOnlyList<string>? SourceIds { get; init; }

        public string? Endpoint { get; init; }

        public string? CorrelationId { get; init; }

        public string? Sort { get; init; }

        public Contracts.Events.SearchEventsRequest ToRequest() => new()
        {
            Severities = Severities,
            ErrorCategories = ErrorCategories,
            SourceIds = SourceIds,
            Endpoint = Endpoint,
            CorrelationId = CorrelationId,
            Sort = Sort,
        };
    }

    /// <summary>The page must be read through one of <paramref name="AcceptedIndexes"/> (any index when empty).</summary>
    private sealed record PlanCase(PlanSearch Request, IReadOnlyList<string> AcceptedIndexes, bool CountUsesAnIndex);
}
