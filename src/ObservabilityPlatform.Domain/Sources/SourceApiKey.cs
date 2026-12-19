using System.Security.Cryptography;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Sources;

/// <summary>
/// A credential of a source (D-012): <c>obs_&lt;KeyId&gt;_&lt;secret&gt;</c>. Only the SHA-256 of the secret is
/// stored, and it is compared in constant time. A key is usable while it is neither revoked nor expired; the source
/// must also be Active. <see cref="LastUsedAt"/> is written at most once a minute.
/// </summary>
public sealed class SourceApiKey
{
    public const int KeyIdMaxLength = 32;
    public const int SecretHashLength = 32;
    public const int LabelMaxLength = 100;

    public static readonly TimeSpan UseRecordInterval = TimeSpan.FromMinutes(1);

    private byte[] _secretHash = [];

    private SourceApiKey()
    {
    }

    public Guid Id { get; private set; }

    public Guid SourceId { get; private set; }

    /// <summary>The public part of the key, unique across all sources. Safe to show and to log.</summary>
    public string KeyId { get; private set; } = string.Empty;

    public string? Label { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? RevokedByUserId { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public bool IsUsable(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || now < ExpiresAt.Value);

    /// <summary>Compares the SHA-256 of a presented secret with the stored one, in constant time.</summary>
    public bool SecretHashMatches(ReadOnlySpan<byte> candidateHash) =>
        candidateHash.Length == SecretHashLength && CryptographicOperations.FixedTimeEquals(candidateHash, _secretHash);

    /// <summary>Records a successful use, at most once per <see cref="UseRecordInterval"/>. Returns true when it changed.</summary>
    public bool RecordUse(DateTimeOffset now)
    {
        if (LastUsedAt is { } lastUsedAt && now - lastUsedAt < UseRecordInterval)
        {
            return false;
        }

        LastUsedAt = now.ToUniversalTime();
        return true;
    }

    /// <summary>Public key IDs are 1 to 32 ASCII letters or digits, so they can't contain the <c>_</c> separator.</summary>
    public static bool IsValidKeyId(string? keyId) =>
        !string.IsNullOrEmpty(keyId) && keyId.Length <= KeyIdMaxLength && keyId.All(char.IsAsciiLetterOrDigit);

    internal static Result<SourceApiKey> Create(
        Guid id, Guid sourceId, string keyId, byte[] secretHash, string? label, DateTimeOffset? expiresAt, Guid byUserId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(secretHash);
        if (!IsValidKeyId(keyId))
        {
            throw new ArgumentException("The key ID must be 1 to 32 ASCII letters or digits.", nameof(keyId));
        }

        if (secretHash.Length != SecretHashLength)
        {
            throw new ArgumentException($"The secret hash must be {SecretHashLength} bytes (SHA-256).", nameof(secretHash));
        }

        var errors = new List<DomainError>();
        var trimmedLabel = TextRules.TrimToNull(label);
        if (trimmedLabel?.Length > LabelMaxLength)
        {
            errors.Add(DomainError.Validation($"The label must not be longer than {LabelMaxLength} characters.", "label"));
        }
        else if (trimmedLabel is not null && TextRules.HasControlCharacters(trimmedLabel))
        {
            errors.Add(DomainError.Validation("The label must not contain control characters.", "label"));
        }

        if (expiresAt is { } expiry && expiry <= now)
        {
            errors.Add(DomainError.Validation("The expiry must be in the future.", "expiresAt"));
        }

        if (errors.Count > 0)
        {
            return Result.Failure<SourceApiKey>(DomainError.Validation(errors));
        }

        return Result.Success(new SourceApiKey
        {
            Id = id,
            SourceId = sourceId,
            KeyId = keyId,
            _secretHash = [.. secretHash],
            Label = TextRules.ToStorable(trimmedLabel),
            CreatedAt = now.ToUniversalTime(),
            CreatedByUserId = byUserId,
            ExpiresAt = expiresAt?.ToUniversalTime(),
        });
    }

    internal void Revoke(Guid byUserId, DateTimeOffset now)
    {
        RevokedAt = now.ToUniversalTime();
        RevokedByUserId = byUserId;
    }
}
