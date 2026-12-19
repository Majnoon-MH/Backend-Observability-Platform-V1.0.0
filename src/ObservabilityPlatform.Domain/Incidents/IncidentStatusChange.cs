using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// One entry of an incident's status history (spec F5: who, when, from, to, optional note). Immutable and kept apart
/// from the audit log; the database rejects updates and deletes of the table (D-017).
/// </summary>
public sealed class IncidentStatusChange
{
    private IncidentStatusChange()
    {
    }

    public Guid Id { get; private set; }

    public Guid IncidentId { get; private set; }

    public IncidentStatus FromStatus { get; private set; }

    public IncidentStatus ToStatus { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public Guid ChangedByUserId { get; private set; }

    /// <summary>The display name at the time of the change, so history stays readable after renames.</summary>
    public string ChangedByDisplay { get; private set; } = string.Empty;

    public string? Note { get; private set; }

    internal static IncidentStatusChange Record(
        Guid id, Guid incidentId, IncidentStatus from, IncidentStatus to, UserReference changedBy, string? note, DateTimeOffset changedAt) =>
        new()
        {
            Id = id,
            IncidentId = incidentId,
            FromStatus = from,
            ToStatus = to,
            ChangedAt = changedAt,
            ChangedByUserId = changedBy.UserId,
            ChangedByDisplay = changedBy.DisplayName,
            Note = note,
        };
}
