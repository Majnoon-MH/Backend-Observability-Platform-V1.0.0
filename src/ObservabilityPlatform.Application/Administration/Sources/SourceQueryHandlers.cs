using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Administration.Sources;

/// <summary><c>GET /api/v1/admin/sources</c>: sources by name, optionally filtered by status, one page at a time.</summary>
public sealed class ListSourcesHandler(ISourceQueries queries)
{
    public async Task<Result<PagedResponse<SourceListItem>>> HandleAsync(
        SourceStatus? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var paging = PageRequest.Create(page, pageSize);
        if (paging.IsFailure)
        {
            return Result.Failure<PagedResponse<SourceListItem>>(paging.Error);
        }

        var domainStatus = status is { } wanted ? SourceMapping.ToDomain(wanted) : (Domain.Sources.SourceStatus?)null;
        return Result.Success(await queries.ListAsync(domainStatus, paging.Value, cancellationToken));
    }
}

/// <summary><c>GET /api/v1/admin/sources/{id}</c>.</summary>
public sealed class GetSourceHandler(ISourceQueries queries)
{
    public async Task<Result<SourceDetails>> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var details = await queries.FindDetailsAsync(id, cancellationToken);
        return details is null
            ? Result.Failure<SourceDetails>(SourceErrors.SourceNotFound)
            : Result.Success(details);
    }
}
