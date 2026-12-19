using System.Security.Cryptography;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Application.Identity.SourceKeys;

/// <summary>
/// Authenticates a reporting application by its API key (ARCHITECTURE section 9.1). The caller answers every failure
/// with the same <c>401</c>; <see cref="SourceAuthenticationResult.Failure"/> only feeds the security records. The
/// secret is hashed and compared in constant time even when the key ID is unknown, so timing reveals nothing.
/// </summary>
public sealed class SourceAuthenticator(ISourceCredentialStore credentials, ApiKeyUsageTracker usage, TimeProvider timeProvider)
{
    private static readonly byte[] UnknownKeyHash = new byte[SourceApiKey.SecretHashLength];

    public async Task<SourceAuthenticationResult> AuthenticateAsync(string? presentedKey, CancellationToken cancellationToken)
    {
        if (!ApiKeyFormat.TryParse(presentedKey, out var keyId, out var secret))
        {
            return SourceAuthenticationResult.Failed(SourceAuthenticationFailure.Malformed, keyId: null);
        }

        var hash = ApiKeyFormat.HashSecret(secret);
        var credential = await credentials.FindAsync(keyId, cancellationToken);
        if (credential is null)
        {
            CryptographicOperations.FixedTimeEquals(hash, UnknownKeyHash);
            return SourceAuthenticationResult.Failed(SourceAuthenticationFailure.UnknownKey, keyId);
        }

        var key = credential.Key;
        var now = timeProvider.GetUtcNow();
        var failure = !key.SecretHashMatches(hash) ? SourceAuthenticationFailure.WrongSecret
            : key.RevokedAt is not null ? SourceAuthenticationFailure.KeyRevoked
            : !key.IsUsable(now) ? SourceAuthenticationFailure.KeyExpired
            : credential.SourceStatus == SourceStatus.Disabled ? SourceAuthenticationFailure.SourceDisabled
            : credential.SourceStatus != SourceStatus.Active ? SourceAuthenticationFailure.SourceRevoked
            : (SourceAuthenticationFailure?)null;
        if (failure is { } reason)
        {
            return SourceAuthenticationResult.Failed(reason, keyId);
        }

        usage.Record(key.Id, now);
        return SourceAuthenticationResult.Succeeded(new AuthenticatedSource(key.SourceId, credential.SourceName, key.Id, key.KeyId));
    }
}

/// <summary>A source that proved its identity. Events take their source only from here, never from the payload.</summary>
public sealed record AuthenticatedSource(Guid SourceId, string SourceName, Guid KeyId, string PublicKeyId);

/// <summary>Why a key was refused. Never shown to the caller.</summary>
public enum SourceAuthenticationFailure
{
    Malformed,
    UnknownKey,
    WrongSecret,
    KeyRevoked,
    KeyExpired,
    SourceDisabled,
    SourceRevoked,
}

public sealed record SourceAuthenticationResult
{
    private SourceAuthenticationResult()
    {
    }

    public AuthenticatedSource? Source { get; private init; }

    public SourceAuthenticationFailure? Failure { get; private init; }

    /// <summary>The public key ID that was presented, when it was well-formed. Safe to record.</summary>
    public string? PresentedKeyId { get; private init; }

    public static SourceAuthenticationResult Succeeded(AuthenticatedSource source) =>
        new() { Source = source, PresentedKeyId = source.PublicKeyId };

    public static SourceAuthenticationResult Failed(SourceAuthenticationFailure failure, string? keyId) =>
        new() { Failure = failure, PresentedKeyId = keyId };
}
