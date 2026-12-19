using System.Buffers;
using System.Text;

namespace ObservabilityPlatform.Application.Ingestion.Sanitization;

/// <summary>
/// Replaces secrets and personal values in free text (D-016). Every detector looks at the original text; overlapping
/// matches are merged and replaced once, by the marker of the detector that comes first. The result never contains a
/// value a detector found, and redacting it again changes nothing.
/// </summary>
public sealed class SecretRedactor(IReadOnlyList<SecretDetector> detectors)
{
    public static SecretRedactor Default { get; } = new(SecretDetectors.All);

    private static readonly SearchValues<char> NotInMarkerKind = SearchValues.Create("[] \t\r\n");

    private readonly SecretDetector[] _detectors = [.. detectors ?? throw new ArgumentNullException(nameof(detectors))];

    public RedactedText Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new RedactedText(text, 0);
        }

        var found = new List<(TextSpan Span, int Priority)>();
        for (var priority = 0; priority < _detectors.Length; priority++)
        {
            found.AddRange(_detectors[priority].Find(text)
                .Where(span => !IsMarker(text.AsSpan(span.Start, span.Length)))
                .Select(span => (span, priority)));
        }

        if (found.Count == 0)
        {
            return new RedactedText(text, 0);
        }

        // Earliest first; at the same start, the longest, then the detector with the higher priority.
        found.Sort((left, right) =>
            left.Span.Start != right.Span.Start ? left.Span.Start.CompareTo(right.Span.Start)
            : left.Span.End != right.Span.End ? right.Span.End.CompareTo(left.Span.End)
            : left.Priority.CompareTo(right.Priority));

        var redacted = new StringBuilder(text.Length);
        var copiedUpTo = 0;
        var count = 0;
        var next = 0;
        while (next < found.Count)
        {
            var (first, priority) = found[next++];
            var end = first.End;
            while (next < found.Count && found[next].Span.Start < end)
            {
                end = Math.Max(end, found[next++].Span.End);
            }

            redacted.Append(text, copiedUpTo, first.Start - copiedUpTo).Append(_detectors[priority].Replacement);
            copiedUpTo = end;
            count++;
        }

        redacted.Append(text, copiedUpTo, text.Length - copiedUpTo);
        return new RedactedText(redacted.ToString(), count);
    }

    /// <summary>A replacement left by an earlier redaction: it holds no secret, and replacing it again would change nothing.</summary>
    public static bool IsMarker(ReadOnlySpan<char> value)
    {
        const string Prefix = "[REDACTED:";
        return value.SequenceEqual(SecretDetectors.EmailMask)
               || (value.Length > Prefix.Length + 1
                   && value.StartsWith(Prefix, StringComparison.Ordinal)
                   && value[^1] == ']'
                   && value[Prefix.Length..^1].IndexOfAny(NotInMarkerKind) < 0);
    }
}

/// <summary>A text after redaction, and how many parts of it were replaced.</summary>
public readonly record struct RedactedText(string? Text, int Count);
