using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.Infrastructure.Administration;

internal sealed class SourceRepository(PlatformDbContext dbContext) : ISourceRepository
{
    public Task<DomainSource?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Sources.Include(source => source.Keys).SingleOrDefaultAsync(source => source.Id == id, cancellationToken);

    public void Add(DomainSource source) => dbContext.Sources.Add(source);
}

internal sealed class SourceQueries(PlatformDbContext dbContext, TimeProvider timeProvider) : ISourceQueries
{
    public async Task<PagedResponse<SourceListItem>> ListAsync(
        DomainSourceStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var sources = dbContext.Sources.AsNoTracking();
        if (status is { } wanted)
        {
            sources = sources.Where(source => source.Status == wanted);
        }

        var totalCount = await sources.LongCountAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var rows = await sources
            .OrderBy(source => EF.Property<string>(source, SourceConfiguration.NameKey))
            .ThenBy(source => source.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(source => new
            {
                source.Id,
                source.Name,
                source.Description,
                source.Status,
                source.CreatedAt,
                ActiveKeyCount = source.Keys.Count(key => key.RevokedAt == null && (key.ExpiresAt == null || key.ExpiresAt > now)),
                LastUsedAt = source.Keys.Max(key => key.LastUsedAt),
            })
            .ToListAsync(cancellationToken);

        return new PagedResponse<SourceListItem>(
            [.. rows.Select(row => new SourceListItem(
                row.Id,
                row.Name,
                row.Description,
                SourceMapping.ToContract(row.Status),
                row.CreatedAt,
                row.ActiveKeyCount,
                row.LastUsedAt))],
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount));
    }

    public async Task<SourceDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken)
    {
        var source = await dbContext.Sources
            .AsNoTracking()
            .Include(candidate => candidate.Keys)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return source is null ? null : SourceMapping.ToDetails(source, timeProvider.GetUtcNow());
    }
}
