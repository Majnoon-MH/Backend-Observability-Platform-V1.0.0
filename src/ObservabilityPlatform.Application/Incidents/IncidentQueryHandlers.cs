using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Incidents;

/// <summary>
/// <c>GET /api/v1/incidents</c> (spec F4, D-055): the incidents of the person's sources that match, most recently seen
/// first by default. Every invalid value is explained (<c>400</c>), and a source outside the scope is refused like an
/// unknown one.
/// </summary>
public sealed class SearchIncidentsHandler(IIncidentQueries queries, SourceFilter sourceFilter)
{
    public async Task<Result<PagedResponse<IncidentListItem>>> HandleAsync(
        SignedInUser user, SearchIncidentsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var criteria = IncidentSearchCriteria.Parse(request);
        if (criteria.IsFailure)
        {
            return Result.Failure<PagedResponse<IncidentListItem>>(criteria.Error);
        }

        var scope = user.Scope;
        var sources = await sourceFilter.CheckAsync(criteria.Value.SourceIds, scope, cancellationToken);
        if (sources.IsFailure)
        {
            return Result.Failure<PagedResponse<IncidentListItem>>(sources.Error);
        }

        return Result.Success(await queries.SearchAsync(criteria.Value, scope, cancellationToken));
    }
}

/// <summary><c>GET /api/v1/incidents/{id}</c>: one incident of the person's sources, otherwise <c>404</c>.</summary>
public sealed class GetIncidentHandler(IIncidentQueries queries)
{
    public async Task<Result<IncidentDetails>> HandleAsync(SignedInUser user, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var details = await queries.FindAsync(id, user.Scope, cancellationToken);
        return details is null ? Result.Failure<IncidentDetails>(IncidentErrors.IncidentNotFound) : Result.Success(details);
    }
}

/// <summary>
/// <c>GET /api/v1/incidents/{id}/events</c> (spec F4: grouping is no proof of one root cause, so people can inspect
/// every occurrence): the incident's events, newest first, paged.
/// </summary>
public sealed class ListIncidentEventsHandler(IIncidentQueries queries)
{
    public async Task<Result<EventPage>> HandleAsync(SignedInUser user, Guid id, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var paging = PageRequest.Create(page, pageSize);
        if (paging.IsFailure)
        {
            return Result.Failure<EventPage>(paging.Error);
        }

        var events = await queries.EventsAsync(id, user.Scope, paging.Value, cancellationToken);
        return events is null ? Result.Failure<EventPage>(IncidentErrors.IncidentNotFound) : Result.Success(events);
    }
}

/// <summary><c>GET /api/v1/incidents/{id}/history</c> (spec F5): every status change, newest first, paged.</summary>
public sealed class GetIncidentHistoryHandler(IIncidentQueries queries)
{
    public async Task<Result<PagedResponse<IncidentHistoryItem>>> HandleAsync(
        SignedInUser user, Guid id, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var paging = PageRequest.Create(page, pageSize);
        if (paging.IsFailure)
        {
            return Result.Failure<PagedResponse<IncidentHistoryItem>>(paging.Error);
        }

        var history = await queries.HistoryAsync(id, user.Scope, paging.Value, cancellationToken);
        return history is null
            ? Result.Failure<PagedResponse<IncidentHistoryItem>>(IncidentErrors.IncidentNotFound)
            : Result.Success(history);
    }
}
