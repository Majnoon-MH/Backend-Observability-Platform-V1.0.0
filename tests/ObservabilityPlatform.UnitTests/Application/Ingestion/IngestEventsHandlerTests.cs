using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Application.Ingestion.Sanitization;
using ObservabilityPlatform.Contracts.Ingestion;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.UnitTests.Application.Ingestion;

/// <summary>One submission (spec F1, AC-01 to AC-03): the batch rules, partial acceptance and duplicates.</summary>
public sealed class IngestEventsHandlerTests
{
    private static readonly Guid SourceId = Guid.Parse("0193f4a0-0000-7000-8000-000000000001");
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly FakeEventStore _store = new();
    private readonly FakeTimeProvider _time = new(Now);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("[]", "The request body must be a JSON object with an events array.")]
    [InlineData("\"events\"", "The request body must be a JSON object with an events array.")]
    [InlineData("{}", "events is required.")]
    [InlineData("""{ "events": null }""", "events is required.")]
    [InlineData("""{ "event": [] }""", "events is required.")]
    [InlineData("""{ "events": [], "Events": [] }""", "events is given more than once.")]
    [InlineData("""{ "events": {} }""", "events must be an array of events.")]
    [InlineData("""{ "events": "e" }""", "events must be an array of events.")]
    [InlineData("""{ "events": [] }""", "events must contain at least one event.")]
    public async Task ASubmissionThatCannotBeRead_IsRefusedAsAWhole(string body, string message)
    {
        var result = await HandleAsync(body);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(DomainError.Validation(message, IngestEventsHandler.EventsField));
        _store.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task MoreThan500Events_AreRefused_And500AreAccepted()
    {
        var tooMany = await HandleAsync(Batch(Enumerable.Range(0, 501).Select(index => Valid($"e-{index}"))));
        var most = await HandleAsync(Batch(Enumerable.Range(0, 500).Select(index => Valid($"e-{index}"))));

        tooMany.Error!.Message.ShouldBe("events must not contain more than 500 events.");
        most.Value.Accepted.ShouldBe(500);
        _store.Stored.Count.ShouldBe(500);
    }

    [Fact]
    public async Task TheEventsFieldName_IgnoresCase_AndOtherFieldsAreIgnored()
    {
        var result = await HandleAsync("""{ "EVENTS": [ """ + Valid("e-1") + """ ], "batchId": 7 }""");

        result.Value.Accepted.ShouldBe(1);
    }

    [Fact]
    public async Task EachEventIsJudgedOnItsOwn_AndOnlyNewEventsAreStored()
    {
        _store.AlreadyStored.Add("e-old");

        var result = await HandleAsync(Batch(
            Valid("e-1"),
            """{ "eventId": "e-bad", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Loud" }""",
            Valid("e-old"),
            Valid("e-1"),
            """{ "eventId": "e-2", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Error", "message": "password=hunter2" }""",
            "17"));

        var response = result.Value;
        response.Received.ShouldBe(6);
        response.Accepted.ShouldBe(4);
        response.Duplicates.ShouldBe(2);
        response.Rejected.ShouldBe(2);
        response.Results.Select(item => (item.Index, item.EventId, item.Status)).ShouldBe(
        [
            (0, "e-1", IngestEventStatus.Accepted),
            (1, "e-bad", IngestEventStatus.Rejected),
            (2, "e-old", IngestEventStatus.Duplicate),
            (3, "e-1", IngestEventStatus.Duplicate),
            (4, "e-2", IngestEventStatus.Accepted),
            (5, null, IngestEventStatus.Rejected),
        ]);
        response.Results[0].Errors.ShouldBeNull();
        response.Results[0].Warnings.ShouldBeNull();
        response.Results[1].Errors.ShouldHaveSingleItem().Field.ShouldBe("severity");
        response.Results[2].Warnings.ShouldBeNull();
        response.Results[4].Warnings.ShouldHaveSingleItem().Code.ShouldBe(IngestIssueCodes.Redacted);
        response.Results[5].Errors.ShouldHaveSingleItem().Field.ShouldBe("event");

        _store.Calls.ShouldBe(1);
        _store.LastToken.ShouldBe(Cancel);
        _store.Submitted.Select(item => item.ClientEventId.Value).ShouldBe(["e-1", "e-old", "e-2"]);
        _store.Stored.Select(item => item.ClientEventId.Value).ShouldBe(["e-1", "e-2"]);
    }

    [Fact]
    public async Task StoredEvents_BelongToTheKeysSource_AndGetNewTimeOrderedIds()
    {
        await HandleAsync(Batch(Valid("e-1"), Valid("e-2")));

        _store.Submitted.ShouldAllBe(item => item.SourceId == SourceId && item.ReceivedAt == Now);
        _store.Submitted.Select(item => item.Id).Distinct().Count().ShouldBe(2);
        _store.Submitted.ShouldAllBe(item => item.Id.Version == 7);
    }

    [Fact]
    public async Task WhenTheFirstCopyIsInvalid_TheNextValidCopyIsStored()
    {
        var result = await HandleAsync(Batch(
            """{ "eventId": "e-1", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Loud" }""",
            Valid("e-1"),
            Valid("e-1")));

        result.Value.Results.Select(item => item.Status).ShouldBe(
            [IngestEventStatus.Rejected, IngestEventStatus.Accepted, IngestEventStatus.Duplicate]);
        _store.Stored.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task WithoutAnyValidEvent_TheStoreIsNotCalled()
    {
        var result = await HandleAsync(Batch("1", "{}"));

        result.Value.Rejected.ShouldBe(2);
        result.Value.Accepted.ShouldBe(0);
        _store.Calls.ShouldBe(0);
    }

    /// <summary>The request types document the body in OpenAPI; what they describe must be what the reader accepts.</summary>
    [Fact]
    public async Task TheDocumentedRequestShape_IsAccepted_WithEveryField()
    {
        var request = new IngestEventsRequest(
        [
            new IngestEvent(
                EventId: "evt-documented",
                OccurredAt: Now.AddMinutes(-1),
                Severity: "Error",
                Environment: "production",
                Endpoint: "POST /api/orders/42",
                HttpStatus: 500,
                DurationMs: 812.4,
                Message: "Order creation failed",
                ErrorCategory: "Database",
                CorrelationId: "c0a8012e-7f3b",
                Exception: new IngestExceptionDetails(
                    "Npgsql.PostgresException", "23505: duplicate key", "   at Orders.OrderService.CreateAsync()", null),
                Attributes: new Dictionary<string, object> { ["release"] = "2026.12.3", ["retries"] = 2, ["beta"] = true }),
        ]);

        var result = await HandleAsync(JsonSerializer.Serialize(request, WebJson));

        result.Value.Results.ShouldHaveSingleItem().Status.ShouldBe(IngestEventStatus.Accepted);
        var stored = _store.Stored.ShouldHaveSingleItem();
        stored.OccurredAt.ShouldBe(Now.AddMinutes(-1));
        stored.Environment.Value.ShouldBe("production");
        stored.Endpoint!.Value.ShouldBe("POST /api/orders/{id}");
        (stored.HttpStatus, stored.DurationMs, stored.Message).ShouldBe((500, 812.4, "Order creation failed"));
        stored.ErrorCategory.ShouldBe(ErrorCategory.Database);
        stored.CorrelationId!.Value.ShouldBe("c0a8012e-7f3b");
        stored.Exception!.Location.ShouldBe("Orders.OrderService.CreateAsync");
        stored.Attributes.ShouldBe(new Dictionary<string, string> { ["beta"] = "true", ["release"] = "2026.12.3", ["retries"] = "2" });
    }

    [Fact]
    public async Task EventIdsDifferingOnlyInCase_AreDifferentEvents()
    {
        var result = await HandleAsync(Batch(Valid("e-A"), Valid("e-a")));

        result.Value.Duplicates.ShouldBe(0);
        _store.Stored.Count.ShouldBe(2);
    }

    private Task<Result<IngestEventsResponse>> HandleAsync(string body)
    {
        var options = new IngestionOptions();
        var reader = new EventPayloadReader(options, new AttributeNamePolicy(options), SecretRedactor.Default);
        using var document = JsonDocument.Parse(body);
        return new IngestEventsHandler(reader, _store, _time).HandleAsync(SourceId, document.RootElement.Clone(), Cancel);
    }

    private static string Valid(string eventId) =>
        $$"""{ "eventId": "{{eventId}}", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Error" }""";

    private static string Batch(params IEnumerable<string> events) => "{ \"events\": [" + string.Join(",", events) + "] }";

    /// <summary>Stores events in memory; event IDs in <see cref="AlreadyStored"/> are treated as stored before.</summary>
    private sealed class FakeEventStore : IEventStore
    {
        public HashSet<string> AlreadyStored { get; } = new(StringComparer.Ordinal);

        public List<Event> Submitted { get; } = [];

        public List<Event> Stored { get; } = [];

        public int Calls { get; private set; }

        public CancellationToken LastToken { get; private set; }

        public Task<IReadOnlySet<Guid>> StoreNewAsync(IReadOnlyList<Event> events, CancellationToken cancellationToken)
        {
            Calls++;
            LastToken = cancellationToken;
            Submitted.AddRange(events);
            var stored = new HashSet<Guid>();
            foreach (var item in events)
            {
                if (AlreadyStored.Add(item.ClientEventId.Value))
                {
                    Stored.Add(item);
                    stored.Add(item.Id);
                }
            }

            return Task.FromResult<IReadOnlySet<Guid>>(stored);
        }
    }
}
