using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Common;

/// <summary>What people may know about registered sources, whatever their status.</summary>
public interface ISourceDirectory
{
    /// <summary>Which of <paramref name="sourceIds"/> belong to registered sources.</summary>
    Task<IReadOnlySet<Guid>> FindExistingAsync(IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken);

    /// <summary>The sources inside <paramref name="scope"/>, ordered by name ignoring case, then by ID.</summary>
    Task<PagedResponse<VisibleSource>> ListVisibleAsync(SourceScope scope, PageRequest page, CancellationToken cancellationToken);
}

/// <summary>
/// Checks the sources a person asked a query to narrow down to (ARCHITECTURE section 9.3). Each one must be inside
/// their <see cref="SourceScope"/> and exist. Both failures get the same message, so the answer reveals nothing
/// about sources the person can't see, and a mistyped ID is explained instead of returning nothing (spec F3).
/// </summary>
public sealed class SourceFilter(ISourceDirectory directory)
{
    /// <summary>The most sources one query may name.</summary>
    public const int MaxSources = 50;

    public const string Target = "sourceId";

    public static string UnavailableMessage(Guid sourceId) =>
        $"The source {sourceId} doesn't exist or isn't one you can see.";

    public async Task<Result> CheckAsync(IReadOnlySet<Guid> requested, SourceScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(scope);
        if (requested.Count == 0)
        {
            return Result.Success();
        }

        // An explicit scope only lists registered sources (sources are never deleted), so only "every source" needs a lookup.
        var available = scope.AllSources
            ? await directory.FindExistingAsync(requested, cancellationToken)
            : scope.SourceIds;
        List<DomainError> unavailable =
        [
            .. requested.Where(sourceId => !available.Contains(sourceId))
                .Order()
                .Select(sourceId => DomainError.Validation(UnavailableMessage(sourceId), Target)),
        ];
        return unavailable.Count == 0 ? Result.Success() : Result.Failure(DomainError.Validation(unavailable));
    }
}
