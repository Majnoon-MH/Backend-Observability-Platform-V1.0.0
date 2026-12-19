using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>
/// Turns a validated token into the platform's view of the person (ARCHITECTURE section 9.1). A person seen for the
/// first time is provisioned <b>without roles</b> (deny by default), unless <see cref="BootstrapOptions"/> names them.
/// Profile changes and the last-seen time are saved at most once a minute. A disabled person is returned as such; the
/// caller refuses them.
/// </summary>
public sealed class SignInHandler(
    IPlatformUserRepository users,
    IUnitOfWork unitOfWork,
    IAuditTrail auditTrail,
    BootstrapOptions bootstrap,
    TimeProvider timeProvider)
{
    public async Task<Result<SignedInUser>> HandleAsync(SignInIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var now = timeProvider.GetUtcNow();
        var user = await users.FindByIdentityAsync(identity.Issuer, identity.Subject, cancellationToken);
        if (user is null)
        {
            var provisioned = await ProvisionAsync(identity, now, cancellationToken);
            if (provisioned.IsFailure)
            {
                return Result.Failure<SignedInUser>(provisioned.Error);
            }

            user = provisioned.Value;
        }
        else
        {
            user = await RefreshAsync(user, identity, now, cancellationToken);
        }

        return Result.Success(SignedInUser.From(user, identity.MfaAuthenticated));
    }

    private async Task<Result<PlatformUser>> ProvisionAsync(SignInIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var created = PlatformUser.Provision(
            Guid.CreateVersion7(), identity.Issuer, identity.Subject, identity.Email, identity.DisplayName, now);
        if (created.IsFailure)
        {
            return created;
        }

        var user = created.Value;
        var initialAccess = bootstrap.InitialAccessFor(identity.Subject);
        if (initialAccess is not null)
        {
            Apply(user.SetRoles(initialAccess.Roles));
            Apply(user.SetSourceScope(initialAccess.AllSources, initialAccess.SourceIds));
        }

        var bootstrapSuperAdministrator = bootstrap.IsSuperAdministrator(identity.Subject)
            && !await users.AnyActiveSuperAdministratorAsync(cancellationToken);
        if (bootstrapSuperAdministrator)
        {
            GrantSuperAdministrator(user);
        }

        users.Add(user);
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.UserProvisioned,
            Actor = AuditActor.ForUser(user.Reference),
            TargetType = AuditTargets.User,
            TargetId = user.Id.ToString(),
            After = AccessSnapshot(user),
            Note = initialAccess is null ? null : "Initial roles and source scope from configuration (Bootstrap:Users).",
        });
        if (bootstrapSuperAdministrator)
        {
            RecordBootstrap(user);
        }

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsSuccess)
        {
            return Result.Success(user);
        }

        if (saved.Error.Code != DomainErrorCodes.Conflict)
        {
            return Result.Failure<PlatformUser>(saved.Error);
        }

        // Another request provisioned the same person first: use that record.
        return Result.Success(await ReloadAfterConflictAsync(identity, cancellationToken));
    }

    private async Task<PlatformUser> RefreshAsync(
        PlatformUser user, SignInIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var changed = user.UpdateProfile(identity.Email, identity.DisplayName);
        changed |= user.RecordSeen(now);
        if (bootstrap.IsSuperAdministrator(identity.Subject)
            && user.IsActive
            && !user.Roles.Contains(Role.SuperAdministrator)
            && !await users.AnyActiveSuperAdministratorAsync(cancellationToken))
        {
            GrantSuperAdministrator(user);
            RecordBootstrap(user);
            changed = true;
        }

        if (!changed)
        {
            return user;
        }

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsSuccess)
        {
            return user;
        }

        // A parallel request applied the same bootstrap grant first (same role row): use the stored record.
        Apply(saved.Error.Code == DomainErrorCodes.Conflict ? Result.Success() : saved);
        return await ReloadAfterConflictAsync(identity, cancellationToken);
    }

    private async Task<PlatformUser> ReloadAfterConflictAsync(SignInIdentity identity, CancellationToken cancellationToken)
    {
        unitOfWork.DiscardChanges();
        return await users.FindByIdentityAsync(identity.Issuer, identity.Subject, cancellationToken)
            ?? throw new InvalidOperationException("The user was not found after a conflicting save.");
    }

    private static void GrantSuperAdministrator(PlatformUser user)
    {
        Apply(user.SetRoles([.. user.Roles, Role.SuperAdministrator]));
        Apply(user.SetSourceScope(allSources: true, []));
    }

    private void RecordBootstrap(PlatformUser user) =>
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.BootstrapSuperAdministratorApplied,
            Actor = AuditActor.System,
            TargetType = AuditTargets.User,
            TargetId = user.Id.ToString(),
            After = AccessSnapshot(user),
            Note = "No active SuperAdministrator existed; granted from Bootstrap:SuperAdministratorSubject.",
        });

    private static string AccessSnapshot(PlatformUser user) => AuditJson.Serialize(new
    {
        displayName = user.DisplayName,
        roles = user.Roles.Order().Select(role => role.ToString()).ToArray(),
        allSources = user.AllSources,
        sourceIds = user.ExplicitSourceIds.Order().ToArray(),
    });

    // Bootstrap values are validated when the host starts, so a failure here is a programming error.
    private static void Apply(Result result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"Applying the sign-in failed: {result.Error.Message}");
        }
    }
}
