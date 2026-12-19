namespace ObservabilityPlatform.Contracts.Administration;

/// <summary>The lifecycle of a source: <c>Active ⇄ Disabled → Revoked</c> (revoked is permanent).</summary>
public enum SourceStatus
{
    Active,
    Disabled,
    Revoked,
}

/// <summary>Whether a key can still authenticate. The source must also be <see cref="SourceStatus.Active"/>.</summary>
public enum SourceKeyStatus
{
    Active,
    Expired,
    Revoked,
}

/// <summary><c>POST /api/v1/admin/sources</c>.</summary>
public sealed record RegisterSourceRequest(string? Name, string? Description);

/// <summary>One row of <c>GET /api/v1/admin/sources</c>.</summary>
public sealed record SourceListItem(
    Guid Id,
    string Name,
    string? Description,
    SourceStatus Status,
    DateTimeOffset CreatedAt,
    int ActiveKeyCount,
    DateTimeOffset? LastUsedAt);

/// <summary>A source with its keys (never their secrets).</summary>
public sealed record SourceDetails(
    Guid Id,
    string Name,
    string? Description,
    SourceStatus Status,
    DateTimeOffset CreatedAt,
    Guid CreatedByUserId,
    DateTimeOffset? StatusChangedAt,
    Guid? StatusChangedByUserId,
    IReadOnlyList<SourceKeySummary> Keys);

/// <summary>A key as listed: <see cref="KeyId"/> is its public part and is safe to show.</summary>
public sealed record SourceKeySummary(
    Guid Id,
    string KeyId,
    string? Label,
    SourceKeyStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastUsedAt);

/// <summary><c>POST /api/v1/admin/sources/{id}/keys</c>. Without <see cref="ExpiresAt"/> the key doesn't expire.</summary>
public sealed record CreateSourceKeyRequest(string? Label, DateTimeOffset? ExpiresAt);

/// <summary>
/// The new key, including the full <see cref="ApiKey"/>. This is the only time the secret is shown: the platform
/// stores just its hash (D-012), so a lost key must be revoked and replaced.
/// </summary>
public sealed record CreatedSourceKey(
    Guid Id,
    string KeyId,
    string ApiKey,
    string? Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt);
