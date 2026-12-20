using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Common;
using DomainIncident = ObservabilityPlatform.Domain.Incidents.Incident;
using DomainStatusChange = ObservabilityPlatform.Domain.Incidents.IncidentStatusChange;

namespace ObservabilityPlatform.Application.Incidents;

/// <summary>Reads incidents for people (port; Infrastructure.Incidents). Everything is limited to the given scope.</summary>
public interface IIncidentQueries
{
    Task<PagedResponse<IncidentListItem>> SearchAsync(IncidentSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken);

    /// <summary>Null when the incident doesn't exist or is outside the scope.</summary>
    Task<IncidentDetails?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken);

    /// <summary>The incident's events, newest first; null when the incident doesn't exist or is outside the scope.</summary>
    Task<EventPage?> EventsAsync(Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken);

    /// <summary>The incident's status history, newest first; null when the incident doesn't exist or is outside the scope.</summary>
    Task<PagedResponse<IncidentHistoryItem>?> HistoryAsync(Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Loads incidents to change them and stores their status changes (port; saved by <see cref="IUnitOfWork"/>).</summary>
public interface IIncidentRepository
{
    Task<DomainIncident?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Stores a status change: the incident's new state and the history record, in the next save.</summary>
    void AddStatusChange(DomainIncident incident, DomainStatusChange change);
}

/// <summary>The errors incident use cases share.</summary>
public static class IncidentErrors
{
    /// <summary>Also the answer for an incident outside the person's scope, so nothing tells the two apart (D-013).</summary>
    public static DomainError IncidentNotFound { get; } = DomainError.NotFound("The incident was not found.");
}
