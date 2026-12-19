using System.Security.Cryptography;
using System.Text;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// The incident signature hash (D-014): lowercase hex SHA-256 of
/// <c>normalizedType | normalizedLocation | normalizedEndpoint</c>. Neither the type nor the location can contain
/// <c>|</c>, so the concatenation is unambiguous.
/// </summary>
public sealed record Fingerprint
{
    public const int Length = 64;

    private Fingerprint(string value) => Value = value;

    public string Value { get; }

    public static Fingerprint Compute(string normalizedType, string normalizedLocation, string normalizedEndpoint)
    {
        ArgumentNullException.ThrowIfNull(normalizedType);
        ArgumentNullException.ThrowIfNull(normalizedLocation);
        ArgumentNullException.ThrowIfNull(normalizedEndpoint);

        var input = $"{normalizedType}|{normalizedLocation}|{normalizedEndpoint}";
        return new Fingerprint(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input))));
    }

    /// <summary>Restores a stored value. For persistence only; a malformed value is data corruption.</summary>
    public static Fingerprint Rehydrate(string storedValue)
    {
        ArgumentNullException.ThrowIfNull(storedValue);
        return IsWellFormed(storedValue)
            ? new Fingerprint(storedValue)
            : throw new FormatException("A stored fingerprint must be 64 lowercase hexadecimal characters.");
    }

    public static bool IsWellFormed(string value) =>
        value.Length == Length && value.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f');

    public override string ToString() => Value;
}
