using System.Net;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Audit;

/// <summary>What to record in the audit log; <see cref="AuditEntry.Record"/> adds the ID, the time and the category.</summary>
public sealed record AuditDraft
{
    public required string Action { get; init; }

    public required AuditActor Actor { get; init; }

    public AuditOutcome Outcome { get; init; } = AuditOutcome.Success;

    /// <summary>One of <see cref="AuditTargets"/>, or null for actions without a target.</summary>
    public string? TargetType { get; init; }

    public string? TargetId { get; init; }

    /// <summary>A JSON snapshot of the relevant state before the change. Never secrets, tokens or raw payloads.</summary>
    public string? Before { get; init; }

    /// <summary>A JSON snapshot of the relevant state after the change. Never secrets, tokens or raw payloads.</summary>
    public string? After { get; init; }

    public string? Note { get; init; }

    public string? CorrelationId { get; init; }

    public IPAddress? ClientIp { get; init; }

    /// <summary>More than 1 for security failures aggregated per minute (ARCHITECTURE section 9.6).</summary>
    public int OccurrenceCount { get; init; } = 1;
}

/// <summary>The kinds of records an audit entry can point at.</summary>
public static class AuditTargets
{
    public const string Incident = "incident";
    public const string Source = "source";
    public const string SourceKey = "source_key";
    public const string User = "user";
    public const string Endpoint = "endpoint";
}

/// <summary>
/// One immutable record of the audit log (spec F8, D-017). Written in the same transaction as the change it describes;
/// the database rejects updates and deletes. Entries are built by the platform, not from user input, so a broken rule
/// is a programming error (an exception), while free text is cut to length so that auditing never fails a change.
/// </summary>
public sealed class AuditEntry
{
    public const int TargetTypeMaxLength = 64;
    public const int TargetIdMaxLength = 128;
    public const int NoteMaxLength = 1_000;
    public const int CorrelationIdMaxLength = 128;

    private AuditEntry()
    {
    }

    public Guid Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public AuditCategory Category { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public ActorType ActorType { get; private set; }

    public string? ActorId { get; private set; }

    public string? ActorDisplay { get; private set; }

    public string? TargetType { get; private set; }

    public string? TargetId { get; private set; }

    public string? Before { get; private set; }

    public string? After { get; private set; }

    public string? Note { get; private set; }

    public AuditOutcome Outcome { get; private set; }

    public string? CorrelationId { get; private set; }

    public IPAddress? ClientIp { get; private set; }

    public int OccurrenceCount { get; private set; }

    public static AuditEntry Record(Guid id, DateTimeOffset occurredAt, AuditDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.Actor);
        var category = AuditActions.CategoryOf(draft.Action);
        if (!Enum.IsDefined(draft.Outcome))
        {
            throw new ArgumentException("The outcome is not valid.", nameof(draft));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(draft.OccurrenceCount, 1, nameof(draft));
        if (draft.TargetType is { Length: > TargetTypeMaxLength })
        {
            throw new ArgumentException($"The target type must not be longer than {TargetTypeMaxLength} characters.", nameof(draft));
        }

        return new AuditEntry
        {
            Id = id,
            OccurredAt = occurredAt.ToUniversalTime(),
            Category = category,
            Action = draft.Action,
            ActorType = draft.Actor.Type,
            ActorId = draft.Actor.Id,
            ActorDisplay = draft.Actor.Display,
            TargetType = draft.TargetType,
            TargetId = CutOrNull(draft.TargetId, TargetIdMaxLength),
            Before = draft.Before,
            After = draft.After,
            Note = CutOrNull(draft.Note, NoteMaxLength),
            Outcome = draft.Outcome,
            CorrelationId = CutOrNull(draft.CorrelationId, CorrelationIdMaxLength),
            ClientIp = draft.ClientIp,
            OccurrenceCount = draft.OccurrenceCount,
        };
    }

    private static string? CutOrNull(string? value, int maxLength) =>
        TextRules.TrimToNull(TextRules.ToStorable(value)) is { } trimmed ? TextRules.Truncate(trimmed, maxLength) : null;
}
