using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Events;

/// <summary>
/// <c>GET /api/v1/events</c> (spec F3, Workflow B): the events of the person's sources that match, newest first by
/// default. Every invalid value is explained (<c>400</c>), and a source outside the person's scope is refused like an
/// unknown one, never silently dropped.
/// </summary>
public sealed class SearchEventsHandler(IEventQueries queries, SourceFilter sourceFilter, TimeProvider timeProvider)
{
    public async Task<Result<EventSearchResponse>> HandleAsync(
        SignedInUser user, SearchEventsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var criteria = EventSearchCriteria.Parse(request, timeProvider.GetUtcNow());
        if (criteria.IsFailure)
        {
            return Result.Failure<EventSearchResponse>(criteria.Error);
        }

        var scope = user.Scope;
        var sources = await sourceFilter.CheckAsync(criteria.Value.SourceIds, scope, cancellationToken);
        if (sources.IsFailure)
        {
            return Result.Failure<EventSearchResponse>(sources.Error);
        }

        return Result.Success(await queries.SearchAsync(criteria.Value, scope, cancellationToken));
    }
}

/// <summary>
/// <c>GET /api/v1/events/{id}</c> (spec F2): one event inside the person's scope, otherwise <c>404</c> as if it didn't
/// exist. The exception's message and stack trace need <c>events.read-exception-details</c>.
/// </summary>
public sealed class GetEventDetailsHandler(IEventQueries queries)
{
    public static DomainError EventNotFound { get; } = DomainError.NotFound("The event was not found.");

    public async Task<Result<EventDetails>> HandleAsync(SignedInUser user, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var stored = await queries.FindAsync(id, user.Scope, cancellationToken);
        return stored is null
            ? Result.Failure<EventDetails>(EventNotFound)
            : Result.Success(EventMapping.ToDetails(
                stored.Event, stored.SourceName, user.HasPermission(PlatformPermissions.EventsReadExceptionDetails)));
    }
}
