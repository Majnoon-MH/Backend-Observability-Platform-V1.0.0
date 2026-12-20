using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Identity;

/// <summary>
/// What a person administering users may do to another user (spec §5.4–5.5, S10, D-060), beyond holding
/// <c>users.manage</c>: nobody changes their own roles, source access or status; only a SuperAdministrator
/// (<c>users.manage-privileged</c>) grants or removes Administrator or SuperAdministrator, or changes anything about a
/// user who holds one of them. Keeping one active SuperAdministrator is checked where the count is locked.
/// </summary>
public static class PrivilegeRules
{
    /// <summary>The roles that administer the platform.</summary>
    public static IReadOnlySet<Role> PrivilegedRoles { get; } = new HashSet<Role> { Role.Administrator, Role.SuperAdministrator };

    public static DomainError SelfChange { get; } = DomainError.Forbidden("You can't change your own roles, source access or status.");

    public static DomainError PrivilegedTarget { get; } =
        DomainError.Forbidden("Only a SuperAdministrator can change an Administrator or a SuperAdministrator.");

    public static DomainError PrivilegedRole { get; } =
        DomainError.Forbidden("Only a SuperAdministrator can grant or remove the Administrator and SuperAdministrator roles.");

    /// <summary>Whether the actor may change anything about <paramref name="target"/> (its source access or status).</summary>
    public static Result CanChange(Guid actorId, IReadOnlySet<string> actorPermissions, PlatformUser target)
    {
        ArgumentNullException.ThrowIfNull(actorPermissions);
        ArgumentNullException.ThrowIfNull(target);
        if (actorId == target.Id)
        {
            return Result.Failure(SelfChange);
        }

        return target.Roles.Overlaps(PrivilegedRoles) && !actorPermissions.Contains(PlatformPermissions.UsersManagePrivileged)
            ? Result.Failure(PrivilegedTarget)
            : Result.Success();
    }

    /// <summary>Whether the actor may give <paramref name="target"/> exactly <paramref name="roles"/>.</summary>
    public static Result CanSetRoles(Guid actorId, IReadOnlySet<string> actorPermissions, PlatformUser target, IReadOnlySet<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var allowed = CanChange(actorId, actorPermissions, target);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var changed = new HashSet<Role>(target.Roles);
        changed.SymmetricExceptWith(roles);
        return changed.Overlaps(PrivilegedRoles) && !actorPermissions.Contains(PlatformPermissions.UsersManagePrivileged)
            ? Result.Failure(PrivilegedRole)
            : Result.Success();
    }

    /// <summary>True when the change takes an active SuperAdministrator away (so at least one other must stay).</summary>
    public static bool RemovesAnActiveSuperAdministrator(PlatformUser target, IReadOnlySet<Role>? newRoles = null, bool disabling = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsActive || !target.Roles.Contains(Role.SuperAdministrator))
        {
            return false;
        }

        return disabling || (newRoles is not null && !newRoles.Contains(Role.SuperAdministrator));
    }
}
