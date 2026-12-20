using Microsoft.EntityFrameworkCore;
using Npgsql;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// One <c>SaveChangesAsync</c> of the request's <see cref="PlatformDbContext"/> is one transaction. When a use case
/// opened a transaction to hold a lock while it checked something (D-060), saving commits that transaction. A unique
/// key that is already taken comes back as a <c>conflict</c>, and a stale concurrency token as a
/// <c>concurrency-conflict</c>; every other database failure is unexpected and propagates.
/// </summary>
internal sealed class UnitOfWork(PlatformDbContext dbContext) : IUnitOfWork
{
    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (dbContext.Database.CurrentTransaction is { } transaction)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(StorageErrors.ConcurrencyConflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        } uniqueViolation)
        {
            return Result.Failure(StorageErrors.ForUniqueViolation(uniqueViolation.ConstraintName));
        }
    }

    public void DiscardChanges() => dbContext.ChangeTracker.Clear();
}

/// <summary>The expected storage failures, as domain errors with messages a person can act on.</summary>
internal static class StorageErrors
{
    public const string SourceNameConstraint = "ux_sources_name_key";

    public static DomainError ConcurrencyConflict { get; } =
        new(DomainErrorCodes.ConcurrencyConflict, "Someone else changed this item. Reload it and try again.");

    public static DomainError ForUniqueViolation(string? constraintName) => constraintName switch
    {
        SourceNameConstraint => DomainError.Conflict("A source with this name already exists."),
        _ => DomainError.Conflict("This item already exists."),
    };
}
