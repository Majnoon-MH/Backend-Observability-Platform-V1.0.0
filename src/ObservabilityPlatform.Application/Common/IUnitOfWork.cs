using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// Saves every change of one use case in one transaction, audit entries included (D-017). A unique key that is
/// already taken (for example a source name) is an expected outcome: it comes back as a <c>conflict</c> failure.
/// </summary>
public interface IUnitOfWork
{
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Forgets the pending changes after a failed save, so the use case can read the current state again.</summary>
    void DiscardChanges();
}
