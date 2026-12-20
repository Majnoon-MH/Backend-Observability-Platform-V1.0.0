using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;

namespace ObservabilityPlatform.Infrastructure.Administration;

internal sealed class SourceDirectory(PlatformDbContext dbContext) : ISourceDirectory
{
    public async Task<IReadOnlySet<Guid>> FindExistingAsync(IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        if (sourceIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        List<Guid> wanted = [.. sourceIds];
        var existing = await dbContext.Sources
            .AsNoTracking()
            .Where(source => wanted.Contains(source.Id))
            .Select(source => source.Id)
            .ToListAsync(cancellationToken);
        return existing.ToHashSet();
    }

    public async Task<PagedResponse<VisibleSource>> ListVisibleAsync(SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(page);
        var visible = dbContext.Sources.AsNoTracking().WithinScope(scope, source => source.Id);

        var totalCount = await visible.LongCountAsync(cancellationToken);
        var rows = await visible
            .OrderBy(source => EF.Property<string>(source, SourceConfiguration.NameKey))
            .ThenBy(source => source.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(source => new { source.Id, source.Name, source.Status })
            .ToListAsync(cancellationToken);

        return new PagedResponse<VisibleSource>(
            [.. rows.Select(row => new VisibleSource(row.Id, row.Name, SourceMapping.ToContract(row.Status)))],
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount));
    }
}
