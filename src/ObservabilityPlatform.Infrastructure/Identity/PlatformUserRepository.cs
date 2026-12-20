using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Identity;

/// <summary>Roles and source grants are owned collections, so they load with the user.</summary>
internal sealed class PlatformUserRepository(PlatformDbContext dbContext) : IPlatformUserRepository
{
    public Task<PlatformUser?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken) =>
        dbContext.PlatformUsers.SingleOrDefaultAsync(user => user.Issuer == issuer && user.Subject == subject, cancellationToken);

    public Task<bool> AnyActiveSuperAdministratorAsync(CancellationToken cancellationToken) =>
        dbContext.PlatformUsers.AnyAsync(
            user => user.Status == UserStatus.Active
                && user.RoleAssignments.Any(assignment => assignment.Role == Role.SuperAdministrator),
            cancellationToken);

    public void Add(PlatformUser user) => dbContext.PlatformUsers.Add(user);

    public Task<PlatformUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.PlatformUsers.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public async Task<int> LockAndCountOtherActiveSuperAdministratorsAsync(Guid exceptUserId, CancellationToken cancellationToken)
    {
        // The transaction stays open on the context: the unit of work commits it with the change, which releases the
        // lock; a request that ends without saving rolls it back when the context is disposed.
        if (dbContext.Database.CurrentTransaction is null)
        {
            await dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        await dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({SuperAdministratorChangesLock})", cancellationToken);
        return await dbContext.PlatformUsers.CountAsync(
            user => user.Id != exceptUserId
                && user.Status == UserStatus.Active
                && user.RoleAssignments.Any(assignment => assignment.Role == Role.SuperAdministrator),
            cancellationToken);
    }

    /// <summary>The advisory lock of changes that take an active SuperAdministrator away ("OBSSUPER" in ASCII).</summary>
    internal const long SuperAdministratorChangesLock = 0x4F42535355504552;
}
