using ObservabilityPlatform.Contracts.Administration;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;
using DomainSourceApiKey = ObservabilityPlatform.Domain.Sources.SourceApiKey;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.Application.Administration.Sources;

/// <summary>Explicit mapping between the source domain model and its contracts (no mapping library, D-020).</summary>
public static class SourceMapping
{
    public static SourceStatus ToContract(DomainSourceStatus status) => status switch
    {
        DomainSourceStatus.Active => SourceStatus.Active,
        DomainSourceStatus.Disabled => SourceStatus.Disabled,
        DomainSourceStatus.Revoked => SourceStatus.Revoked,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown source status."),
    };

    public static DomainSourceStatus ToDomain(SourceStatus status) => status switch
    {
        SourceStatus.Active => DomainSourceStatus.Active,
        SourceStatus.Disabled => DomainSourceStatus.Disabled,
        SourceStatus.Revoked => DomainSourceStatus.Revoked,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown source status."),
    };

    public static SourceKeyStatus KeyStatus(DomainSourceApiKey key, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.RevokedAt is not null ? SourceKeyStatus.Revoked
            : key.IsUsable(now) ? SourceKeyStatus.Active
            : SourceKeyStatus.Expired;
    }

    /// <summary>The source with its keys, newest key first.</summary>
    public static SourceDetails ToDetails(DomainSource source, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new SourceDetails(
            source.Id,
            source.Name,
            source.Description,
            ToContract(source.Status),
            source.CreatedAt,
            source.CreatedByUserId,
            source.StatusChangedAt,
            source.StatusChangedByUserId,
            [.. source.Keys
                .OrderByDescending(key => key.CreatedAt)
                .ThenBy(key => key.KeyId, StringComparer.Ordinal)
                .Select(key => new SourceKeySummary(
                    key.Id, key.KeyId, key.Label, KeyStatus(key, now), key.CreatedAt, key.ExpiresAt, key.RevokedAt, key.LastUsedAt))]);
    }
}
