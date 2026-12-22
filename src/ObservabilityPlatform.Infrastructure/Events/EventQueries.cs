using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;
using DomainErrorCategory = ObservabilityPlatform.Domain.Events.ErrorCategory;
using DomainEvent = ObservabilityPlatform.Domain.Events.Event;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.Infrastructure.Events;

/// <summary>
/// Event search and details (ARCHITECTURE section 7.5). The count and the page share one filter, which always
/// includes the person's scope; a list row reads only the columns it shows, never stack traces or attributes.
/// The count stops one past <see cref="EventSearchResponse.MaxTotalCount"/> (D-051), so no search reads more than
/// that many index entries to count, however much data the period holds.
/// </summary>
internal sealed class EventQueries(PlatformDbContext dbContext) : IEventQueries
{
    public async Task<EventSearchResponse> SearchAsync(EventSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var matching = Matching(criteria, scope);
        var counted = await CappedCountAsync(matching, cancellationToken);
        var totalCount = Math.Min(counted, EventSearchResponse.MaxTotalCount);

        var page = criteria.Page;

        return new EventSearchResponse(
            new Period(criteria.Period.From, criteria.Period.To),
            await ListPageAsync(dbContext, matching, criteria.Sort, page, cancellationToken),
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount),
            TotalCountCapped: counted > EventSearchResponse.MaxTotalCount);
    }

    public async Task<StoredEvent?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken)
    {
        var row = await dbContext.Events
            .AsNoTracking()
            .WithinScope(scope, occurrence => occurrence.SourceId)
            .Where(occurrence => occurrence.Id == id)
            .Select(occurrence => new
            {
                Event = occurrence,
                SourceName = dbContext.Sources.Where(source => source.Id == occurrence.SourceId).Select(source => source.Name).First(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new StoredEvent(row.Event, row.SourceName);
    }

    /// <summary>How many events match, counting at most one past <see cref="EventSearchResponse.MaxTotalCount"/> (D-051).</summary>
    internal static Task<long> CappedCountAsync(IQueryable<DomainEvent> matching, CancellationToken cancellationToken) =>
        matching.Take(EventSearchResponse.MaxTotalCount + 1).LongCountAsync(cancellationToken);

    /// <summary>
    /// One page of the matching events as list items: only the columns a list shows, never stack traces or attributes.
    /// The inner query finds the page's IDs, which the search indexes can do alone (D-068); only those events are read.
    /// </summary>
    internal static async Task<List<EventListItem>> ListPageAsync(
        PlatformDbContext dbContext, IQueryable<DomainEvent> matching, EventSort sort, PageRequest page, CancellationToken cancellationToken)
    {
        var ids = Ordered(matching, sort).Skip(page.Skip).Take(page.PageSize).Select(occurrence => occurrence.Id);
        var rows = await Ordered(dbContext.Events.AsNoTracking().Where(occurrence => ids.Contains(occurrence.Id)), sort)
            .Select(occurrence => new
            {
                occurrence.Id,
                occurrence.ClientEventId,
                occurrence.SourceId,
                SourceName = dbContext.Sources.Where(source => source.Id == occurrence.SourceId).Select(source => source.Name).First(),
                occurrence.OccurredAt,
                occurrence.ReceivedAt,
                occurrence.Severity,
                occurrence.Environment,
                occurrence.Endpoint,
                occurrence.HttpStatus,
                occurrence.DurationMs,
                occurrence.Message,
                occurrence.ErrorCategory,
                occurrence.CorrelationId,
                occurrence.IncidentId,
                ExceptionType = occurrence.Exception == null ? null : occurrence.Exception.Type,
                occurrence.RedactionCount,
            })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new EventListItem(
            row.Id,
            row.ClientEventId.Value,
            row.SourceId,
            row.SourceName,
            row.OccurredAt,
            row.ReceivedAt,
            EventMapping.ToContract(row.Severity),
            EventMapping.EnvironmentOrNull(row.Environment),
            row.Endpoint?.Value,
            row.HttpStatus,
            row.DurationMs,
            row.Message,
            EventMapping.ToContract(row.ErrorCategory),
            row.CorrelationId?.Value,
            row.IncidentId,
            HasException: row.ExceptionType is not null,
            row.ExceptionType,
            row.RedactionCount))];
    }

    /// <summary>Newest first, or longest first with the events without a duration last (the stored sort key, D-050).</summary>
    private static IOrderedQueryable<DomainEvent> Ordered(IQueryable<DomainEvent> events, EventSort sort) =>
        sort == EventSort.Longest
            ? events
                .OrderByDescending(occurrence => EF.Property<double>(occurrence, EventConfiguration.DurationSort))
                .ThenByDescending(occurrence => occurrence.OccurredAt)
                .ThenByDescending(occurrence => occurrence.Id)
            : events.OrderByDescending(occurrence => occurrence.OccurredAt).ThenByDescending(occurrence => occurrence.Id);

    /// <summary>The scope, the period and every filter that was given; several values of one filter match any of them.</summary>
    private IQueryable<DomainEvent> Matching(EventSearchCriteria criteria, SourceScope scope)
    {
        var (from, to) = (criteria.Period.From, criteria.Period.To);
        var events = dbContext.Events
            .AsNoTracking()
            .WithinScope(scope, occurrence => occurrence.SourceId)
            .Where(occurrence => occurrence.OccurredAt >= from && occurrence.OccurredAt < to);

        if (criteria.SourceIds.Count > 0)
        {
            List<Guid> sourceIds = [.. criteria.SourceIds];
            events = events.Where(occurrence => sourceIds.Contains(occurrence.SourceId));
        }

        if (criteria.Severities.Count > 0)
        {
            List<DomainSeverity> severities = [.. criteria.Severities];
            events = events.Where(occurrence => severities.Contains(occurrence.Severity));
        }

        if (criteria.ErrorCategories.Count > 0)
        {
            List<DomainErrorCategory?> categories = [.. criteria.ErrorCategories.Select(category => (DomainErrorCategory?)category)];
            events = events.Where(occurrence => categories.Contains(occurrence.ErrorCategory));
        }

        if (criteria.Endpoint is { } endpoint)
        {
            events = events.Where(occurrence => occurrence.Endpoint == endpoint);
        }

        if (criteria.CorrelationId is { } correlationId)
        {
            events = events.Where(occurrence => occurrence.CorrelationId == correlationId);
        }

        return events;
    }
}
