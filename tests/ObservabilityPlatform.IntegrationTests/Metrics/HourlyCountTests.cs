using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Ingestion;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.IntegrationTests.Metrics;

/// <summary>
/// The hourly counts behind the summary (D-067) always equal what counting the events gives: after ingestion with
/// duplicates, concurrent submissions, a refused write, deletions, and for events stored before the counts existed.
/// </summary>
public sealed class HourlyCountTests : IDisposable
{
    private readonly PostgresServerFixture _server;
    private readonly CapturedLogs _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public HourlyCountTests(PostgresServerFixture server)
    {
        _server = server;
        _loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _loggerFactory.Dispose();

    [Fact]
    public async Task EverySubmission_IsCountedOnce_ByHourSeverityAndFailingEndpoint()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var hour = new DateTimeOffset(TestData.Now.UtcDateTime.Date.AddHours(10), TimeSpan.Zero);
        Event[] events =
        [
            Event(source.Id, "a", hour, Severity.Error, "POST /api/orders", 100),
            Event(source.Id, "b", hour.AddHours(1).AddTicks(-10), Severity.Error, "POST /api/orders", 100),
            Event(source.Id, "c", hour.AddHours(1), Severity.Error, "POST /api/orders", null),
            Event(source.Id, "d", hour, Severity.Critical, null, 0),
            Event(source.Id, "e", hour, Severity.Information, "GET /api/orders", 1e9),
            Event(source.Id, "f", hour, Severity.Information, "GET /api/items", 0.005),
        ];

        await StoreAsync(database, events);
        await StoreAsync(database, [Event(source.Id, "a", hour, Severity.Critical, "POST /other", 5), Event(source.Id, "g", hour, Severity.Warning, "GET /api/orders", 120)]);

        (await Sql.QueryAsync(
            database.OwnerConnectionString,
            """
            SELECT to_char(hour AT TIME ZONE 'UTC', 'HH24:MI') || ' ' || severity || ' [' || endpoint || '] ' || event_count
            FROM event_hourly_counts ORDER BY hour, severity, endpoint COLLATE "C"
            """,
            Cancel)).ShouldBe(["10:00 0 [] 2", "10:00 1 [] 1", "10:00 2 [POST /api/orders] 2", "10:00 3 [] 1", "11:00 2 [POST /api/orders] 1"]);
        (await Sql.QueryAsync(
            database.OwnerConnectionString,
            """
            SELECT (event_duration_bounds())[bucket] || ' to ' || coalesce((event_duration_bounds())[bucket + 1]::text, 'any') || ': ' || event_count
            FROM event_hourly_durations ORDER BY bucket
            """,
            Cancel)).ShouldBe(["0 to 0.01: 2", "100 to 120: 2", "120 to 150: 1", "82000000 to any: 1"]);
        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);
    }

    /// <summary>Six submissions at once for the same hours and sources, sharing some events: exact counts, no deadlock, no retry.</summary>
    [Fact]
    public async Task ConcurrentSubmissions_GiveExactCounts_WithoutDeadlocks()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var sources = new[] { (await Seed.SourceAsync(database, Cancel)).Id, (await Seed.SourceAsync(database, Cancel)).Id };
        string?[] endpoints = ["POST /api/orders", "GET /api/orders/{id}", "job:sync", null];
        Event Draft(int number) => Event(
            sources[number % 2], $"n-{number}", TestData.Now.AddMinutes(-7 * (number % 40)), (Severity)(number % 4), endpoints[number % 3 == 0 ? 3 : number % 4], number % 5 == 0 ? null : number * 3.7);
        var submissions = Enumerable.Range(0, 6)
            .Select(submission => Enumerable.Range(submission * 80, 120).OrderBy(_ => Random.Shared.Next()).Select(Draft).ToList());

        await Task.WhenAll(submissions.Select(submission => StoreAsync(database, submission)));

        (await Sql.QueryAsync(database.OwnerConnectionString, "SELECT sum(event_count) FROM event_hourly_counts", Cancel)).ShouldBe(["520"]);
        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);
        _logs.Lines.ShouldBeEmpty("no submission needed a retry");
    }

    [Fact]
    public async Task RemovedEvents_AreSubtracted_AndEmptyHoursDisappear()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await StoreAsync(database, [.. Enumerable.Range(0, 90).Select(number =>
            Event(source.Id, $"n-{number}", TestData.Now.AddMinutes(-2 * number), (Severity)(number % 4), "GET /api/orders", number))]);

        await Sql.ExecuteAsync(database.OwnerConnectionString, "DELETE FROM events WHERE client_event_id LIKE '%3'", Cancel);
        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);

        await Sql.ExecuteAsync(database.OwnerConnectionString, "DELETE FROM events", Cancel);
        (await Sql.QueryAsync(
            database.OwnerConnectionString, "SELECT (SELECT count(*) FROM event_hourly_counts) + (SELECT count(*) FROM event_hourly_durations)", Cancel)).ShouldBe(["0"]);
    }

    /// <summary>Upgrading a database that already has events: the migration counts them, and new ones are added on top.</summary>
    [Fact]
    public async Task TheMigration_CountsTheEventsStoredBeforeIt()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        await using var owner = database.CreateOwnerDbContext();
        var migrator = owner.GetService<IMigrator>();
        await migrator.MigrateAsync("EventSearchIndexes", Cancel);
        List<Event> Batch(string prefix) => [.. Enumerable.Range(0, 60).Select(number =>
            Event(source.Id, $"{prefix}-{number}", TestData.Now.AddMinutes(-3 * number), (Severity)(number % 4), number % 7 == 0 ? null : "GET /api/orders", number % 6 == 0 ? null : number * 11.3))];
        await StoreAsync(database, Batch("before"));

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);
        await StoreAsync(database, Batch("after"));

        await HourlyCounts.ShouldEqualTheEventsAsync(database, Cancel);
        (await Sql.QueryAsync(database.OwnerConnectionString, "SELECT sum(event_count) FROM event_hourly_counts", Cancel)).ShouldBe(["120"]);
    }

    private static Event Event(Guid sourceId, string eventId, DateTimeOffset at, Severity severity, string? endpoint, double? durationMs) =>
        TestData.Event(sourceId, TestData.EventDraft(eventId, severity) with
        {
            OccurredAt = at,
            Endpoint = endpoint is null ? null : Endpoint.Create(endpoint).Value,
            DurationMs = durationMs,
        });

    private async Task StoreAsync(TestDatabase database, IReadOnlyList<Event> events)
    {
        await using var context = database.CreateApplicationDbContext();
        await new EventStore(context, new TransientFailureRetry(TimeProvider.System, _loggerFactory.CreateLogger<TransientFailureRetry>())).StoreNewAsync(events, Cancel);
    }
}
