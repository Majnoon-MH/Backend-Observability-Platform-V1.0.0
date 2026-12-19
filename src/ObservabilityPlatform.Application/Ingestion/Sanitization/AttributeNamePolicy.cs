using System.Collections.Frozen;

namespace ObservabilityPlatform.Application.Ingestion.Sanitization;

/// <summary>
/// Decides which context attributes are stored as sent (D-016, D-043). Names are compared after lowercasing and removing
/// <c>_ - .</c>, so <c>db_password</c>, <c>dbPassword</c> and <c>DB-PASSWORD</c> are the same name.
/// <list type="bullet">
/// <item>A sensitive name keeps the attribute, but its value is replaced by <c>[REDACTED:attribute]</c>.</item>
/// <item>When an allowlist is configured, attributes not on it are dropped (with a warning). The sensitive-name rule
/// still applies to attributes on the allowlist.</item>
/// </list>
/// </summary>
public sealed class AttributeNamePolicy
{
    public static readonly string RedactedValue = SecretDetector.MarkerFor("attribute");

    /// <summary>A name containing one of these is sensitive.</summary>
    private static readonly string[] SensitiveParts =
    [
        "password", "passwd", "secret", "credential", "authorization", "cookie", "privatekey", "apikey", "accesskey",
        "signingkey", "encryptionkey", "accountkey", "connectionstring", "creditcard", "cardnumber", "sessionid",
    ];

    /// <summary>A name ending with one of these is sensitive (<c>access_token</c>, but not <c>token_count</c>).</summary>
    private static readonly string[] SensitiveEndings = ["token", "jwt", "pwd", "otp", "cvv", "cvc", "signature"];

    /// <summary>These exact names are sensitive.</summary>
    private static readonly FrozenSet<string> SensitiveNames =
        new[] { "auth", "key", "pass", "pin", "ssn", "iban", "sid", "sig" }.ToFrozenSet(StringComparer.Ordinal);

    private readonly string[] _extraSensitiveParts;
    private readonly FrozenSet<string>? _allowed;

    public AttributeNamePolicy(IngestionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _extraSensitiveParts = [.. options.SensitiveAttributeNames.Select(Normalize).Where(name => name.Length > 0).Distinct(StringComparer.Ordinal)];
        _allowed = options.AllowedAttributeNames.Count == 0
            ? null
            : options.AllowedAttributeNames.Select(Normalize).ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>False when an allowlist is configured and does not name <paramref name="name"/>.</summary>
    public bool IsAllowed(string name) => _allowed is null || _allowed.Contains(Normalize(name));

    public bool IsSensitive(string name)
    {
        var normalized = Normalize(name);
        return SensitiveNames.Contains(normalized)
               || SensitiveEndings.Any(ending => normalized.EndsWith(ending, StringComparison.Ordinal))
               || SensitiveParts.Any(part => normalized.Contains(part, StringComparison.Ordinal))
               || _extraSensitiveParts.Any(part => normalized.Contains(part, StringComparison.Ordinal));
    }

    /// <summary>Lowercase, without <c>_ - .</c> (attribute names are ASCII).</summary>
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
#pragma warning disable CA1308 // A normalization for comparison of ASCII names, never shown.
        return string.Concat(name.Where(character => character is not ('_' or '-' or '.'))).ToLowerInvariant();
#pragma warning restore CA1308
    }
}
