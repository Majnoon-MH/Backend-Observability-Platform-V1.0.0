using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>Loads and adds people. Loaded users are tracked: changes are saved by <see cref="Common.IUnitOfWork"/>.</summary>
public interface IPlatformUserRepository
{
    Task<PlatformUser?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken);

    Task<bool> AnyActiveSuperAdministratorAsync(CancellationToken cancellationToken);

    Task<PlatformUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the lock that every change removing an active SuperAdministrator takes (held until the change is saved or
    /// dropped), then counts the active SuperAdministrators other than <paramref name="exceptUserId"/>. Two such changes
    /// can therefore never both see "one other is left" (D-060).
    /// </summary>
    Task<int> LockAndCountOtherActiveSuperAdministratorsAsync(Guid exceptUserId, CancellationToken cancellationToken);

    void Add(PlatformUser user);
}
