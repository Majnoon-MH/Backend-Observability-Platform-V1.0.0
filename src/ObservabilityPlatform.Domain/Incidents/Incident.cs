using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// A group of exceptions that look like the same failure (spec F4, F5). Keyed by
/// <c>(SourceId, Environment, Fingerprint)</c>. Invariants: <c>FirstSeenAt ≤ LastSeenAt</c>,
/// <c>OccurrenceCount ≥ 1</c>, <see cref="Severity"/> is the highest observed and never decreases, and the status
/// changes only through <see cref="ChangeStatus"/> (D-002).
/// Ingestion applies <see cref="RecordOccurrence"/> as one SQL upsert per batch (ARCHITECTURE section 7.1), so the SQL
/// must keep the same rules; integration tests compare the two.
/// </summary>
public sealed class Incident
{
    public const int NoteMaxLength = 1_000;

    /// <summary>The version of a new incident; each status change adds one (optimistic concurrency, ARCHITECTURE 7.4).</summary>
    public const int InitialStatusVersion = 1;

    private Incident()
    {
    }

    public Guid Id { get; private set; }

    public Guid SourceId { get; private set; }

    public EnvironmentName Environment { get; private set; } = EnvironmentName.None;

    public Fingerprint Fingerprint { get; private set; } = null!;

    public string Title { get; private set; } = string.Empty;

    /// <summary>The normalized exception type (<see cref="IncidentSignature.Missing"/> when nothing usable was reported).</summary>
    public string ExceptionType { get; private set; } = string.Empty;

    /// <summary>The normalized main location, or null when unknown.</summary>
    public string? Location { get; private set; }

    public Endpoint? Endpoint { get; private set; }

    public Severity Severity { get; private set; }

    public DateTimeOffset FirstSeenAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public long OccurrenceCount { get; private set; }

    public IncidentStatus Status { get; private set; }

    public int StatusVersion { get; private set; }

    public DateTimeOffset? StatusChangedAt { get; private set; }

    public Guid? StatusChangedByUserId { get; private set; }

    public DateTimeOffset? LastReviewedAt { get; private set; }

    /// <summary>Occurrences after the latest review (D-002): a reviewed incident that keeps happening is visible without reopening it.</summary>
    public long OccurrencesSinceReview { get; private set; }

    public IReadOnlyList<IncidentStatus> AllowedNextStatuses => IncidentStatusTransitions.AllowedFrom(Status);

    /// <summary>Creates the incident for the first occurrence of a signature.</summary>
    public static Incident Open(
        Guid id, Guid sourceId, EnvironmentName environment, IncidentSignature signature, Severity severity, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(signature);
        var at = occurredAt.ToUniversalTime();
        return new Incident
        {
            Id = id,
            SourceId = sourceId,
            Environment = environment,
            Fingerprint = signature.Fingerprint,
            Title = signature.Title,
            ExceptionType = signature.ExceptionType,
            Location = signature.Location == IncidentSignature.Missing ? null : signature.Location,
            Endpoint = signature.Endpoint,
            Severity = severity,
            FirstSeenAt = at,
            LastSeenAt = at,
            OccurrenceCount = 1,
            Status = IncidentStatus.New,
            StatusVersion = InitialStatusVersion,
        };
    }

    /// <summary>
    /// Counts one more newly stored occurrence. The status never changes here (D-002); an occurrence after the latest
    /// review only raises <see cref="OccurrencesSinceReview"/>.
    /// </summary>
    public void RecordOccurrence(Severity severity, DateTimeOffset occurredAt)
    {
        var at = occurredAt.ToUniversalTime();
        OccurrenceCount++;
        Severity = Severities.Max(Severity, severity);
        if (at < FirstSeenAt)
        {
            FirstSeenAt = at;
        }

        if (at > LastSeenAt)
        {
            LastSeenAt = at;
        }

        if (LastReviewedAt is { } reviewedAt && at > reviewedAt)
        {
            OccurrencesSinceReview++;
        }
    }

    /// <summary>
    /// Applies a review status change by a person (ARCHITECTURE section 7.4). Fails with <c>concurrency-conflict</c>
    /// when <paramref name="expectedVersion"/> is stale and with <c>invalid-status-transition</c> when D-002 doesn't
    /// allow the move. On success, returns the history record to store in the same transaction.
    /// </summary>
    public Result<IncidentStatusChange> ChangeStatus(
        IncidentStatus to, int expectedVersion, UserReference changedBy, string? note, Guid changeId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(changedBy);
        var trimmedNote = TextRules.TrimToNull(TextRules.ToStorable(note));
        if (trimmedNote?.Length > NoteMaxLength)
        {
            return Result.Failure<IncidentStatusChange>(
                DomainError.Validation($"The note must not be longer than {NoteMaxLength} characters.", "note"));
        }

        if (expectedVersion != StatusVersion)
        {
            return Result.Failure<IncidentStatusChange>(new DomainError(
                DomainErrorCodes.ConcurrencyConflict,
                "Someone else changed this incident's status. Reload it and try again.",
                "expectedVersion"));
        }

        if (!IncidentStatusTransitions.IsAllowed(Status, to))
        {
            var message = to == Status
                ? $"The incident is already {Status}."
                : $"An incident can't move from {Status} to {to}.";
            return Result.Failure<IncidentStatusChange>(
                new DomainError(DomainErrorCodes.InvalidStatusTransition, message, "status"));
        }

        var at = now.ToUniversalTime();
        var change = IncidentStatusChange.Record(changeId, Id, Status, to, changedBy, trimmedNote, at);
        Status = to;
        StatusVersion++;
        StatusChangedAt = at;
        StatusChangedByUserId = changedBy.UserId;
        if (to == IncidentStatus.Reviewed)
        {
            LastReviewedAt = at;
            OccurrencesSinceReview = 0;
        }

        return Result.Success(change);
    }
}
