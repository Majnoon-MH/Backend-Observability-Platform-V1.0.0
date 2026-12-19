using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;

namespace ObservabilityPlatform.Application.Administration.Sources;

/// <summary>Registers a source (Workflow D). The source starts Active without keys.</summary>
public sealed class RegisterSourceHandler(ISourceRepository sources, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
{
    public async Task<Result<SourceDetails>> HandleAsync(SignedInUser actor, RegisterSourceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        var now = timeProvider.GetUtcNow();
        var registered = DomainSource.Register(Guid.CreateVersion7(), request.Name, request.Description, actor.Id, now);
        if (registered.IsFailure)
        {
            return Result.Failure<SourceDetails>(registered.Error);
        }

        var source = registered.Value;
        sources.Add(source);
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.SourceRegistered,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.Source,
            TargetId = source.Id.ToString(),
            After = AuditJson.Serialize(new { name = source.Name, description = source.Description, status = source.Status }),
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        return saved.IsFailure
            ? Result.Failure<SourceDetails>(saved.Error)
            : Result.Success(SourceMapping.ToDetails(source, now));
    }
}

/// <summary>The three status changes of a source.</summary>
public enum SourceStatusChange
{
    Disable,
    Enable,
    Revoke,
}

/// <summary>Disables (reversible), enables, or revokes (permanent; revokes every key) a source. Takes effect at once.</summary>
public sealed class ChangeSourceStatusHandler(ISourceRepository sources, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
{
    public async Task<Result<SourceDetails>> HandleAsync(
        SignedInUser actor, Guid sourceId, SourceStatusChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var source = await sources.FindAsync(sourceId, cancellationToken);
        if (source is null)
        {
            return Result.Failure<SourceDetails>(SourceErrors.SourceNotFound);
        }

        var now = timeProvider.GetUtcNow();
        var statusBefore = source.Status;
        var unrevokedKeysBefore = source.Keys.Count(key => key.RevokedAt is null);
        var (changed, action) = change switch
        {
            SourceStatusChange.Disable => (source.Disable(actor.Id, now), AuditActions.SourceDisabled),
            SourceStatusChange.Enable => (source.Enable(actor.Id, now), AuditActions.SourceEnabled),
            SourceStatusChange.Revoke => (source.Revoke(actor.Id, now), AuditActions.SourceRevoked),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown status change."),
        };
        if (changed.IsFailure)
        {
            return Result.Failure<SourceDetails>(changed.Error);
        }

        var revokedKeys = unrevokedKeysBefore - source.Keys.Count(key => key.RevokedAt is null);
        auditTrail.Record(new AuditDraft
        {
            Action = action,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.Source,
            TargetId = source.Id.ToString(),
            Before = AuditJson.Serialize(new { status = statusBefore }),
            After = AuditJson.Serialize(new { status = source.Status, revokedKeys = revokedKeys > 0 ? revokedKeys : (int?)null }),
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        return saved.IsFailure
            ? Result.Failure<SourceDetails>(saved.Error)
            : Result.Success(SourceMapping.ToDetails(source, now));
    }
}

/// <summary>Creates a key for a source. The response is the only place the secret ever appears (D-012).</summary>
public sealed class CreateSourceKeyHandler(ISourceRepository sources, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
{
    public async Task<Result<CreatedSourceKey>> HandleAsync(
        SignedInUser actor, Guid sourceId, CreateSourceKeyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        var source = await sources.FindAsync(sourceId, cancellationToken);
        if (source is null)
        {
            return Result.Failure<CreatedSourceKey>(SourceErrors.SourceNotFound);
        }

        var now = timeProvider.GetUtcNow();
        var generated = ApiKeyFormat.Generate();
        var added = source.AddKey(
            Guid.CreateVersion7(), generated.KeyId, generated.SecretHash, request.Label, request.ExpiresAt, actor.Id, now);
        if (added.IsFailure)
        {
            return Result.Failure<CreatedSourceKey>(added.Error);
        }

        var key = added.Value;
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.SourceKeyCreated,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.SourceKey,
            TargetId = key.Id.ToString(),
            After = AuditJson.Serialize(new { sourceId = source.Id, keyId = key.KeyId, label = key.Label, expiresAt = key.ExpiresAt }),
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        return saved.IsFailure
            ? Result.Failure<CreatedSourceKey>(saved.Error)
            : Result.Success(new CreatedSourceKey(key.Id, key.KeyId, generated.FullKey, key.Label, key.CreatedAt, key.ExpiresAt));
    }
}

/// <summary>Revokes one key of a source. Takes effect on the next request that uses it.</summary>
public sealed class RevokeSourceKeyHandler(ISourceRepository sources, IUnitOfWork unitOfWork, IAuditTrail auditTrail, TimeProvider timeProvider)
{
    public async Task<Result<SourceDetails>> HandleAsync(SignedInUser actor, Guid sourceId, Guid keyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var source = await sources.FindAsync(sourceId, cancellationToken);
        if (source is null)
        {
            return Result.Failure<SourceDetails>(SourceErrors.SourceNotFound);
        }

        var now = timeProvider.GetUtcNow();
        var revoked = source.RevokeKey(keyId, actor.Id, now);
        if (revoked.IsFailure)
        {
            return Result.Failure<SourceDetails>(revoked.Error);
        }

        var key = source.Keys.Single(candidate => candidate.Id == keyId);
        auditTrail.Record(new AuditDraft
        {
            Action = AuditActions.SourceKeyRevoked,
            Actor = AuditActor.ForUser(actor.Reference),
            TargetType = AuditTargets.SourceKey,
            TargetId = key.Id.ToString(),
            After = AuditJson.Serialize(new { sourceId = source.Id, keyId = key.KeyId, revokedAt = key.RevokedAt }),
        });

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        return saved.IsFailure
            ? Result.Failure<SourceDetails>(saved.Error)
            : Result.Success(SourceMapping.ToDetails(source, now));
    }
}

internal static class SourceErrors
{
    public static DomainError SourceNotFound { get; } = DomainError.NotFound("The source was not found.");
}
