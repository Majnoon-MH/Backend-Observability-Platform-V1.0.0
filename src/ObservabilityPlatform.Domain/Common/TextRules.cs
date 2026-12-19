using System.Text;

namespace ObservabilityPlatform.Domain.Common;

/// <summary>Small text rules shared by the domain types.</summary>
public static class TextRules
{
    /// <summary>What replaces a character that can't be stored (U+FFFD, the Unicode replacement character).</summary>
    public const char Replacement = '\uFFFD';

    /// <summary>Null, empty or blank becomes null; anything else is trimmed.</summary>
    public static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The first <paramref name="maxLength"/> characters at most. Never splits a surrogate pair: a lone surrogate is
    /// not valid UTF-16, and PostgreSQL's driver refuses to send it.
    /// </summary>
    public static string Cut(string value, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        if (value.Length <= maxLength)
        {
            return value;
        }

        var length = maxLength > 0 && char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length];
    }

    /// <summary>
    /// Cuts a value to <paramref name="maxLength"/> characters, ending with an ellipsis when it was cut. Never splits
    /// a surrogate pair (see <see cref="Cut"/>).
    /// </summary>
    public static string Truncate(string value, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        return value.Length <= maxLength ? value : Cut(value, maxLength - 1) + "…";
    }

    public static bool HasControlCharacters(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Any(char.IsControl);
    }

    /// <summary>
    /// Makes free text storable: U+0000, which PostgreSQL can't store in text or jsonb, and lone surrogates, which
    /// aren't valid UTF-16, each become <see cref="Replacement"/>. Everything else, the length included, is unchanged,
    /// so one bad character never makes a whole batch fail. Null stays null.
    /// </summary>
    public static string? ToStorable(string? value)
    {
        if (value is null || IsStorable(value))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsHighSurrogate(character) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                builder.Append(character).Append(value[++index]);
            }
            else
            {
                builder.Append(character == '\0' || char.IsSurrogate(character) ? Replacement : character);
            }
        }

        return builder.ToString();
    }

    /// <summary>True when the value has no U+0000 and no lone surrogate (see <see cref="ToStorable"/>).</summary>
    public static bool IsStorable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\0')
            {
                return false;
            }

            if (char.IsHighSurrogate(character) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                index++;
            }
            else if (char.IsSurrogate(character))
            {
                return false;
            }
        }

        return true;
    }
}
