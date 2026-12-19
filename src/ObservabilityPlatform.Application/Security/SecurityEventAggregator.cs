using System.Net;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Application.Security;

/// <summary>A refused request worth recording (ARCHITECTURE section 9.6): a failed authentication, a denial, a missing MFA.</summary>
public sealed record SecurityEvent
{
    /// <summary>One of the <see cref="AuditCategory.Security"/> actions of <see cref="AuditActions"/>.</summary>
    public required string Action { get; init; }

    public required AuditActor Actor { get; init; }

    public string? TargetType { get; init; }

    public string? TargetId { get; init; }

    /// <summary>A short, fixed reason such as "expired token". Never a token, key, secret or payload.</summary>
    public string? Note { get; init; }

    public IPAddress? ClientIp { get; init; }

    public string? CorrelationId { get; init; }
}

/// <summary>An audit entry waiting to be written, with the time of its first occurrence.</summary>
public sealed record PendingAuditEntry(DateTimeOffset OccurredAt, AuditDraft Draft);

/// <summary>
/// Counts security events in memory per minute and per (action, actor, target, reason, IP), so a flood of bad
/// credentials becomes a few audit rows with <see cref="AuditDraft.OccurrenceCount"/> instead of a flood of writes.
/// Memory is bounded: past <see cref="MaxGroupsPerMinute"/> distinct groups, further events of a minute are counted in
/// one overflow group per action. Thread-safe; registered as a singleton and flushed in the background.
/// </summary>
public sealed class SecurityEventAggregator(TimeProvider timeProvider)
{
    public const int MaxGroupsPerMinute = 5_000;
    public const string OverflowNote = "Too many distinct callers in this minute; the rest are counted here.";

    private readonly Lock _gate = new();
    private readonly Dictionary<GroupKey, Group> _groups = [];
    private readonly Dictionary<DateTimeOffset, int> _groupsPerMinute = [];

    public void Record(SecurityEvent securityEvent)
    {
        ArgumentNullException.ThrowIfNull(securityEvent);
        if (AuditActions.CategoryOf(securityEvent.Action) != AuditCategory.Security)
        {
            throw new ArgumentException($"'{securityEvent.Action}' is not a security action.", nameof(securityEvent));
        }

        var now = timeProvider.GetUtcNow();
        var minute = MinuteOf(now);
        lock (_gate)
        {
            var key = GroupKey.From(minute, securityEvent);
            if (!_groups.ContainsKey(key) && _groupsPerMinute.GetValueOrDefault(minute) >= MaxGroupsPerMinute)
            {
                key = GroupKey.Overflow(minute, securityEvent.Action);
            }

            if (_groups.TryGetValue(key, out var group))
            {
                group.Count++;
            }
            else
            {
                Add(key, new Group(now, securityEvent.CorrelationId, securityEvent.Actor));
            }
        }
    }

    /// <summary>Takes the groups of finished minutes, or every group when <paramref name="includeCurrentMinute"/> is true.</summary>
    public IReadOnlyList<PendingAuditEntry> TakeCompleted(bool includeCurrentMinute)
    {
        var currentMinute = MinuteOf(timeProvider.GetUtcNow());
        lock (_gate)
        {
            var taken = _groups
                .Where(pair => includeCurrentMinute || pair.Key.Minute < currentMinute)
                .OrderBy(pair => pair.Value.FirstAt)
                .ToList();
            foreach (var (key, _) in taken)
            {
                _groups.Remove(key);
                if (--_groupsPerMinute[key.Minute] == 0)
                {
                    _groupsPerMinute.Remove(key.Minute);
                }
            }

            return [.. taken.Select(pair => new PendingAuditEntry(pair.Value.FirstAt, pair.Key.ToDraft(pair.Value)))];
        }
    }

    /// <summary>Puts entries back after a failed write: counts add up, and the earliest occurrence is kept.</summary>
    public void Restore(IEnumerable<PendingAuditEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        lock (_gate)
        {
            foreach (var entry in entries)
            {
                var key = GroupKey.FromDraft(MinuteOf(entry.OccurredAt), entry.Draft);
                if (_groups.TryGetValue(key, out var group))
                {
                    group.Count += entry.Draft.OccurrenceCount;
                    if (entry.OccurredAt < group.FirstAt)
                    {
                        group.FirstAt = entry.OccurredAt;
                        group.CorrelationId = entry.Draft.CorrelationId;
                    }
                }
                else
                {
                    Add(key, new Group(entry.OccurredAt, entry.Draft.CorrelationId, entry.Draft.Actor)
                    {
                        Count = entry.Draft.OccurrenceCount,
                    });
                }
            }
        }
    }

    private void Add(GroupKey key, Group group)
    {
        _groups[key] = group;
        _groupsPerMinute[key.Minute] = _groupsPerMinute.GetValueOrDefault(key.Minute) + 1;
    }

    private static DateTimeOffset MinuteOf(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
    }

    private sealed class Group(DateTimeOffset firstAt, string? correlationId, AuditActor actor)
    {
        public DateTimeOffset FirstAt { get; set; } = firstAt;

        public string? CorrelationId { get; set; } = correlationId;

        public AuditActor Actor { get; } = actor;

        public int Count { get; set; } = 1;
    }

    private readonly record struct GroupKey(
        DateTimeOffset Minute,
        string Action,
        ActorType ActorType,
        string? ActorId,
        string? TargetType,
        string? TargetId,
        string? Note,
        string? ClientIp)
    {
        public static GroupKey From(DateTimeOffset minute, SecurityEvent securityEvent) => new(
            minute,
            securityEvent.Action,
            securityEvent.Actor.Type,
            securityEvent.Actor.Id,
            securityEvent.TargetType,
            securityEvent.TargetId,
            securityEvent.Note,
            securityEvent.ClientIp?.ToString());

        public static GroupKey FromDraft(DateTimeOffset minute, AuditDraft draft) => new(
            minute, draft.Action, draft.Actor.Type, draft.Actor.Id, draft.TargetType, draft.TargetId, draft.Note, draft.ClientIp?.ToString());

        public static GroupKey Overflow(DateTimeOffset minute, string action) =>
            new(minute, action, ActorType.Anonymous, null, null, null, OverflowNote, null);

        public AuditDraft ToDraft(Group group) => new()
        {
            Action = Action,
            Actor = Note == OverflowNote ? AuditActor.Anonymous : group.Actor,
            Outcome = Action == AuditActions.AuthenticationFailed ? AuditOutcome.Failure : AuditOutcome.Denied,
            TargetType = TargetType,
            TargetId = TargetId,
            Note = Note,
            ClientIp = ClientIp is null ? null : IPAddress.Parse(ClientIp),
            CorrelationId = group.CorrelationId,
            OccurrenceCount = group.Count,
        };
    }
}
