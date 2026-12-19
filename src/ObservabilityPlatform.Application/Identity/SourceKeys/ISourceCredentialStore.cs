using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Application.Identity.SourceKeys;

/// <summary>Finds a key by its public key ID, with the state of its source. Read-only: nothing is tracked.</summary>
public interface ISourceCredentialStore
{
    Task<SourceCredential?> FindAsync(string keyId, CancellationToken cancellationToken);
}

/// <summary>A stored key and the source it belongs to.</summary>
public sealed record SourceCredential(SourceApiKey Key, string SourceName, SourceStatus SourceStatus);

/// <summary>Writes the last-use times collected by <see cref="ApiKeyUsageTracker"/>.</summary>
public interface IApiKeyUsageWriter
{
    Task WriteAsync(IReadOnlyCollection<KeyValuePair<Guid, DateTimeOffset>> lastUses, CancellationToken cancellationToken);
}
