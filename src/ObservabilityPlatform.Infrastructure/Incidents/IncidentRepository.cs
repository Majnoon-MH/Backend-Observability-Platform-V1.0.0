using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Incidents;

/// <summary>Incidents to change, tracked by the request's context; the unit of work saves them with the audit entry.</summary>
internal sealed class IncidentRepository(PlatformDbContext dbContext) : IIncidentRepository
{
    public Task<Incident?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Incidents.SingleOrDefaultAsync(incident => incident.Id == id, cancellationToken);

    public void AddStatusChange(Incident incident, IncidentStatusChange change)
    {
        ArgumentNullException.ThrowIfNull(incident);
        ArgumentNullException.ThrowIfNull(change);
        dbContext.IncidentStatusChanges.Add(change);

        // A review resets the counter to 0. Write it even when it was already 0 when the incident was read: ingestion
        // may have counted an occurrence since, and the update must not keep that stale count (ARCHITECTURE 7.4).
        if (change.ToStatus == IncidentStatus.Reviewed)
        {
            dbContext.Entry(incident).Property(item => item.OccurrencesSinceReview).IsModified = true;
        }
    }
}
