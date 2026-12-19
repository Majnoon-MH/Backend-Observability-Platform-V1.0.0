using System.Collections.Frozen;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// How serious an event is (spec section 4). Ordered: a higher value is more severe.
/// Stored as <c>smallint</c>, so the numbers must never change.
/// </summary>
public enum Severity
{
    Information = 0,
    Warning = 1,
    Error = 2,
    Critical = 3,
}

public static class Severities
{
    private static readonly FrozenDictionary<string, Severity> ByName =
        Enum.GetValues<Severity>().ToFrozenDictionary(severity => severity.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Every severity, least severe first.</summary>
    public static IReadOnlyList<Severity> All { get; } = Enum.GetValues<Severity>();

    /// <summary>"Error" in the product means Error or Critical: failing endpoints, error counts (spec F6).</summary>
    public static bool IsFailure(this Severity severity) => severity >= Severity.Error;

    public static Severity Max(Severity first, Severity second) => first >= second ? first : second;

    /// <summary>Parses a severity name, ignoring case. Numbers and unknown names are rejected.</summary>
    public static bool TryParse(string? value, out Severity severity)
    {
        severity = default;
        return value is not null && ByName.TryGetValue(value, out severity);
    }
}
