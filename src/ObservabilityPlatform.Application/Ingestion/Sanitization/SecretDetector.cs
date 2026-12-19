using System.Text.RegularExpressions;

namespace ObservabilityPlatform.Application.Ingestion.Sanitization;

/// <summary>
/// Finds one kind of secret or personal value in free text (D-016). A pattern detector replaces its whole match, or
/// only the part captured by a group named <c>secret</c> (so <c>password=</c> stays readable), and can ask a check to
/// confirm each candidate (Luhn for card numbers). Patterns use the non-backtracking engine: matching time grows
/// linearly with the text, whatever it contains.
/// </summary>
public sealed class SecretDetector
{
    public const string SecretGroup = "secret";

    private readonly Regex? _pattern;
    private readonly Func<string, bool>? _confirm;
    private readonly Func<string, IEnumerable<TextSpan>>? _scan;

    private SecretDetector(string kind, string? replacement, Regex? pattern, Func<string, bool>? confirm, Func<string, IEnumerable<TextSpan>>? scan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        Kind = kind;
        Replacement = replacement ?? MarkerFor(kind);
        _pattern = pattern;
        _confirm = confirm;
        _scan = scan;
    }

    /// <summary>A short name for the kind of value, shown in the stored marker: <c>[REDACTED:jwt]</c>.</summary>
    public string Kind { get; }

    /// <summary>What replaces each match.</summary>
    public string Replacement { get; }

    public static string MarkerFor(string kind) => $"[REDACTED:{kind}]";

    public static SecretDetector Pattern(
        string kind, string pattern, bool ignoreCase = false, Func<string, bool>? confirm = null, string? replacement = null)
    {
        var options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
        return new SecretDetector(kind, replacement, new Regex(pattern, ignoreCase ? options | RegexOptions.IgnoreCase : options), confirm, scan: null);
    }

    /// <summary>A detector that finds its spans with code instead of a pattern.</summary>
    public static SecretDetector Scanner(string kind, Func<string, IEnumerable<TextSpan>> scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        return new SecretDetector(kind, replacement: null, pattern: null, confirm: null, scan);
    }

    /// <summary>The parts of <paramref name="text"/> to replace, possibly overlapping other detectors' parts.</summary>
    public IEnumerable<TextSpan> Find(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _scan is not null ? _scan(text) : Match(text);
    }

    private IEnumerable<TextSpan> Match(string text)
    {
        foreach (Match match in _pattern!.Matches(text))
        {
            var secret = match.Groups[SecretGroup];
            var span = secret.Success ? new TextSpan(secret.Index, secret.Length) : new TextSpan(match.Index, match.Length);
            if (span.Length > 0 && (_confirm is null || _confirm(text.Substring(span.Start, span.Length))))
            {
                yield return span;
            }
        }
    }
}

/// <summary>A part of a text: <see cref="Length"/> characters from <see cref="Start"/>.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;
}
