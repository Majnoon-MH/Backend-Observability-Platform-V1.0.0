using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using DomainRole = ObservabilityPlatform.Domain.Identity.Role;

namespace ObservabilityPlatform.Application.Administration.Users;

/// <summary><c>GET /api/v1/admin/users</c> (<c>users.read</c>): people by display name, optionally filtered.</summary>
public sealed class ListUsersHandler(IUserQueries queries)
{
    public async Task<Result<PagedResponse<UserListItem>>> HandleAsync(SearchUsersRequest request, CancellationToken cancellationToken)
    {
        var criteria = UserSearchCriteria.Parse(request);
        return criteria.IsFailure
            ? Result.Failure<PagedResponse<UserListItem>>(criteria.Error)
            : Result.Success(await queries.ListAsync(criteria.Value, cancellationToken));
    }
}

/// <summary><c>GET /api/v1/admin/users/{id}</c> (<c>users.read</c>).</summary>
public sealed class GetUserHandler(IUserQueries queries)
{
    public async Task<Result<UserDetails>> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var details = await queries.FindDetailsAsync(id, cancellationToken);
        return details is null ? Result.Failure<UserDetails>(UserErrors.UserNotFound) : Result.Success(details);
    }
}

/// <summary>
/// The common steps of a user change (D-060): load the person, apply the privilege rules, keep one active
/// SuperAdministrator (counted under a lock), apply the change, audit it with before/after, save, answer the details.
/// </summary>
public abstract class UserChangeHandler(
    IPlatformUserRepository users, IUserQueries queries, IUnitOfWork unitOfWork, IAuditTrail auditTrail)
{
    protected async Task<Result<UserDetails>> ChangeAsync(
        SignedInUser actor,
        Guid userId,
        Func<PlatformUser, Result> rules,
        Func<PlatformUser, bool> removesASuperAdministrator,
        Func<PlatformUser, Result<(string Action, string Before, string After)>> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var target = await users.FindByIdAsync(userId, cancellationToken);
        if (target is null)
        {
            return Result.Failure<UserDetails>(UserErrors.UserNotFound);
        }

        var allowed = rules(target);
        if (allowed.IsFailure)
        {
            return Result.Failure<UserDetails>(allowed.Error);
        }

        if (removesASuperAdministrator(target) && await users.LockAndCountOtherActiveSuperAdministratorsAsync(target.Id, cancellationToken) == 0)
        {
            return Result.Failure<UserDetails>(UserErrors.LastSuperAdministrator);
        }

        var changed = change(target);
        if (changed.IsFailure)
        {
            return Result.Failure<UserDetails>(changed.Error);
        }

        auditTrail.Record(new AuditDraft
        {
            Action = changed.Value.Action,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.User,
            TargetId = target.Id.ToString(),
            Before = changed.Value.Before,
            After = changed.Value.After,
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure<UserDetails>(saved.Error);
        }

        var details = await queries.FindDetailsAsync(target.Id, cancellationToken);
        return details is null ? Result.Failure<UserDetails>(UserErrors.UserNotFound) : Result.Success(details);
    }
}

/// <summary><c>PUT /api/v1/admin/users/{id}/roles</c> (<c>users.manage</c> + MFA): the complete set of roles.</summary>
public sealed class SetUserRolesHandler(IPlatformUserRepository users, IUserQueries queries, IUnitOfWork unitOfWork, IAuditTrail auditTrail)
    : UserChangeHandler(users, queries, unitOfWork, auditTrail)
{
    public const string RolesRequiredMessage = "roles is required: the complete list of roles (an empty list removes them all).";

    public Task<Result<UserDetails>> HandleAsync(SignedInUser actor, Guid userId, SetUserRolesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Roles is null)
        {
            return Task.FromResult(Result.Failure<UserDetails>(DomainError.Validation(RolesRequiredMessage, "roles")));
        }

        var roles = new HashSet<DomainRole>();
        foreach (var name in request.Roles)
        {
            if (!UserRoles.TryParse(name?.Trim(), out var role))
            {
                return Task.FromResult(Result.Failure<UserDetails>(DomainError.Validation(UserRoles.RoleMessage, "roles")));
            }

            roles.Add(role);
        }

        return ChangeAsync(
            actor,
            userId,
            target => PrivilegeRules.CanSetRoles(actor.Id, actor.Permissions, target, roles),
            target => PrivilegeRules.RemovesAnActiveSuperAdministrator(target, newRoles: roles),
            target =>
            {
                var before = AuditJson.Serialize(new { roles = UserRoles.Names(target.Roles) });
                var set = target.SetRoles(roles);
                return set.IsFailure
                    ? Result.Failure<(string, string, string)>(set.Error)
                    : Result.Success((AuditActions.UserRolesChanged, before, AuditJson.Serialize(new { roles = UserRoles.Names(target.Roles) })));
            },
            cancellationToken);
    }
}

/// <summary><c>PUT /api/v1/admin/users/{id}/source-access</c> (<c>users.manage</c> + MFA): every source, or a list.</summary>
public sealed class SetUserSourceAccessHandler(
    IPlatformUserRepository users, IUserQueries queries, IUnitOfWork unitOfWork, IAuditTrail auditTrail, ISourceDirectory directory)
    : UserChangeHandler(users, queries, unitOfWork, auditTrail)
{
    public const string AllSourcesRequiredMessage = "allSources is required: true for every source, false for the sources in sourceIds.";

    public async Task<Result<UserDetails>> HandleAsync(
        SignedInUser actor, Guid userId, SetUserSourceAccessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        if (request.AllSources is not { } allSources)
        {
            return Result.Failure<UserDetails>(DomainError.Validation(AllSourcesRequiredMessage, "allSources"));
        }

        var sourceIds = request.SourceIds?.ToHashSet() ?? [];
        if (sourceIds.Count > 0)
        {
            var existing = await directory.FindExistingAsync(sourceIds, cancellationToken);
            var unknown = sourceIds.Where(id => !existing.Contains(id)).Order().ToList();
            if (unknown.Count > 0)
            {
                return Result.Failure<UserDetails>(DomainError.Validation(
                    [.. unknown.Select(id => DomainError.Validation($"The source {id} doesn't exist.", "sourceIds"))]));
            }
        }

        return await ChangeAsync(
            actor,
            userId,
            target => PrivilegeRules.CanChange(actor.Id, actor.Permissions, target),
            _ => false,
            target =>
            {
                var before = Snapshot(target);
                var set = target.SetSourceScope(allSources, sourceIds);
                return set.IsFailure
                    ? Result.Failure<(string, string, string)>(set.Error)
                    : Result.Success((AuditActions.UserSourceAccessChanged, before, Snapshot(target)));
            },
            cancellationToken);
    }

    private static string Snapshot(PlatformUser user) =>
        AuditJson.Serialize(new { allSources = user.AllSources, sourceIds = user.ExplicitSourceIds.Order().ToList() });
}

/// <summary>The two status changes of a person.</summary>
public enum UserStatusChange
{
    Disable,
    Enable,
}

/// <summary>
/// <c>POST /api/v1/admin/users/{id}/disable</c> and <c>/enable</c> (<c>users.manage</c> + MFA). A disabled person is
/// refused from their next request on, even with a valid token.
/// </summary>
public sealed class ChangeUserStatusHandler(
    IPlatformUserRepository users, IUserQueries queries, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
    : UserChangeHandler(users, queries, unitOfWork, auditTrail)
{
    public Task<Result<UserDetails>> HandleAsync(SignedInUser actor, Guid userId, UserStatusChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return ChangeAsync(
            actor,
            userId,
            target => PrivilegeRules.CanChange(actor.Id, actor.Permissions, target),
            target => change == UserStatusChange.Disable && PrivilegeRules.RemovesAnActiveSuperAdministrator(target, disabling: true),
            target =>
            {
                var before = AuditJson.Serialize(new { status = target.Status.ToString() });
                var now = timeProvider.GetUtcNow();
                var (result, action) = change switch
                {
                    UserStatusChange.Disable => (target.Disable(actor.Id, now), AuditActions.UserDisabled),
                    UserStatusChange.Enable => (target.Enable(actor.Id, now), AuditActions.UserEnabled),
                    _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown status change."),
                };
                return result.IsFailure
                    ? Result.Failure<(string, string, string)>(result.Error)
                    : Result.Success((action, before, AuditJson.Serialize(new { status = target.Status.ToString() })));
            },
            cancellationToken);
    }
}
