using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Infrastructure.Ingestion;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.IntegrationTests.Ingestion;

/// <summary>
/// Grouping newly stored exception events into incidents inside the ingestion transaction (spec F4, ARCHITECTURE 7.1,
/// D-054): the SQL upsert gives exactly what the domain model gives, counts only events stored now, never changes a
/// status (D-002), and stays exact and deadlock-free when submissions run at the same time.
/// </summary>
public sealed class IncidentUpsertTests : IDisposable
{
    private readonly PostgresServerFixture _server;
    private readonly CapturedLogs _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public IncidentUpsertTests(PostgresServerFixture server)
    {
        _server = server;
        _loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _loggerFactory.Dispose();

    [Fact]
    public async Task ANewFailure_OpensAnIncident_AsTheDomainWould_AndLinksTheEvent()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var failure = TestData.Event(source.Id, TestData.FullEventDraft("evt-1"));
        var plain = TestData.Event(source.Id, TestData.EventDraft("evt-2"));

        await StoreAsync(database, [failure, plain]);

        var incident = (await IncidentsAsync(database)).ShouldHaveSingleItem();
        var expected = Incident.Open(incident.Id, source.Id, failure.Environment, failure.Signature!, failure.Severity, failure.OccurredAt);
        incident.ShouldHaveSameStateAs(expected);
        incident.Title.ShouldBe("PostgresException at Orders.OrderService.CreateAsync (POST /api/orders)");
        (await IncidentOfAsync(database, failure.Id)).ShouldBe(incident.Id);
        (await IncidentOfAsync(database, plain.Id)).ShouldBeNull();
    }

    [Fact]
    public async Task EachKey_HasItsOwnIncident_WhileLineNumbersAndMessagesDontMatter()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var orders = await Seed.SourceAsync(database, Cancel);
        var payments = await Seed.SaveAsync(database, TestData.Source(Seed.Unique("Payments")), Cancel);
        var baseline = TestData.FullEventDraft();

        await StoreAsync(database,
        [
            TestData.Event(orders.Id, baseline with { ClientEventId = Id("a") }),
            TestData.Event(orders.Id, baseline with { ClientEventId = Id("b"), Exception = TestData.Exception(line: 99) }),
            TestData.Event(orders.Id, baseline with { ClientEventId = Id("c"), Environment = EnvironmentName.Create("staging").Value }),
            TestData.Event(orders.Id, baseline with { ClientEventId = Id("d"), Endpoint = Endpoint.Create("POST /api/refunds").Value }),
            TestData.Event(orders.Id, baseline with { ClientEventId = Id("e"), Exception = TestData.Exception("System.TimeoutException") }),
            TestData.Event(payments.Id, baseline with { ClientEventId = Id("f") }),
        ]);

        var incidents = await IncidentsAsync(database);
        incidents.Select(incident => incident.OccurrenceCount).Order().ShouldBe([1, 1, 1, 1, 2]);
        var shared = incidents.Single(incident => incident.OccurrenceCount == 2);
        (shared.SourceId, shared.Environment.Value, shared.Endpoint!.Value, shared.ExceptionType)
            .ShouldBe((orders.Id, "production", "POST /api/orders", "Npgsql.PostgresException"));
    }

    /// <summary>
    /// Random submissions (with duplicates, events without an exception, and occurrences older than the first one) and
    /// reviews in between: after each submission every incident equals the one the domain model builds from the events
    /// that were stored.
    /// </summary>
    [Fact]
    public async Task EverySubmission_UpdatesIncidents_ExactlyAsTheDomainModelWould()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var random = new Random(6061);
        EventDraft[] kinds =
        [
            TestData.FullEventDraft(),
            TestData.FullEventDraft() with { Environment = EnvironmentName.None },
            TestData.FullEventDraft() with { Exception = TestData.Exception("System.TimeoutException"), Endpoint = null },
        ];
        var expected = new Dictionary<string, Incident>(StringComparer.Ordinal);
        var sent = new List<Event>();
        var reviewAt = TestData.Now.AddHours(-10);

        for (var round = 0; round < 30; round++)
        {
            var submission = new List<Event>();
            for (var index = random.Next(1, 9); index > 0; index--)
            {
                if (sent.Count > 0 && random.Next(5) == 0)
                {
                    submission.Add(sent[random.Next(sent.Count)]);
                    continue;
                }

                var draft = random.Next(6) == 0 ? TestData.EventDraft() : kinds[random.Next(kinds.Length)];
                var occurrence = TestData.Event(source.Id, draft with
                {
                    ClientEventId = Id($"r{round}-{index}"),
                    Severity = (Severity)random.Next(4),
                    OccurredAt = TestData.Now.AddMinutes(-random.Next(0, 660)),
                });
                submission.Add(occurrence);
                sent.Add(occurrence);
            }

            List<Event> distinct = [.. submission.DistinctBy(occurrence => occurrence.ClientEventId.Value)];
            var stored = await StoreAsync(database, distinct);
            foreach (var occurrence in distinct.Where(occurrence => stored.Contains(occurrence.Id) && occurrence.Fingerprint is not null))
            {
                var key = KeyOf(occurrence);
                if (expected.TryGetValue(key, out var incident))
                {
                    incident.RecordOccurrence(occurrence.Severity, occurrence.OccurredAt);
                }
                else
                {
                    expected[key] = Incident.Open(Guid.Empty, source.Id, occurrence.Environment, occurrence.Signature!, occurrence.Severity, occurrence.OccurredAt);
                }
            }

            if (round % 7 == 3)
            {
                reviewAt = reviewAt.AddHours(2);
                await ReviewEverythingAsync(database, expected, reviewAt);
            }

            var actual = await IncidentsAsync(database);
            actual.Count.ShouldBe(expected.Count);
            foreach (var incident in actual)
            {
                incident.ShouldHaveSameStateAs(expected[KeyOf(incident)], nameof(Incident.Id));
            }
        }

        expected.Values.ShouldContain(incident => incident.OccurrencesSinceReview > 0, "the scenario must count occurrences after a review");
        expected.Values.ShouldContain(incident => incident.OccurrencesSinceReview < incident.OccurrenceCount && incident.LastReviewedAt != null);
    }

    [Fact]
    public async Task AfterAReview_OnlyLaterOccurrencesCount_AndTheStatusStays()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var draft = TestData.FullEventDraft();
        await StoreAsync(database, [TestData.Event(source.Id, draft with { ClientEventId = Id("first"), OccurredAt = TestData.Now.AddHours(-5) })]);
        var reviewedAt = TestData.Now.AddHours(-3);
        await ChangeStatusAsync(database, IncidentStatus.Reviewed, reviewedAt);

        await StoreAsync(database,
        [
            TestData.Event(source.Id, draft with { ClientEventId = Id("late-report"), OccurredAt = reviewedAt.AddMinutes(-1) }),
            TestData.Event(source.Id, draft with { ClientEventId = Id("after-1"), OccurredAt = reviewedAt.AddMinutes(1) }),
            TestData.Event(source.Id, draft with { ClientEventId = Id("after-2"), OccurredAt = TestData.Now.AddMinutes(-1), Severity = Severity.Critical }),
        ]);

        var incident = (await IncidentsAsync(database)).ShouldHaveSingleItem();
        (incident.Status, incident.StatusVersion, incident.LastReviewedAt).ShouldBe((IncidentStatus.Reviewed, 2, reviewedAt));
        (incident.OccurrenceCount, incident.OccurrencesSinceReview, incident.Severity).ShouldBe((4, 2, Severity.Critical));
        (incident.FirstSeenAt, incident.LastSeenAt).ShouldBe((TestData.Now.AddHours(-5), TestData.Now.AddMinutes(-1)));
    }

    [Fact]
    public async Task Duplicates_AndEventsWithoutAnException_NeverChangeAnIncident()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var failure = TestData.Event(source.Id, TestData.FullEventDraft("evt-1"));
        await StoreAsync(database, [failure]);
        var before = (await IncidentsAsync(database)).ShouldHaveSingleItem();

        var again = TestData.Event(source.Id, TestData.FullEventDraft("evt-1") with { Severity = Severity.Critical, OccurredAt = TestData.Now });
        await StoreAsync(database, [again, TestData.Event(source.Id, TestData.EventDraft("evt-plain", Severity.Critical))]);

        (await IncidentsAsync(database)).ShouldHaveSingleItem().ShouldHaveSameStateAs(before);
        (await IncidentOfAsync(database, again.Id)).ShouldBeNull("the duplicate was never stored");
    }

    /// <summary>
    /// Six submissions at once, each with its own 60 failures plus 20 that every submission sends, spread over three
    /// incidents in a random order: each incident counts every distinct failure exactly once, and nothing deadlocks.
    /// </summary>
    [Fact]
    public async Task ConcurrentSubmissions_GiveExactCounts_WithoutDeadlocks()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        EventDraft[] kinds =
        [
            TestData.FullEventDraft(),
            TestData.FullEventDraft() with { Endpoint = Endpoint.Create("GET /api/orders/{id}").Value },
            TestData.FullEventDraft() with { Exception = TestData.Exception("System.TimeoutException") },
        ];
        EventDraft Draft(string eventId) => kinds[Math.Abs(StringComparer.Ordinal.GetHashCode(eventId)) % kinds.Length] with { ClientEventId = Id(eventId) };
        var shared = Enumerable.Range(0, 20).Select(index => $"shared-{index}").ToList();
        var submissions = Enumerable.Range(0, 6)
            .Select(submission => Enumerable.Range(0, 60).Select(index => $"s{submission}-{index}").Concat(shared)
                .OrderBy(_ => Random.Shared.Next())
                .Select(eventId => TestData.Event(source.Id, Draft(eventId)))
                .ToList())
            .ToList();

        await Task.WhenAll(submissions.Select(async submission =>
        {
            await using var context = database.CreateApplicationDbContext();
            await Store(context).StoreNewAsync(submission, Cancel);
        }));

        var expectedCounts = submissions.SelectMany(submission => submission)
            .DistinctBy(occurrence => occurrence.ClientEventId.Value)
            .GroupBy(KeyOf)
            .ToDictionary(group => group.Key, group => (long)group.Count(), StringComparer.Ordinal);
        var incidents = await IncidentsAsync(database);
        incidents.ToDictionary(KeyOf, incident => incident.OccurrenceCount, StringComparer.Ordinal).ShouldBe(expectedCounts, ignoreOrder: true);
        incidents.Sum(incident => incident.OccurrenceCount).ShouldBe(380);
        (await Sql.QueryAsync(database.OwnerConnectionString, "SELECT count(*) FROM events WHERE incident_id IS NULL", Cancel)).ShouldBe(["0"]);
        _logs.Lines.ShouldBeEmpty("no submission needed a retry");
    }

    private static ClientEventId Id(string value) => ClientEventId.Create(value).Value;

    private static string KeyOf(Event occurrence) => $"{occurrence.SourceId}|{occurrence.Environment.Value}|{occurrence.Fingerprint!.Value}";

    private static string KeyOf(Incident incident) => $"{incident.SourceId}|{incident.Environment.Value}|{incident.Fingerprint.Value}";

    private EventStore Store(PlatformDbContext context) =>
        new(context, new TransientFailureRetry(TimeProvider.System, _loggerFactory.CreateLogger<TransientFailureRetry>()));

    private async Task<IReadOnlySet<Guid>> StoreAsync(TestDatabase database, IReadOnlyList<Event> events)
    {
        await using var context = database.CreateApplicationDbContext();
        return await Store(context).StoreNewAsync(events, Cancel);
    }

    private static async Task<List<Incident>> IncidentsAsync(TestDatabase database)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.Incidents.AsNoTracking().ToListAsync(Cancel);
    }

    private static async Task<Guid?> IncidentOfAsync(TestDatabase database, Guid eventId)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.Events.AsNoTracking().Where(row => row.Id == eventId).Select(row => row.IncidentId).SingleOrDefaultAsync(Cancel);
    }

    /// <summary>Moves the only incident to <paramref name="status"/> as a person would, with its history row.</summary>
    private static async Task ChangeStatusAsync(TestDatabase database, IncidentStatus status, DateTimeOffset at)
    {
        await using var context = database.CreateApplicationDbContext();
        var incident = await context.Incidents.SingleAsync(Cancel);
        context.IncidentStatusChanges.Add(incident.ChangeStatus(status, incident.StatusVersion, TestData.Operator, null, TestData.NewId(), at).Value);
        await context.SaveChangesAsync(Cancel);
    }

    /// <summary>Reviews every incident (reopening a reviewed one first), in the database and in the expected models.</summary>
    private static async Task ReviewEverythingAsync(TestDatabase database, Dictionary<string, Incident> expected, DateTimeOffset at)
    {
        await using var context = database.CreateApplicationDbContext();
        foreach (var incident in await context.Incidents.ToListAsync(Cancel))
        {
            var model = expected[KeyOf(incident)];
            if (incident.Status == IncidentStatus.Reviewed)
            {
                context.IncidentStatusChanges.Add(incident.ChangeStatus(IncidentStatus.Reopened, incident.StatusVersion, TestData.Operator, null, TestData.NewId(), at.AddMinutes(-1)).Value);
                model.ChangeStatus(IncidentStatus.Reopened, model.StatusVersion, TestData.Operator, null, TestData.NewId(), at.AddMinutes(-1)).IsSuccess.ShouldBeTrue();
            }

            context.IncidentStatusChanges.Add(incident.ChangeStatus(IncidentStatus.Reviewed, incident.StatusVersion, TestData.Operator, "looked at it", TestData.NewId(), at).Value);
            model.ChangeStatus(IncidentStatus.Reviewed, model.StatusVersion, TestData.Operator, "looked at it", TestData.NewId(), at).IsSuccess.ShouldBeTrue();
        }

        await context.SaveChangesAsync(Cancel);
    }
}
