using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.Application.Ingestion;

/// <summary>Stores validated events (port; Infrastructure.Ingestion).</summary>
public interface IEventStore
{
    /// <summary>
    /// Stores the events that are not stored yet, in one transaction, and returns the IDs of those it stored. An event
    /// whose <c>(source, eventId)</c> is already stored is skipped (D-011), so a retried submission stores nothing twice.
    /// The events must have distinct event IDs per source.
    /// </summary>
    Task<IReadOnlySet<Guid>> StoreNewAsync(IReadOnlyList<Event> events, CancellationToken cancellationToken);
}
