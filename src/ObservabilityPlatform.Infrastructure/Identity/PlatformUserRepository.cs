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
}
