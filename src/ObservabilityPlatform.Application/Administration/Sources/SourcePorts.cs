using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.Application.Administration.Sources;

/// <summary>Loads a source with its keys for a change (tracked), and adds new sources.</summary>
public interface ISourceRepository
{
    Task<DomainSource?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(DomainSource source);
}

/// <summary>Read models for the source administration screens. Nothing is tracked.</summary>
public interface ISourceQueries
{
    /// <summary>Sources ordered by name, optionally only those with <paramref name="status"/>.</summary>
    Task<PagedResponse<SourceListItem>> ListAsync(DomainSourceStatus? status, PageRequest page, CancellationToken cancellationToken);

    Task<SourceDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken);
}
