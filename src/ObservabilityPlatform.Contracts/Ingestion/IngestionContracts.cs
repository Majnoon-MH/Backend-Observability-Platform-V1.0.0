using System.Text.Json.Serialization;

namespace ObservabilityPlatform.Contracts.Ingestion;

/// <summary>
/// The body of <c>POST /api/v1/ingest/events</c>: 1 to 500 events (ARCHITECTURE section 7.1). The API reads every event
/// on its own, so a malformed event is rejected without affecting the others; this type documents the format.
/// </summary>
public sealed record IngestEventsRequest(IReadOnlyList<IngestEvent> Events);

/// <summary>
/// One reported event. Only <see cref="EventId"/>, <see cref="OccurredAt"/> and <see cref="Severity"/> are required.
/// Names are matched ignoring case. Unknown fields are ignored; a <c>source</c> field is ignored with a warning, because
/// the source always comes from the API key.
/// </summary>
/// <param name="EventId">The sender's ID for this event: 1 to 64 characters from <c>[A-Za-z0-9._:-]</c>. Sending the same ID again never stores a second copy.</param>
/// <param name="OccurredAt">When it happened: an ISO 8601 date and time with an offset, at most 5 minutes in the future and 7 days in the past.</param>
/// <param name="Severity">Information, Warning, Error or Critical (any case).</param>
/// <param name="Environment">For example <c>production</c>: at most 32 characters from <c>[a-z0-9._-]</c>, lowercased.</param>
/// <param name="Endpoint">The route or operation, such as <c>POST /api/orders/42</c>; IDs, tokens and query strings are removed.</param>
/// <param name="HttpStatus">100 to 599.</param>
/// <param name="DurationMs">How long the request took, in milliseconds (0 or more).</param>
/// <param name="Message">At most 4,000 characters.</param>
/// <param name="ErrorCategory">Validation, Database, Timeout, ExternalService, Authentication, Authorization, NotFound, Conflict, RateLimited, Internal or Other; anything else is stored as Other with a warning.</param>
/// <param name="CorrelationId">Links related events: at most 128 visible ASCII characters.</param>
/// <param name="Exception">The exception details, when there is one; events with an exception are grouped into incidents.</param>
/// <param name="Attributes">At most 32 context values; names are 1 to 64 characters from <c>[A-Za-z0-9_.-]</c>, values are text (at most 1,000 characters), numbers or true/false.</param>
public sealed record IngestEvent(
    string EventId,
    DateTimeOffset OccurredAt,
    string Severity,
    string? Environment = null,
    string? Endpoint = null,
    int? HttpStatus = null,
    double? DurationMs = null,
    string? Message = null,
    string? ErrorCategory = null,
    string? CorrelationId = null,
    IngestExceptionDetails? Exception = null,
    IReadOnlyDictionary<string, object>? Attributes = null);

/// <param name="Type">The exception type, such as <c>System.TimeoutException</c>: required, at most 512 characters.</param>
/// <param name="Message">At most 4,000 characters.</param>
/// <param name="StackTrace">At most 32,000 characters.</param>
/// <param name="Location">The main location, such as <c>Orders.OrderService.CreateAsync</c>; when absent, the first stack frame is used.</param>
public sealed record IngestExceptionDetails(string Type, string? Message = null, string? StackTrace = null, string? Location = null);

/// <summary>The outcome of a submission: counts and one result per submitted event, in the order they were sent.</summary>
/// <param name="Received">How many events were submitted.</param>
/// <param name="Accepted">Events stored now plus duplicates of events stored before.</param>
/// <param name="Duplicates">Accepted events that were already stored (or repeated in this submission), so not stored again.</param>
/// <param name="Rejected">Events that were not stored; each result explains why.</param>
/// <param name="Results">One result per submitted event, in the order they were sent.</param>
public sealed record IngestEventsResponse(
    int Received,
    int Accepted,
    int Duplicates,
    int Rejected,
    IReadOnlyList<IngestEventResult> Results);

/// <param name="Index">The event's position in the submitted <c>events</c> array, from 0.</param>
/// <param name="EventId">The event's ID, or null when it was missing or not valid.</param>
/// <param name="Status">What happened to the event.</param>
/// <param name="Errors">Why the event was rejected; only for rejected events.</param>
/// <param name="Warnings">What was changed or ignored in a stored event; only when there is something to report.</param>
public sealed record IngestEventResult(
    int Index,
    string? EventId,
    IngestEventStatus Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IngestIssue>? Errors = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IngestIssue>? Warnings = null);

public enum IngestEventStatus
{
    /// <summary>Stored by this submission.</summary>
    Accepted,

    /// <summary>Already stored, or repeated earlier in this submission; not stored again. Counts as accepted.</summary>
    Duplicate,

    /// <summary>Not stored: see the errors.</summary>
    Rejected,
}

/// <summary>A problem with one field of one event. Messages are fixed texts: they never repeat the submitted value.</summary>
/// <param name="Field">The field, such as <c>eventId</c>, <c>exception.type</c> or <c>attributes.region</c>; <c>event</c> for the event as a whole.</param>
/// <param name="Code">A stable code from <see cref="IngestIssueCodes"/>.</param>
/// <param name="Message">A readable explanation.</param>
public sealed record IngestIssue(string Field, string Code, string Message);

/// <summary>Codes of <see cref="IngestIssue"/>: three error codes and four warning codes.</summary>
public static class IngestIssueCodes
{
    /// <summary>Error: a required field is missing, null or empty.</summary>
    public const string Required = "required";

    /// <summary>Error: the field has the wrong JSON type, such as a number where text is expected.</summary>
    public const string InvalidType = "invalid-type";

    /// <summary>Error: the value breaks a rule (format, length, range, time window, given twice).</summary>
    public const string InvalidValue = "invalid-value";

    /// <summary>Warning: values that looked like secrets or personal data were replaced before storing.</summary>
    public const string Redacted = "redacted";

    /// <summary>Warning: the field was ignored, such as <c>source</c> (the source comes from the API key).</summary>
    public const string Ignored = "ignored";

    /// <summary>Warning: the attribute is not on the approved list, so it was not stored.</summary>
    public const string NotAllowed = "not-allowed";

    /// <summary>Warning: the value was not recognized and a default was stored (an unknown error category becomes Other).</summary>
    public const string Unrecognized = "unrecognized";

    public static IReadOnlyList<string> Errors { get; } = [Required, InvalidType, InvalidValue];

    public static IReadOnlyList<string> Warnings { get; } = [Redacted, Ignored, NotAllowed, Unrecognized];
}
