using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Identity;

/// <summary>
/// One indexed lookup per authenticated request, never cached: a revoked key or a disabled source is refused on the
/// very next request (Features 6, Workflow D).
/// </summary>
internal sealed class SourceCredentialStore(PlatformDbContext dbContext) : ISourceCredentialStore
{
    public async Task<SourceCredential?> FindAsync(string keyId, CancellationToken cancellationToken)
    {
        var found = await dbContext.SourceApiKeys
            .AsNoTracking()
            .Where(key => key.KeyId == keyId)
            .Join(
                dbContext.Sources,
                key => key.SourceId,
                source => source.Id,
                (key, source) => new { Key = key, source.Name, source.Status })
            .SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : new SourceCredential(found.Key, found.Name, found.Status);
    }
}

/// <summary>Writes every pending last-use time in one statement; a time never moves backwards.</summary>
internal sealed class ApiKeyUsageWriter(PlatformDbContext dbContext) : IApiKeyUsageWriter
{
    public async Task WriteAsync(IReadOnlyCollection<KeyValuePair<Guid, DateTimeOffset>> lastUses, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lastUses);
        if (lastUses.Count == 0)
        {
            return;
        }

        var keyIds = lastUses.Select(use => use.Key).ToArray();
        var usedAt = lastUses.Select(use => use.Value.ToUniversalTime()).ToArray();
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            UPDATE source_api_keys AS k
            SET last_used_at = GREATEST(k.last_used_at, u.used_at)
            FROM unnest({keyIds}, {usedAt}) AS u(id, used_at)
            WHERE k.id = u.id
            """,
            cancellationToken);
    }
}
