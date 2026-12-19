using System.Text.Json;
using ObservabilityPlatform.Contracts.Ingestion;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.Application.Ingestion;

/// <summary>
/// <c>POST /ingest/events</c> (spec F1, Workflow A, ARCHITECTURE section 7.1). The submission is checked as a whole
/// first (an object with 1 to 500 events); after that every event is judged on its own, so one invalid event never
/// affects the others. Valid events are stored once: a duplicate, already stored or repeated in the submission, is
/// reported as <see cref="IngestEventStatus.Duplicate"/> and counts as accepted.
/// </summary>
public sealed class IngestEventsHandler(EventPayloadReader reader, IEventStore store, TimeProvider timeProvider)
{
    public const string EventsField = "events";

    private static readonly IReadOnlySet<Guid> NothingStored = new HashSet<Guid>();

    /// <param name="sourceId">The source of the API key that authenticated the request: never taken from the payload (F7).</param>
    /// <param name="body">The parsed request body.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<Result<IngestEventsResponse>> HandleAsync(Guid sourceId, JsonElement body, CancellationToken cancellationToken)
    {
        var submitted = ReadEvents(body);
        if (submitted.IsFailure)
        {
            return Result.Failure<IngestEventsResponse>(submitted.Error!);
        }

        var events = submitted.Value;
        var receivedAt = timeProvider.GetUtcNow();
        var outcomes = new EventReadResult[events.GetArrayLength()];
        var repeated = new bool[outcomes.Length];
        var firstById = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<Event>(outcomes.Length);
        var index = 0;
        foreach (var element in events.EnumerateArray())
        {
            var outcome = reader.Read(element, Guid.CreateVersion7(receivedAt), sourceId, receivedAt);
            outcomes[index] = outcome;
            if (outcome.ValidEvent is { } valid)
            {
                // The first valid copy of an event ID is the one stored; later copies are duplicates.
                if (firstById.Add(valid.ClientEventId.Value))
                {
                    candidates.Add(valid);
                }
                else
                {
                    repeated[index] = true;
                }
            }

            index++;
        }

        var stored = candidates.Count == 0 ? NothingStored : await store.StoreNewAsync(candidates, cancellationToken);
        return Result.Success(Respond(outcomes, repeated, stored));
    }

    /// <summary>The <c>events</c> array, or why the submission as a whole can't be read.</summary>
    private static Result<JsonElement> ReadEvents(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return Invalid("The request body must be a JSON object with an events array.");
        }

        var matches = body.EnumerateObject().Where(property => string.Equals(property.Name, EventsField, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count > 1)
        {
            return Invalid("events is given more than once.");
        }

        if (matches.Count == 0 || matches[0].Value.ValueKind == JsonValueKind.Null)
        {
            return Invalid("events is required.");
        }

        var events = matches[0].Value;
        if (events.ValueKind != JsonValueKind.Array)
        {
            return Invalid("events must be an array of events.");
        }

        return events.GetArrayLength() switch
        {
            0 => Invalid("events must contain at least one event."),
            > IngestionOptions.MaxEventsPerBatch => Invalid($"events must not contain more than {IngestionOptions.MaxEventsPerBatch} events."),
            _ => Result.Success(events),
        };
    }

    private static Result<JsonElement> Invalid(string message) =>
        Result.Failure<JsonElement>(DomainError.Validation(message, EventsField));

    private static IngestEventsResponse Respond(EventReadResult[] outcomes, bool[] repeated, IReadOnlySet<Guid> stored)
    {
        var results = new IngestEventResult[outcomes.Length];
        int accepted = 0, duplicates = 0, rejected = 0;
        for (var index = 0; index < outcomes.Length; index++)
        {
            var outcome = outcomes[index];
            if (outcome.ValidEvent is null)
            {
                rejected++;
                results[index] = new IngestEventResult(index, outcome.EventId, IngestEventStatus.Rejected, Errors: outcome.Errors);
            }
            else if (!repeated[index] && stored.Contains(outcome.ValidEvent.Id))
            {
                accepted++;
                results[index] = new IngestEventResult(
                    index, outcome.EventId, IngestEventStatus.Accepted, Warnings: outcome.Warnings.Count == 0 ? null : outcome.Warnings);
            }
            else
            {
                accepted++;
                duplicates++;
                results[index] = new IngestEventResult(index, outcome.EventId, IngestEventStatus.Duplicate);
            }
        }

        return new IngestEventsResponse(outcomes.Length, accepted, duplicates, rejected, results);
    }
}
