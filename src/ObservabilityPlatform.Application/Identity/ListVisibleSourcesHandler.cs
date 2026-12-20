using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>
/// <c>GET /api/v1/me/sources</c> (D-053): the sources the signed-in person can see, ordered by name ignoring case, so
/// a UI can offer them as filters without the administrators' <c>sources.read</c>.
/// </summary>
public sealed class ListVisibleSourcesHandler(ISourceDirectory directory)
{
    public async Task<Result<PagedResponse<VisibleSource>>> HandleAsync(
        SignedInUser user, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var paging = PageRequest.Create(page, pageSize);
        if (paging.IsFailure)
        {
            return Result.Failure<PagedResponse<VisibleSource>>(paging.Error);
        }

        return Result.Success(await directory.ListVisibleAsync(user.Scope, paging.Value, cancellationToken));
    }
}
