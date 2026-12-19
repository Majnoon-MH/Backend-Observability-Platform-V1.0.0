using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>Loads and adds people. Loaded users are tracked: changes are saved by <see cref="Common.IUnitOfWork"/>.</summary>
public interface IPlatformUserRepository
{
    Task<PlatformUser?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken);

    Task<bool> AnyActiveSuperAdministratorAsync(CancellationToken cancellationToken);

    void Add(PlatformUser user);
}
