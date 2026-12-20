using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Infrastructure.Events;
using ObservabilityPlatform.Infrastructure.Persistence;
using DomainIncident = ObservabilityPlatform.Domain.Incidents.Incident;
using DomainIncidentStatus = ObservabilityPlatform.Domain.Incidents.IncidentStatus;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.Infrastructure.Incidents;

/// <summary>
/// Incident lists and details (spec F4, F5, D-055). Every query starts from the person's scope; an incident outside it
/// reads exactly like one that doesn't exist.
/// </summary>
internal sealed class IncidentQueries(PlatformDbContext dbContext) : IIncidentQueries
{
    public async Task<PagedResponse<IncidentListItem>> SearchAsync(
        IncidentSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var matching = Matching(criteria, scope);
        var totalCount = await matching.LongCountAsync(cancellationToken);
        var ordered = criteria.Sort == IncidentSort.Occurrences
            ? matching.OrderByDescending(incident => incident.OccurrenceCount)
                .ThenByDescending(incident => incident.LastSeenAt)
                .ThenByDescending(incident => incident.Id)
            : matching.OrderByDescending(incident => incident.LastSeenAt).ThenByDescending(incident => incident.Id);
        var page = criteria.Page;
        var rows = await ordered
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(incident => new
            {
                Incident = incident,
                SourceName = dbContext.Sources.Where(source => source.Id == incident.SourceId).Select(source => source.Name).First(),
            })
            .ToListAsync(cancellationToken);

        return new PagedResponse<IncidentListItem>(
            [.. rows.Select(row => ToListItem(row.Incident, row.SourceName))], page.Page, page.PageSize, totalCount, page.TotalPages(totalCount));
    }

    public async Task<IncidentDetails?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken)
    {
        var row = await dbContext.Incidents
            .AsNoTracking()
            .WithinScope(scope, incident => incident.SourceId)
            .Where(incident => incident.Id == id)
            .Select(incident => new
            {
                Incident = incident,
                SourceName = dbContext.Sources.Where(source => source.Id == incident.SourceId).Select(source => source.Name).First(),
                LastChange = dbContext.IncidentStatusChanges
                    .Where(change => change.IncidentId == incident.Id)
                    .OrderByDescending(change => change.ChangedAt)
                    .ThenByDescending(change => change.Id)
                    .Select(change => new { change.ChangedByUserId, change.ChangedByDisplay })
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var item = ToListItem(row.Incident, row.SourceName);
        return new IncidentDetails(
            item.Id,
            item.Title,
            item.SourceId,
            item.SourceName,
            item.Environment,
            item.ExceptionType,
            item.Location,
            item.Endpoint,
            item.Severity,
            item.Status,
            item.StatusVersion,
            item.FirstSeenAt,
            item.LastSeenAt,
            item.OccurrenceCount,
            item.LastReviewedAt,
            item.OccurrencesSinceReview,
            row.Incident.StatusChangedAt,
            row.LastChange is null ? null : new ChangedBy(row.LastChange.ChangedByUserId, row.LastChange.ChangedByDisplay),
            IncidentMapping.AllowedNext(row.Incident.Status));
    }

    public async Task<EventPage?> EventsAsync(Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!await VisibleAsync(incidentId, scope, cancellationToken))
        {
            return null;
        }

        var matching = dbContext.Events.AsNoTracking().Where(occurrence => occurrence.IncidentId == incidentId);
        var counted = await EventQueries.CappedCountAsync(matching, cancellationToken);
        var totalCount = Math.Min(counted, EventSearchResponse.MaxTotalCount);
        return new EventPage(
            await EventQueries.ListPageAsync(dbContext, EventQueries.NewestFirst(matching), page, cancellationToken),
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount),
            TotalCountCapped: counted > EventSearchResponse.MaxTotalCount);
    }

    public async Task<PagedResponse<IncidentHistoryItem>?> HistoryAsync(
        Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!await VisibleAsync(incidentId, scope, cancellationToken))
        {
            return null;
        }

        var changes = dbContext.IncidentStatusChanges.AsNoTracking().Where(change => change.IncidentId == incidentId);
        var totalCount = await changes.LongCountAsync(cancellationToken);
        var rows = await changes
            .OrderByDescending(change => change.ChangedAt)
            .ThenByDescending(change => change.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<IncidentHistoryItem>(
            [.. rows.Select(change => new IncidentHistoryItem(
                change.Id,
                IncidentMapping.ToContract(change.FromStatus),
                IncidentMapping.ToContract(change.ToStatus),
                change.ChangedAt,
                new ChangedBy(change.ChangedByUserId, change.ChangedByDisplay),
                change.Note))],
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount));
    }

    private static IncidentListItem ToListItem(DomainIncident incident, string sourceName) => new(
        incident.Id,
        incident.Title,
        incident.SourceId,
        sourceName,
        EventMapping.EnvironmentOrNull(incident.Environment),
        IncidentMapping.ExceptionTypeOrNull(incident.ExceptionType),
        incident.Location,
        incident.Endpoint?.Value,
        EventMapping.ToContract(incident.Severity),
        IncidentMapping.ToContract(incident.Status),
        incident.StatusVersion,
        incident.FirstSeenAt,
        incident.LastSeenAt,
        incident.OccurrenceCount,
        incident.LastReviewedAt,
        incident.OccurrencesSinceReview);

    private Task<bool> VisibleAsync(Guid incidentId, SourceScope scope, CancellationToken cancellationToken) =>
        dbContext.Incidents.AsNoTracking()
            .WithinScope(scope, incident => incident.SourceId)
            .AnyAsync(incident => incident.Id == incidentId, cancellationToken);

    /// <summary>The scope and every filter that was given; several values of one filter match any of them.</summary>
    private IQueryable<DomainIncident> Matching(IncidentSearchCriteria criteria, SourceScope scope)
    {
        var incidents = dbContext.Incidents.AsNoTracking().WithinScope(scope, incident => incident.SourceId);
        if (criteria.LastSeenFrom is { } from)
        {
            incidents = incidents.Where(incident => incident.LastSeenAt >= from);
        }

        if (criteria.LastSeenTo is { } to)
        {
            incidents = incidents.Where(incident => incident.LastSeenAt < to);
        }

        if (criteria.Statuses.Count > 0)
        {
            List<DomainIncidentStatus> statuses = [.. criteria.Statuses];
            incidents = incidents.Where(incident => statuses.Contains(incident.Status));
        }

        if (criteria.Severities.Count > 0)
        {
            List<DomainSeverity> severities = [.. criteria.Severities];
            incidents = incidents.Where(incident => severities.Contains(incident.Severity));
        }

        if (criteria.SourceIds.Count > 0)
        {
            List<Guid> sourceIds = [.. criteria.SourceIds];
            incidents = incidents.Where(incident => sourceIds.Contains(incident.SourceId));
        }

        if (criteria.Endpoint is { } endpoint)
        {
            incidents = incidents.Where(incident => incident.Endpoint == endpoint);
        }

        return incidents;
    }
}
