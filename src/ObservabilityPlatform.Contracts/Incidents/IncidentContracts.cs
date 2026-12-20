using ObservabilityPlatform.Contracts.Events;

namespace ObservabilityPlatform.Contracts.Incidents;

/// <summary>An incident's review status (spec F5, D-002). <c>New</c> is only ever the first status.</summary>
public enum IncidentStatus
{
    New,
    Reviewed,
    Muted,
    Reopened,
}

/// <summary>How incidents are ordered: most recently seen first (default), or most occurrences first.</summary>
public enum IncidentSort
{
    LastSeen,
    Occurrences,
}

/// <summary>
/// The query of <c>GET /api/v1/incidents</c> (D-055), as sent: values are checked by the handler, so every problem is
/// reported under its parameter. <see cref="From"/> and <see cref="To"/> filter on the last time an incident was seen.
/// </summary>
public sealed record SearchIncidentsRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string>? Statuses { get; init; }

    public IReadOnlyList<string>? Severities { get; init; }

    public IReadOnlyList<string>? SourceIds { get; init; }

    public string? Endpoint { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>An incident in a list (spec F4): what failed, where, how often, and its review status.</summary>
public sealed record IncidentListItem(
    Guid Id,
    string Title,
    Guid SourceId,
    string SourceName,
    string? Environment,
    string? ExceptionType,
    string? Location,
    string? Endpoint,
    Severity Severity,
    IncidentStatus Status,
    int StatusVersion,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    long OccurrenceCount,
    DateTimeOffset? LastReviewedAt,
    long OccurrencesSinceReview);

/// <summary>
/// One incident (<c>GET /api/v1/incidents/{id}</c>): the list fields, who changed the status last, and the statuses it
/// can move to now (<see cref="AllowedNextStatuses"/>, D-002), so a UI offers only those.
/// </summary>
public sealed record IncidentDetails(
    Guid Id,
    string Title,
    Guid SourceId,
    string SourceName,
    string? Environment,
    string? ExceptionType,
    string? Location,
    string? Endpoint,
    Severity Severity,
    IncidentStatus Status,
    int StatusVersion,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    long OccurrenceCount,
    DateTimeOffset? LastReviewedAt,
    long OccurrencesSinceReview,
    DateTimeOffset? StatusChangedAt,
    ChangedBy? StatusChangedBy,
    IReadOnlyList<IncidentStatus> AllowedNextStatuses);

/// <summary>Who made a change, with the name they had at the time.</summary>
public sealed record ChangedBy(Guid UserId, string DisplayName);

/// <summary>One entry of an incident's status history (spec F5): from, to, when, who and the optional note.</summary>
public sealed record IncidentHistoryItem(Guid Id, IncidentStatus FromStatus, IncidentStatus ToStatus, DateTimeOffset ChangedAt, ChangedBy ChangedBy, string? Note);

/// <summary>
/// The body of <c>POST /api/v1/incidents/{id}/status-changes</c>. <see cref="ExpectedVersion"/> is the
/// <c>statusVersion</c> the person saw: if someone changed the status since, the answer is <c>409 concurrency-conflict</c>.
/// </summary>
public sealed record ChangeIncidentStatusRequest(string? Status, string? Note, int? ExpectedVersion);

/// <summary>
/// A page of events (<c>GET /api/v1/incidents/{id}/events</c>), newest first. Like the event search, the total stops
/// at 10,000 (<see cref="TotalCountCapped"/>); the incident's own <c>occurrenceCount</c> is exact.
/// </summary>
public sealed record EventPage(IReadOnlyList<EventListItem> Items, int Page, int PageSize, long TotalCount, long TotalPages, bool TotalCountCapped);
