using System.Diagnostics.CodeAnalysis;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Incidents;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// The parts of an event as reported, after parsing and sanitizing (D-016). <see cref="Event.Create"/> checks the
/// rules that the value objects can't check on their own.
/// </summary>
public sealed record EventDraft
{
    public required ClientEventId ClientEventId { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public required Severity Severity { get; init; }

    public EnvironmentName Environment { get; init; } = EnvironmentName.None;

    public Endpoint? Endpoint { get; init; }

    public int? HttpStatus { get; init; }

    public double? DurationMs { get; init; }

    public string? Message { get; init; }

    public ErrorCategory? ErrorCategory { get; init; }

    public ExceptionDetails? Exception { get; init; }

    public CorrelationId? CorrelationId { get; init; }

    /// <summary>Approved context, already converted to strings (D-032).</summary>
    public IReadOnlyDictionary<string, string>? Attributes { get; init; }

    /// <summary>How many values the sanitizer redacted, so people can see that something was removed.</summary>
    public int RedactionCount { get; init; }
}

/// <summary>
/// One stored occurrence reported by a source (spec section 4, F1, F2). Identified by <c>(SourceId, ClientEventId)</c>
/// (D-011) and immutable once stored, except for the link to its incident, which ingestion sets in the same transaction.
/// An event with exception details has a <see cref="Fingerprint"/> and belongs to an incident (F4).
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "'Event' is the spec's term. The solution is C# only and is not consumed as a library from Visual Basic.")]
public sealed class Event
{
    public const int MessageMaxLength = 4_000;
    public const int MaxAttributes = 32;
    public const int AttributeKeyMaxLength = 64;
    public const int AttributeValueMaxLength = 1_000;
    public const int MinHttpStatus = 100;
    public const int MaxHttpStatus = 599;

    private static readonly IReadOnlyDictionary<string, string> NoAttributes = new Dictionary<string, string>(StringComparer.Ordinal);

    private Event()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The source that sent the event, taken only from the authenticated API key (F7).</summary>
    public Guid SourceId { get; private set; }

    public ClientEventId ClientEventId { get; private set; } = null!;

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public Severity Severity { get; private set; }

    public EnvironmentName Environment { get; private set; } = EnvironmentName.None;

    public Endpoint? Endpoint { get; private set; }

    public int? HttpStatus { get; private set; }

    public double? DurationMs { get; private set; }

    public string? Message { get; private set; }

    public ErrorCategory? ErrorCategory { get; private set; }

    public ExceptionDetails? Exception { get; private set; }

    /// <summary>The incident signature hash; set exactly when <see cref="Exception"/> is.</summary>
    public Fingerprint? Fingerprint { get; private set; }

    public Guid? IncidentId { get; private set; }

    public CorrelationId? CorrelationId { get; private set; }

    public IReadOnlyDictionary<string, string> Attributes { get; private set; } = NoAttributes;

    public int RedactionCount { get; private set; }

    /// <summary>The signature of the incident this event belongs to, or null when it has no exception.</summary>
    public IncidentSignature? Signature => Exception is null ? null : IncidentSignature.For(Exception, Endpoint);

    /// <summary>Checks the event as a whole and reports every invalid field, not only the first (spec F1).</summary>
    public static Result<Event> Create(Guid id, Guid sourceId, DateTimeOffset receivedAt, EventDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.ClientEventId);
        ArgumentNullException.ThrowIfNull(draft.Environment);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.RedactionCount, nameof(draft));

        var errors = new List<DomainError>();
        if (!Enum.IsDefined(draft.Severity))
        {
            errors.Add(DomainError.Validation("severity is not valid.", "severity"));
        }

        if (draft.ErrorCategory is { } category && !Enum.IsDefined(category))
        {
            errors.Add(DomainError.Validation("errorCategory is not valid.", "errorCategory"));
        }

        if (draft.HttpStatus is { } status and (< MinHttpStatus or > MaxHttpStatus))
        {
            errors.Add(DomainError.Validation($"httpStatus must be between {MinHttpStatus} and {MaxHttpStatus}.", "httpStatus"));
        }

        if (draft.DurationMs is { } duration && (!double.IsFinite(duration) || duration < 0))
        {
            errors.Add(DomainError.Validation("durationMs must be a number of milliseconds, 0 or more.", "durationMs"));
        }

        if (draft.Message?.Length > MessageMaxLength)
        {
            errors.Add(DomainError.Validation($"message must not be longer than {MessageMaxLength} characters.", "message"));
        }

        var attributes = CopyAttributes(draft.Attributes, errors);
        if (errors.Count > 0)
        {
            return Result.Failure<Event>(DomainError.Validation(errors));
        }

        var occurrence = new Event
        {
            Id = id,
            SourceId = sourceId,
            ClientEventId = draft.ClientEventId,
            OccurredAt = draft.OccurredAt.ToUniversalTime(),
            ReceivedAt = receivedAt.ToUniversalTime(),
            Severity = draft.Severity,
            Environment = draft.Environment,
            Endpoint = draft.Endpoint,
            HttpStatus = draft.HttpStatus,
            DurationMs = draft.DurationMs,
            Message = string.IsNullOrWhiteSpace(draft.Message) ? null : TextRules.ToStorable(draft.Message),
            ErrorCategory = draft.ErrorCategory,
            Exception = draft.Exception,
            CorrelationId = draft.CorrelationId,
            Attributes = attributes,
            RedactionCount = draft.RedactionCount,
        };
        occurrence.Fingerprint = occurrence.Signature?.Fingerprint;
        return Result.Success(occurrence);
    }

    /// <summary>Attribute keys are 1 to 64 characters from <c>[A-Za-z0-9_.-]</c>.</summary>
    public static bool IsValidAttributeKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && key.Length <= AttributeKeyMaxLength
        && key.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-');

    /// <summary>Links a newly stored exception event to its incident. Anything else is a programming error.</summary>
    public void LinkToIncident(Guid incidentId)
    {
        if (Fingerprint is null)
        {
            throw new InvalidOperationException("Only an event with exception details belongs to an incident.");
        }

        if (IncidentId is not null && IncidentId.Value != incidentId)
        {
            throw new InvalidOperationException("The event already belongs to another incident.");
        }

        IncidentId = incidentId;
    }

    private static IReadOnlyDictionary<string, string> CopyAttributes(
        IReadOnlyDictionary<string, string>? attributes, List<DomainError> errors)
    {
        if (attributes is null || attributes.Count == 0)
        {
            return NoAttributes;
        }

        if (attributes.Count > MaxAttributes)
        {
            errors.Add(DomainError.Validation($"attributes must not have more than {MaxAttributes} entries.", "attributes"));
            return NoAttributes;
        }

        var copy = new Dictionary<string, string>(attributes.Count, StringComparer.Ordinal);
        foreach (var (key, value) in attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!IsValidAttributeKey(key))
            {
                errors.Add(DomainError.Validation(
                    $"Attribute names must be 1 to {AttributeKeyMaxLength} letters, digits or the characters _ . -",
                    "attributes"));
            }
            else if (value is null || value.Length > AttributeValueMaxLength)
            {
                errors.Add(DomainError.Validation(
                    $"The value of attribute '{key}' must be a text of at most {AttributeValueMaxLength} characters.",
                    "attributes." + key));
            }
            else
            {
                copy[key] = TextRules.ToStorable(value)!;
            }
        }

        return copy;
    }
}
