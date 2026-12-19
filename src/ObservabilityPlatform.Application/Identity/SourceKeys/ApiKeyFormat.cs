using System.Security.Cryptography;
using System.Text;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Application.Identity.SourceKeys;

/// <summary>
/// The source API key format (D-012): <c>obs_&lt;keyId&gt;_&lt;secret&gt;</c>. The key ID is public (shown in lists,
/// logs and audit records); the secret is 256 random bits, shown once, and only its SHA-256 is stored. Both parts use
/// ASCII letters and digits only, so <c>_</c> can't appear inside them.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "obs_";
    public const int GeneratedKeyIdLength = 16;

    /// <summary>43 base-62 characters carry 256 bits of randomness.</summary>
    public const int GeneratedSecretLength = 43;

    /// <summary>Longer secrets are refused without a lookup.</summary>
    public const int MaxSecretLength = 128;

    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    public static GeneratedApiKey Generate()
    {
        var keyId = RandomNumberGenerator.GetString(Alphabet, GeneratedKeyIdLength);
        var secret = RandomNumberGenerator.GetString(Alphabet, GeneratedSecretLength);
        return new GeneratedApiKey(keyId, Format(keyId, secret), HashSecret(secret));
    }

    public static string Format(string keyId, string secret) => Prefix + keyId + "_" + secret;

    public static byte[] HashSecret(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    /// <summary>Splits a presented key into its public key ID and its secret; false for anything malformed.</summary>
    public static bool TryParse(string? value, out string keyId, out string secret)
    {
        keyId = string.Empty;
        secret = string.Empty;
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = value.AsSpan(Prefix.Length);
        var separator = rest.IndexOf('_');
        if (separator <= 0)
        {
            return false;
        }

        var candidateKeyId = rest[..separator];
        var candidateSecret = rest[(separator + 1)..];
        if (candidateSecret.Length is 0 or > MaxSecretLength || !IsAlphanumeric(candidateSecret))
        {
            return false;
        }

        var keyIdText = candidateKeyId.ToString();
        if (!SourceApiKey.IsValidKeyId(keyIdText))
        {
            return false;
        }

        keyId = keyIdText;
        secret = candidateSecret.ToString();
        return true;
    }

    private static bool IsAlphanumeric(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>A freshly generated key. <see cref="FullKey"/> contains the secret: return it once, never log or store it.</summary>
public sealed class GeneratedApiKey(string keyId, string fullKey, byte[] secretHash)
{
    public string KeyId { get; } = keyId;

    public string FullKey { get; } = fullKey;

    public byte[] SecretHash { get; } = secretHash;

    public override string ToString() => $"API key {KeyId} (secret hidden)";
}
