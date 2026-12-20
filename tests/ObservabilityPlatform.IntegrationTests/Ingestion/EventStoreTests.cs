using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Ingestion;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.IntegrationTests.Ingestion;

/// <summary>
/// The bulk event insert against PostgreSQL, as the application role (ARCHITECTURE section 7.1, D-011, D-015, D-046):
/// every column is stored, duplicates are skipped and not reported as stored, concurrent submissions of the same events
/// store each event once without deadlocking, and a deadlock caused by someone else is retried.
/// </summary>
public sealed class EventStoreTests : IDisposable
{
    private readonly PostgresServerFixture _server;
    private readonly CapturedLogs _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public EventStoreTests(PostgresServerFixture server)
    {
        _server = server;
        _loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _loggerFactory.Dispose();

    [Fact]
    public async Task EveryField_IsStored_AsEfCoreWouldStoreIt()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var full = TestData.Event(source.Id, TestData.FullEventDraft("evt-full") with
        {
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["quote"] = "say \"hi\"",
                ["path"] = @"C:\logs\app.log",
                ["emoji"] = "\U0001F680 launched",
                ["empty"] = string.Empty,
            },
        });
        var minimal = TestData.Event(source.Id, TestData.EventDraft("evt-min"));
        var unstorable = TestData.Event(source.Id, TestData.EventDraft("evt-odd") with
        {
            Message = "bad\0text\uD83D",
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal) { ["note"] = "bad\0text\uD83D" },
        });

        var stored = await StoreAsync(database, [full, minimal, unstorable]);

        stored.ShouldBe([full.Id, minimal.Id, unstorable.Id], ignoreOrder: true);
        foreach (var occurrence in new[] { full, minimal, unstorable })
        {
            (await LoadAsync(database, occurrence.Id)).ShouldHaveSameStateAs(occurrence, nameof(Event.IncidentId));
        }

        (await LoadAsync(database, full.Id)).IncidentId.ShouldNotBeNull("an exception event joins its incident (IncidentUpsertTests)");
        (await LoadAsync(database, minimal.Id)).IncidentId.ShouldBeNull();

        (await LoadAsync(database, unstorable.Id)).Message.ShouldBe("bad\uFFFDtext\uFFFD");
    }

    [Fact]
    public async Task AnEventAlreadyStored_IsSkipped_AndNotReportedAsStored()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var first = TestData.Event(source.Id, TestData.EventDraft("evt-1"));
        await StoreAsync(database, [first]);
        var resent = TestData.Event(source.Id, TestData.EventDraft("evt-1") with { Message = "second copy" });
        var fresh = TestData.Event(source.Id, TestData.EventDraft("evt-2"));

        var stored = await StoreAsync(database, [resent, fresh]);

        stored.ShouldBe([fresh.Id]);
        var rows = await LoadAllAsync(database, source.Id);
        rows.Count.ShouldBe(2);
        var kept = rows.Single(row => row.ClientEventId.Value == "evt-1");
        kept.Id.ShouldBe(first.Id);
        kept.Message.ShouldBeNull();
    }

    [Fact]
    public async Task TheSameEventId_FromAnotherSource_IsAnotherEvent()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var orders = await Seed.SourceAsync(database, Cancel);
        var billing = await Seed.SourceAsync(database, Cancel);
        var fromOrders = TestData.Event(orders.Id, TestData.EventDraft("evt-1"));
        var fromBilling = TestData.Event(billing.Id, TestData.EventDraft("evt-1"));

        var stored = await StoreAsync(database, [fromOrders, fromBilling]);

        stored.ShouldBe([fromOrders.Id, fromBilling.Id], ignoreOrder: true);
    }

    [Fact]
    public async Task NoEvents_StoreNothing()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);

        (await StoreAsync(database, [])).ShouldBeEmpty();
        await using var context = database.CreateApplicationDbContext();
        await Should.ThrowAsync<ArgumentNullException>(() => Store(context).StoreNewAsync(null!, Cancel));
    }

    [Fact]
    public async Task AFullSubmission_IsStoredInEventIdOrder()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var events = Enumerable.Range(0, 500)
            .Select(index => TestData.Event(source.Id, TestData.EventDraft($"evt-{index:D3}")))
            .OrderBy(_ => Random.Shared.Next())
            .ToList();

        var stored = await StoreAsync(database, events);

        stored.Count.ShouldBe(500);
        var physicalOrder = await Sql.QueryAsync(
            database.OwnerConnectionString, "SELECT client_event_id FROM events ORDER BY ctid", Cancel);
        physicalOrder.ShouldBe(Enumerable.Range(0, 500).Select(index => $"evt-{index:D3}"));
    }

    [Fact]
    public async Task ConcurrentSubmissionsOfTheSameEvents_StoreEachOnce_WithoutDeadlocks()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var eventIds = Enumerable.Range(0, 200).Select(index => $"evt-{index:D3}").ToList();
        var submissions = Enumerable.Range(0, 6)
            .Select(_ => eventIds.OrderBy(_ => Random.Shared.Next()).Select(id => TestData.Event(source.Id, TestData.EventDraft(id))).ToList())
            .ToList();

        var results = await Task.WhenAll(submissions.Select(async submission =>
        {
            await using var context = database.CreateApplicationDbContext();
            return await Store(context).StoreNewAsync(submission, Cancel);
        }));

        var storedClientIds = submissions
            .SelectMany((submission, index) => submission.Where(occurrence => results[index].Contains(occurrence.Id)))
            .Select(occurrence => occurrence.ClientEventId.Value)
            .ToList();
        storedClientIds.ShouldBe(eventIds, ignoreOrder: true);
        (await LoadAllAsync(database, source.Id)).Count.ShouldBe(200);
        _logs.Lines.ShouldBeEmpty();
    }

    /// <summary>
    /// A deadlock forced with a second transaction: it holds <c>evt-b</c>, the store takes <c>evt-a</c> and waits for
    /// <c>evt-b</c>, then the second transaction asks for <c>evt-a</c>. The store's check runs first (the other side
    /// waits 10 s before checking), so the store is the victim; it retries and stores both once the other side is gone.
    /// </summary>
    [Fact]
    public async Task ADeadlock_IsRetried_AndEachEventIsStoredOnce()
    {
        await using var database = await _server.CreateDatabaseAsync(Cancel);
        var source = await Seed.SourceAsync(database, Cancel);
        var a = TestData.Event(source.Id, TestData.EventDraft("evt-a"));
        var b = TestData.Event(source.Id, TestData.EventDraft("evt-b"));
        await using var other = new NpgsqlConnection(database.OwnerConnectionString);
        await other.OpenAsync(Cancel);
        await using var otherTransaction = await other.BeginTransactionAsync(Cancel);
        await ExecuteAsync(other, otherTransaction, "SET LOCAL deadlock_timeout = '10s'");
        await InsertAsync(other, otherTransaction, source.Id, "evt-b");

        var storing = StoreAsync(database, [b, a]);
        await WaitUntilSomeoneWaitsForALockAsync(database);
        await InsertAsync(other, otherTransaction, source.Id, "evt-a");
        await otherTransaction.RollbackAsync(Cancel);
        var stored = await storing;

        stored.ShouldBe([a.Id, b.Id], ignoreOrder: true);
        (await LoadAllAsync(database, source.Id)).Select(row => row.Id).ShouldBe([a.Id, b.Id], ignoreOrder: true);
        var retry = _logs.Lines.ShouldHaveSingleItem();
        retry.ShouldContain("[120]");
        retry.ShouldContain($"SQL state {PostgresErrorCodes.DeadlockDetected} on attempt 1 of 3");
    }

    private EventStore Store(PlatformDbContext context) =>
        new(context, new TransientFailureRetry(TimeProvider.System, _loggerFactory.CreateLogger<TransientFailureRetry>()));

    private async Task<IReadOnlySet<Guid>> StoreAsync(TestDatabase database, IReadOnlyList<Event> events)
    {
        await using var context = database.CreateApplicationDbContext();
        return await Store(context).StoreNewAsync(events, Cancel);
    }

    private static async Task<Event> LoadAsync(TestDatabase database, Guid id)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.Events.AsNoTracking().SingleAsync(row => row.Id == id, Cancel);
    }

    private static async Task<List<Event>> LoadAllAsync(TestDatabase database, Guid sourceId)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.Events.AsNoTracking().Where(row => row.SourceId == sourceId).ToListAsync(Cancel);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task InsertAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid sourceId, string clientEventId)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO events (id, source_id, client_event_id, occurred_at, received_at, severity, environment, attributes, redaction_count)
            VALUES (@id, @source_id, @client_event_id, now(), now(), 2, '', '{}', 0)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", TestData.NewId());
        command.Parameters.AddWithValue("source_id", sourceId);
        command.Parameters.AddWithValue("client_event_id", clientEventId);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task WaitUntilSomeoneWaitsForALockAsync(TestDatabase database)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (true)
        {
            var waiting = await Sql.QueryAsync(
                database.OwnerConnectionString,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                Cancel);
            if (waiting[0] != "0")
            {
                return;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException("The event store never waited for the other transaction's lock.");
            }

            await Task.Delay(20, Cancel);
        }
    }
}
