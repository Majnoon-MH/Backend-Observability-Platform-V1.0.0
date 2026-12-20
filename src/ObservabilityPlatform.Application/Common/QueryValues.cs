using System.Globalization;

namespace ObservabilityPlatform.Application.Common;

/// <summary>Strict parsing of query-string values, so a value is either understood exactly or refused (spec F3).</summary>
public static class QueryValues
{
    private static readonly string[] TimestampFormats =
    [
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];

    /// <summary>
    /// An ISO-8601 date and time with an explicit time zone: <c>Z</c> or <c>±hh:mm</c>, for example
    /// <c>2026-12-19T10:00:00Z</c> or <c>2026-12-19T11:00:00.5+01:00</c>. A value without a time zone would depend on
    /// the server's own, so it is refused like anything else that isn't exact.
    /// </summary>
    public static bool TryParseTimestamp(string? text, out DateTimeOffset value)
    {
        value = default;
        return text is not null
            && HasTimeZone(text)
            && DateTimeOffset.TryParseExact(text, TimestampFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private static bool HasTimeZone(string text) =>
        text.Length > 6 && (text[^1] == 'Z' || (text[^6] is '+' or '-' && text[^3] == ':'));
}
