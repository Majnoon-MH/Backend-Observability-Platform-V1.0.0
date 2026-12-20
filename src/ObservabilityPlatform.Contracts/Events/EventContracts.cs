using ObservabilityPlatform.Contracts.Common;

namespace ObservabilityPlatform.Contracts.Events;

/// <summary>How serious an event is, least severe first.</summary>
public enum Severity
{
    Information,
    Warning,
    Error,
    Critical,
}

/// <summary>A broad kind of failure. Reported values that match none of these are stored as <see cref="Other"/>.</summary>
public enum ErrorCategory
{
    Validation,
    Database,
    Timeout,
    ExternalService,
    Authentication,
    Authorization,
    NotFound,
    Conflict,
    RateLimited,
    Internal,
    Other,
}

/// <summary>The order of a search: newest first (the default), or longest duration first.</summary>
public enum EventSort
{
    Newest,
    Longest,
}

/// <summary>
/// The query of <c>GET /api/v1/events</c>, as sent: every value is checked by the search, which explains each invalid
/// one instead of returning misleading results (spec F3). Blank values count as not given. The lists come from
/// repeated query parameters (<c>severity=Error&amp;severity=Critical</c>).
/// </summary>
public sealed record SearchEventsRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string>? Severities { get; init; }

    public string? Endpoint { get; init; }

    public IReadOnlyList<string>? ErrorCategories { get; init; }

    public IReadOnlyList<string>? SourceIds { get; init; }

    public string? CorrelationId { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>
/// One page of matching events, with the period that was searched and the number of matching events. That count
/// stops at <see cref="MaxTotalCount"/>, the deepest item paging reaches: when more events match,
/// <paramref name="TotalCountCapped"/> is true and the UI shows "10,000+" (D-051).
/// </summary>
public sealed record EventSearchResponse(
    Period Period,
    IReadOnlyList<EventListItem> Items,
    int Page,
    int PageSize,
    long TotalCount,
    long TotalPages,
    bool TotalCountCapped)
{
    /// <summary>The highest exact count, equal to the paging depth cap (D-019).</summary>
    public const int MaxTotalCount = 10_000;
}

/// <summary>
/// One event in a list (spec F2): when, how serious, which source, where, how it ended and how it relates to others.
/// <paramref name="EventId"/> is the ID the reporting application chose; <paramref name="Id"/> is the platform's.
/// </summary>
public sealed record EventListItem(
    Guid Id,
    string EventId,
    Guid SourceId,
    string SourceName,
    DateTimeOffset OccurredAt,
    DateTimeOffset ReceivedAt,
    Severity Severity,
    string? Environment,
    string? Endpoint,
    int? HttpStatus,
    double? DurationMs,
    string? Message,
    ErrorCategory? ErrorCategory,
    string? CorrelationId,
    Guid? IncidentId,
    bool HasException,
    string? ExceptionType,
    int RedactionCount);

/// <summary>
/// One event with everything that was stored about it. The exception's message and stack trace are included only
/// with <c>events.read-exception-details</c>; without it they are null and <paramref name="ExceptionDetailsHidden"/>
/// is true.
/// </summary>
public sealed record EventDetails(
    Guid Id,
    string EventId,
    Guid SourceId,
    string SourceName,
    DateTimeOffset OccurredAt,
    DateTimeOffset ReceivedAt,
    Severity Severity,
    string? Environment,
    string? Endpoint,
    int? HttpStatus,
    double? DurationMs,
    string? Message,
    ErrorCategory? ErrorCategory,
    string? CorrelationId,
    Guid? IncidentId,
    bool HasException,
    string? ExceptionType,
    int RedactionCount,
    EventExceptionInfo? Exception,
    bool ExceptionDetailsHidden,
    IReadOnlyDictionary<string, string> Attributes);

/// <summary>
/// The exception of an event. <paramref name="Location"/> is the normalized main location (for example
/// <c>Orders.OrderService.CreateAsync</c>); <paramref name="Message"/> and <paramref name="StackTrace"/> need
/// <c>events.read-exception-details</c>.
/// </summary>
public sealed record EventExceptionInfo(string Type, string? Location, string? Message, string? StackTrace);
