using System.Text.Json;
using ObservabilityPlatform.Contracts.Common;

namespace ObservabilityPlatform.Contracts.Audit;

/// <summary>The query of <c>GET /api/v1/audit</c> (D-061), as sent; every invalid value is explained under its parameter.</summary>
public sealed record SearchAuditRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string>? Categories { get; init; }

    public IReadOnlyList<string>? Actions { get; init; }

    /// <summary>The actor's ID as recorded: a user's or source's ID, or the key ID a refused caller presented.</summary>
    public string? ActorId { get; init; }

    public string? TargetType { get; init; }

    public string? TargetId { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>Who acted: <c>User</c>, <c>Source</c>, <c>System</c> or <c>Anonymous</c> (a refused caller), with the name at the time.</summary>
public sealed record AuditActorItem(string Type, string? Id, string? Display);

/// <summary>What an entry is about: a type such as <c>incident</c>, <c>source</c>, <c>user</c> or <c>endpoint</c>, and its ID.</summary>
public sealed record AuditTargetItem(string Type, string? Id);

/// <summary>
/// One audit entry (spec F8, S9). <see cref="Before"/> and <see cref="After"/> are the recorded snapshots (never
/// secrets); security failures carry <see cref="OccurrenceCount"/> because they are counted per minute.
/// </summary>
public sealed record AuditEntryItem(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Category,
    string Action,
    AuditActorItem Actor,
    AuditTargetItem? Target,
    JsonElement? Before,
    JsonElement? After,
    string? Note,
    string Outcome,
    string? CorrelationId,
    string? ClientIp,
    int OccurrenceCount);

/// <summary>A page of audit entries, newest first, for an echoed period; the total stops at 10,000 like other searches.</summary>
public sealed record AuditSearchResponse(
    Period Period, IReadOnlyList<AuditEntryItem> Items, int Page, int PageSize, long TotalCount, long TotalPages, bool TotalCountCapped);

/// <summary>The query of <c>GET /api/v1/security/activity</c> (D-061).</summary>
public sealed record SecurityActivityRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string>? Actions { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>A caller with many refusals: a user, a source, or the key ID a refused caller presented.</summary>
public sealed record SecurityActorCount(string Type, string Id, string? Display, long Count);

/// <summary>A client address with many refusals.</summary>
public sealed record SecurityClientIpCount(string ClientIp, long Count);

/// <summary>
/// Refused requests in an echoed period (spec S9, S10): how many of each kind (failures are counted per minute, so
/// these sums count requests, not rows), the callers and addresses with the most, and the entries newest first.
/// </summary>
public sealed record SecurityActivityResponse(
    Period Period,
    IReadOnlyDictionary<string, long> Totals,
    IReadOnlyList<SecurityActorCount> TopActors,
    IReadOnlyList<SecurityClientIpCount> TopClientIps,
    IReadOnlyList<AuditEntryItem> Items,
    int Page,
    int PageSize,
    long TotalCount,
    long TotalPages,
    bool TotalCountCapped)
{
    public const int TopCount = 10;
}
