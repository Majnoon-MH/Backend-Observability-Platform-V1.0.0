using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Events;
using DomainEvent = ObservabilityPlatform.Domain.Events.Event;

namespace ObservabilityPlatform.Application.Events;

/// <summary>Read models for event investigation (spec F2, F3). Nothing is tracked, and every query applies the scope.</summary>
public interface IEventQueries
{
    /// <summary>One page of the events that match, in the criteria's order, with the number that match in total.</summary>
    Task<EventSearchResponse> SearchAsync(EventSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken);

    /// <summary>The event with its source's current name, or null when it doesn't exist or is outside the scope.</summary>
    Task<StoredEvent?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken);
}

/// <summary>A stored event and the current name of its source.</summary>
public sealed record StoredEvent(DomainEvent Event, string SourceName);
