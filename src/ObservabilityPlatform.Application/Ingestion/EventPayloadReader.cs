using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using ObservabilityPlatform.Application.Ingestion.Sanitization;
using ObservabilityPlatform.Contracts.Ingestion;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using EventEndpoint = ObservabilityPlatform.Domain.Events.Endpoint;
using EventCorrelationId = ObservabilityPlatform.Domain.Events.CorrelationId;

namespace ObservabilityPlatform.Application.Ingestion;

/// <summary>
/// Turns one submitted JSON event into an <see cref="Event"/>, or lists every reason it can't (spec F1, D-042). The
/// reader checks presence and JSON types; the domain checks the values. Free text is redacted (D-016) before any value
/// object is built, after the length limits were checked on the value as sent. Messages never repeat submitted values.
/// </summary>
public sealed class EventPayloadReader(IngestionOptions options, AttributeNamePolicy attributeNames, SecretRedactor redactor)
{
    /// <summary>The field name used for problems with the event as a whole.</summary>
    public const string EventField = "event";

    private const string EventIdField = "eventId";
    private const string OccurredAtField = "occurredAt";
    private const string SeverityField = "severity";
    private const string EnvironmentField = "environment";
    private const string EndpointField = "endpoint";
    private const string HttpStatusField = "httpStatus";
    private const string DurationMsField = "durationMs";
    private const string MessageField = "message";
    private const string ErrorCategoryField = "errorCategory";
    private const string CorrelationIdField = "correlationId";
    private const string ExceptionField = "exception";
    private const string AttributesField = "attributes";

    private static readonly string[] EventFields =
    [
        EventIdField, OccurredAtField, SeverityField, EnvironmentField, EndpointField, HttpStatusField, DurationMsField,
        MessageField, ErrorCategoryField, CorrelationIdField, ExceptionField, AttributesField,
    ];

    private static readonly string[] ExceptionFields = ["type", "message", "stackTrace", "location"];

    /// <summary>Fields that try to name the source; the source always comes from the API key (F7).</summary>
    private static readonly string[] SourceFields = ["source", "sourceId", "sourceName"];

    private static readonly FrozenDictionary<string, int> EventFieldIndex = IndexOf(EventFields);
    private static readonly FrozenDictionary<string, int> ExceptionFieldIndex = IndexOf(ExceptionFields);
    private static readonly FrozenDictionary<string, int> SourceFieldIndex = IndexOf(SourceFields);

    /// <summary>Stands in for an invalid event ID, so the domain can still check the other fields.</summary>
    private static readonly ClientEventId PlaceholderEventId = ClientEventId.Create("placeholder").Value;

    public EventReadResult Read(JsonElement element, Guid id, Guid sourceId, DateTimeOffset receivedAt)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return EventReadResult.Rejected(eventId: null, [new IngestIssue(EventField, IngestIssueCodes.InvalidType, "Each event must be a JSON object.")]);
        }

        var reading = new Reading(options, attributeNames, redactor, receivedAt);
        var fields = reading.Collect(element, EventFieldIndex, EventFields, prefix: null, SourceFieldIndex);
        JsonElement? Field(string name) => fields[EventFieldIndex[name]];
        var eventId = reading.ReadEventId(Field(EventIdField));

        // An invalid field gets a placeholder, so Event.Create still reports the problems of the other fields.
        var draft = new EventDraft
        {
            ClientEventId = eventId ?? PlaceholderEventId,
            OccurredAt = reading.ReadOccurredAt(Field(OccurredAtField)) ?? receivedAt,
            Severity = reading.ReadSeverity(Field(SeverityField)) ?? Severity.Information,
            Environment = reading.ReadEnvironment(Field(EnvironmentField)),
            Endpoint = reading.ReadEndpoint(Field(EndpointField)),
            HttpStatus = reading.ReadHttpStatus(Field(HttpStatusField)),
            DurationMs = reading.ReadDurationMs(Field(DurationMsField)),
            Message = reading.ReadLimitedText(Field(MessageField), MessageField, Event.MessageMaxLength),
            ErrorCategory = reading.ReadErrorCategory(Field(ErrorCategoryField)),
            CorrelationId = reading.ReadCorrelationId(Field(CorrelationIdField)),
            Exception = reading.ReadException(Field(ExceptionField)),
            Attributes = reading.ReadAttributes(Field(AttributesField)),
        };

        // Every text field is read by now, so the count is complete.
        draft = draft with { RedactionCount = reading.Redactions };

        var created = Event.Create(id, sourceId, receivedAt, draft);
        if (created.IsFailure)
        {
            reading.AddDomainErrors(created.Error!);
        }

        return reading.HasErrors
            ? EventReadResult.Rejected(eventId?.Value, reading.Errors)
            : EventReadResult.Accepted(created.Value, reading.Warnings);
    }

    private static FrozenDictionary<string, int> IndexOf(string[] names) =>
        names.Select((name, index) => KeyValuePair.Create(name, index)).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>"7 days", "5 minutes", "1 hour": for messages about the configured time window.</summary>
    public static string Describe(TimeSpan span)
    {
        static string Count(long value, string unit) =>
            string.Create(CultureInfo.InvariantCulture, $"{value} {unit}{(value == 1 ? string.Empty : "s")}");

        return span.Ticks % TimeSpan.TicksPerDay == 0 && span >= TimeSpan.FromDays(1) ? Count((long)span.TotalDays, "day")
            : span.Ticks % TimeSpan.TicksPerHour == 0 && span >= TimeSpan.FromHours(1) ? Count((long)span.TotalHours, "hour")
            : span.Ticks % TimeSpan.TicksPerMinute == 0 && span >= TimeSpan.FromMinutes(1) ? Count((long)span.TotalMinutes, "minute")
            : Count((long)Math.Ceiling(span.TotalSeconds), "second");
    }

    /// <summary>The problems and changes found while reading one event.</summary>
    private sealed class Reading(
        IngestionOptions options, AttributeNamePolicy attributeNames, SecretRedactor redactor, DateTimeOffset receivedAt)
    {
        private readonly List<IngestIssue> _errors = [];
        private readonly List<IngestIssue> _warnings = [];
        private readonly Dictionary<string, int> _redactionsByField = new(StringComparer.Ordinal);

        public int Redactions { get; private set; }

        public bool HasErrors => _errors.Count > 0;

        public IReadOnlyList<IngestIssue> Errors => _errors;

        public IReadOnlyList<IngestIssue> Warnings =>
        [
            .. _warnings,
            .. _redactionsByField.Select(pair => new IngestIssue(
                pair.Key,
                IngestIssueCodes.Redacted,
                pair.Value == 1
                    ? "1 value that looked like a secret or personal data was replaced."
                    : string.Create(CultureInfo.InvariantCulture, $"{pair.Value} values that looked like secrets or personal data were replaced."))),
        ];

        /// <summary>
        /// The known fields of an object (names ignore case), each given at most once. Unknown fields are ignored;
        /// fields that name the source are ignored with a warning.
        /// </summary>
        public JsonElement?[] Collect(
            JsonElement element, FrozenDictionary<string, int> index, string[] names, string? prefix, FrozenDictionary<string, int>? sourceIndex)
        {
            var values = new JsonElement?[names.Length];
            var reported = new bool[names.Length];
            var warnedSource = new bool[SourceFields.Length];
            foreach (var property in element.EnumerateObject())
            {
                if (index.TryGetValue(property.Name, out var position))
                {
                    if (values[position] is null)
                    {
                        values[position] = property.Value;
                    }
                    else if (!reported[position])
                    {
                        reported[position] = true;
                        var field = prefix + names[position];
                        AddError(field, IngestIssueCodes.InvalidValue, $"{field} is given more than once.");
                    }
                }
                else if (sourceIndex is not null && sourceIndex.TryGetValue(property.Name, out var sourceField) && !warnedSource[sourceField])
                {
                    warnedSource[sourceField] = true;
                    _warnings.Add(new IngestIssue(
                        SourceFields[sourceField],
                        IngestIssueCodes.Ignored,
                        "The source is always taken from the API key, so this field was ignored."));
                }
            }

            return values;
        }

        public ClientEventId? ReadEventId(JsonElement? value) =>
            RequiredString(value, EventIdField, out var text) ? FromDomain(ClientEventId.Create(text), EventIdField) : null;

        public DateTimeOffset? ReadOccurredAt(JsonElement? value)
        {
            if (!RequiredString(value, OccurredAtField, out var text))
            {
                return null;
            }

            if (!HasOffset(text) || !value!.Value.TryGetDateTimeOffset(out var occurredAt))
            {
                AddError(OccurredAtField, IngestIssueCodes.InvalidValue,
                    "occurredAt must be an ISO 8601 date and time with an offset, such as 2026-12-19T10:15:30.123Z.");
                return null;
            }

            if (occurredAt > receivedAt + options.MaxFutureSkew)
            {
                AddError(OccurredAtField, IngestIssueCodes.InvalidValue,
                    $"occurredAt must not be more than {Describe(options.MaxFutureSkew)} in the future.");
                return null;
            }

            if (occurredAt < receivedAt - options.MaxAge)
            {
                AddError(OccurredAtField, IngestIssueCodes.InvalidValue, $"occurredAt must not be more than {Describe(options.MaxAge)} in the past.");
                return null;
            }

            return occurredAt;
        }

        public Severity? ReadSeverity(JsonElement? value)
        {
            if (!RequiredString(value, SeverityField, out var text))
            {
                return null;
            }

            if (Severities.TryParse(text.Trim(), out var severity))
            {
                return severity;
            }

            AddError(SeverityField, IngestIssueCodes.InvalidValue, $"severity must be one of: {string.Join(", ", Severities.All)}.");
            return null;
        }

        public EnvironmentName ReadEnvironment(JsonElement? value) =>
            OptionalString(value, EnvironmentField, out var text)
                ? FromDomain(EnvironmentName.Create(text), EnvironmentField) ?? EnvironmentName.None
                : EnvironmentName.None;

        /// <summary>Normalized first (which drops IDs, tokens and query strings), then redacted (operation names keep their text).</summary>
        public EventEndpoint? ReadEndpoint(JsonElement? value)
        {
            if (!OptionalString(value, EndpointField, out var text) || FromDomain(EventEndpoint.Create(text), EndpointField) is not { } endpoint)
            {
                return null;
            }

            var redacted = Redact(EndpointField, endpoint.Value);
            return ReferenceEquals(redacted, endpoint.Value)
                ? endpoint
                : FromDomain(EventEndpoint.Create(TextRules.Cut(redacted, EventEndpoint.MaxLength)), EndpointField);
        }

        public int? ReadHttpStatus(JsonElement? value)
        {
            if (!OptionalNumber(value, HttpStatusField, out var number))
            {
                return null;
            }

            if (number.TryGetInt32(out var status))
            {
                return status;
            }

            AddError(HttpStatusField, IngestIssueCodes.InvalidValue, "httpStatus must be a whole number.");
            return null;
        }

        public double? ReadDurationMs(JsonElement? value)
        {
            if (!OptionalNumber(value, DurationMsField, out var number))
            {
                return null;
            }

            if (number.TryGetDouble(out var duration) && double.IsFinite(duration))
            {
                return duration;
            }

            AddError(DurationMsField, IngestIssueCodes.InvalidValue, "durationMs must be a finite number.");
            return null;
        }

        public ErrorCategory? ReadErrorCategory(JsonElement? value)
        {
            if (!OptionalString(value, ErrorCategoryField, out var text))
            {
                return null;
            }

            var category = ErrorCategories.ParseReported(text.Trim(), out var recognized);
            if (!recognized)
            {
                _warnings.Add(new IngestIssue(
                    ErrorCategoryField, IngestIssueCodes.Unrecognized, "This error category is not known, so the event was stored with the category Other."));
            }

            return category;
        }

        public EventCorrelationId? ReadCorrelationId(JsonElement? value)
        {
            if (!OptionalString(value, CorrelationIdField, out var text)
                || FromDomain(EventCorrelationId.Create(text), CorrelationIdField) is not { } correlationId)
            {
                return null;
            }

            var redacted = Redact(CorrelationIdField, correlationId.Value);
            return ReferenceEquals(redacted, correlationId.Value)
                ? correlationId
                : FromDomain(EventCorrelationId.Create(TextRules.Cut(redacted, EventCorrelationId.MaxLength)), CorrelationIdField);
        }

        public ExceptionDetails? ReadException(JsonElement? value)
        {
            if (value is not { ValueKind: not JsonValueKind.Null } element)
            {
                return null;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                AddError(ExceptionField, IngestIssueCodes.InvalidType, "exception must be an object with at least a type.");
                return null;
            }

            var errorsBefore = _errors.Count;
            var fields = Collect(element, ExceptionFieldIndex, ExceptionFields, prefix: ExceptionField + ".", sourceIndex: null);
            var type = RequiredString(fields[0], "exception.type", out var typeText)
                ? ReadLimitedText(fields[0], "exception.type", ExceptionDetails.TypeMaxLength, typeText.Trim())
                : null;
            var message = ReadLimitedText(fields[1], "exception.message", ExceptionDetails.MessageMaxLength);
            var stackTrace = ReadLimitedText(fields[2], "exception.stackTrace", ExceptionDetails.StackTraceMaxLength);
            var location = ReadLimitedText(fields[3], "exception.location", ExceptionDetails.ReportedLocationMaxLength);
            return _errors.Count > errorsBefore ? null : FromDomain(ExceptionDetails.Create(type, message, stackTrace, location), "exception.type");
        }

        public Dictionary<string, string>? ReadAttributes(JsonElement? value)
        {
            if (value is not { ValueKind: not JsonValueKind.Null } element)
            {
                return null;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                AddError(AttributesField, IngestIssueCodes.InvalidType, "attributes must be an object of names and values.");
                return null;
            }

            if (element.EnumerateObject().Count() > Event.MaxAttributes)
            {
                AddError(AttributesField, IngestIssueCodes.InvalidValue, $"attributes must not have more than {Event.MaxAttributes} entries.");
                return null;
            }

            var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                var name = property.Name;
                var validName = Event.IsValidAttributeKey(name);
                var field = validName ? AttributesField + "." + name : AttributesField;
                if (!seen.Add(name))
                {
                    AddError(field, IngestIssueCodes.InvalidValue, "This attribute is given more than once.");
                }
                else if (TryReadAttributeValue(property.Value, field, out var text))
                {
                    // An invalid name is passed on, so the domain reports it.
                    if (!validName)
                    {
                        attributes[name] = text;
                    }
                    else if (!attributeNames.IsAllowed(name))
                    {
                        _warnings.Add(new IngestIssue(field, IngestIssueCodes.NotAllowed, "This attribute is not on the approved list, so it was not stored."));
                    }
                    else if (attributeNames.IsSensitive(name))
                    {
                        attributes[name] = AttributeNamePolicy.RedactedValue;
                        CountRedactions(field, 1);
                    }
                    else
                    {
                        attributes[name] = TextRules.Cut(Redact(field, text), Event.AttributeValueMaxLength);
                    }
                }
            }

            return attributes;
        }

        /// <summary>
        /// Optional text with a limit on its length as sent: redacted, then cut back to the limit in case a marker made
        /// it longer. <paramref name="text"/> is the already-read value of a required field.
        /// </summary>
        public string? ReadLimitedText(JsonElement? value, string field, int maxLength, string? text = null)
        {
            if (text is null && !OptionalString(value, field, out text))
            {
                return null;
            }

            if (text.Length > maxLength)
            {
                AddError(field, IngestIssueCodes.InvalidValue,
                    string.Create(CultureInfo.InvariantCulture, $"{field} must not be longer than {maxLength:N0} characters."));
                return null;
            }

            return TextRules.Cut(Redact(field, text), maxLength);
        }

        public void AddDomainErrors(DomainError error)
        {
            foreach (var detail in error.Flatten())
            {
                AddError(detail.Target ?? EventField, IngestIssueCodes.InvalidValue, detail.Message);
            }
        }

        private bool TryReadAttributeValue(JsonElement value, string field, out string text)
        {
            text = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()!,
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null!,
            };

            if (text is null)
            {
                AddError(field, IngestIssueCodes.InvalidType, "Attribute values must be text, numbers or true/false.");
                return false;
            }

            if (text.Length > Event.AttributeValueMaxLength)
            {
                AddError(field, IngestIssueCodes.InvalidValue,
                    string.Create(CultureInfo.InvariantCulture, $"Attribute values must not be longer than {Event.AttributeValueMaxLength:N0} characters."));
                return false;
            }

            return true;
        }

        private bool RequiredString(JsonElement? value, string field, out string text)
        {
            text = string.Empty;
            if (value is not { ValueKind: not JsonValueKind.Null } element)
            {
                AddError(field, IngestIssueCodes.Required, $"{field} is required.");
                return false;
            }

            if (element.ValueKind != JsonValueKind.String)
            {
                AddError(field, IngestIssueCodes.InvalidType, $"{field} must be a string.");
                return false;
            }

            text = element.GetString()!;
            if (string.IsNullOrWhiteSpace(text))
            {
                AddError(field, IngestIssueCodes.Required, $"{field} is required.");
                return false;
            }

            return true;
        }

        /// <summary>False when absent, null or blank (an empty optional value counts as not sent) or not a string.</summary>
        private bool OptionalString(JsonElement? value, string field, out string text)
        {
            text = string.Empty;
            if (value is not { ValueKind: not JsonValueKind.Null } element)
            {
                return false;
            }

            if (element.ValueKind != JsonValueKind.String)
            {
                AddError(field, IngestIssueCodes.InvalidType, $"{field} must be a string.");
                return false;
            }

            text = element.GetString()!;
            return !string.IsNullOrWhiteSpace(text);
        }

        private bool OptionalNumber(JsonElement? value, string field, out JsonElement number)
        {
            number = default;
            if (value is not { ValueKind: not JsonValueKind.Null } element)
            {
                return false;
            }

            if (element.ValueKind != JsonValueKind.Number)
            {
                AddError(field, IngestIssueCodes.InvalidType, $"{field} must be a number.");
                return false;
            }

            number = element;
            return true;
        }

        /// <summary>Redacts free text. Returns the same instance when nothing was found.</summary>
        private string Redact(string field, string text)
        {
            var redacted = redactor.Redact(text);
            if (redacted.Count == 0)
            {
                return text;
            }

            CountRedactions(field, redacted.Count);
            return redacted.Text!;
        }

        private void CountRedactions(string field, int count)
        {
            Redactions += count;
            _redactionsByField[field] = _redactionsByField.GetValueOrDefault(field) + count;
        }

        private T? FromDomain<T>(Result<T> result, string field)
            where T : class
        {
            if (result.IsSuccess)
            {
                return result.Value;
            }

            foreach (var detail in result.Error!.Flatten())
            {
                AddError(detail.Target ?? field, IngestIssueCodes.InvalidValue, detail.Message);
            }

            return null;
        }

        private void AddError(string field, string code, string message) => _errors.Add(new IngestIssue(field, code, message));

        /// <summary>
        /// <see cref="JsonElement.TryGetDateTimeOffset"/> takes a value without an offset as local time; that is refused.
        /// (It also refuses a lowercase <c>z</c>, so only <c>Z</c> is looked for.)
        /// </summary>
        private static bool HasOffset(string text) =>
            text.Length > 6 && (text[^1] == 'Z' || (text[^6] is '+' or '-' && text[^3] == ':'));
    }
}

/// <summary>The outcome of reading one event: a valid event with its warnings, or the errors that reject it.</summary>
public sealed record EventReadResult
{
    private EventReadResult()
    {
    }

    /// <summary>The event ID, when it was valid (echoed in the result even for a rejected event).</summary>
    public string? EventId { get; private init; }

    /// <summary>The event to store; null when rejected.</summary>
    public Event? ValidEvent { get; private init; }

    public IReadOnlyList<IngestIssue> Errors { get; private init; } = [];

    public IReadOnlyList<IngestIssue> Warnings { get; private init; } = [];

    public static EventReadResult Accepted(Event validEvent, IReadOnlyList<IngestIssue> warnings)
    {
        ArgumentNullException.ThrowIfNull(validEvent);
        return new EventReadResult { EventId = validEvent.ClientEventId.Value, ValidEvent = validEvent, Warnings = warnings };
    }

    public static EventReadResult Rejected(string? eventId, IReadOnlyList<IngestIssue> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.Count == 0
            ? throw new ArgumentException("A rejected event has at least one error.", nameof(errors))
            : new EventReadResult { EventId = eventId, Errors = errors };
    }
}
