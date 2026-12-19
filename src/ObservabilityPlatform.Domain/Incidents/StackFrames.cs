using System.Text;
using System.Text.RegularExpressions;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// Finds and normalizes the main location of an exception (ARCHITECTURE section 7.2, D-014): the reported location,
/// or else the first frame of the stack trace. Line numbers, file paths, IL offsets, addresses, parameter lists,
/// generic arguments and compiler-generated names are removed, so a redeploy or a moved line doesn't split an
/// incident. Works for .NET, Java and Node.js frames ("at …"); for other formats, sources should report the location.
/// </summary>
public static partial class StackFrames
{
    public const int MaxLength = 300;

    /// <summary>Longer input is cut before it is normalized, which bounds the work done per frame (S6).</summary>
    public const int MaxInputLength = 1_024;

    private const int MaxGeneratedNameDepth = 8;
    private const int MaxPasses = 16;

    /// <summary>The normalized main location, or null when there is neither a location nor a usable frame.</summary>
    public static string? MainLocation(string? reportedLocation, string? stackTrace) =>
        NormalizeFrame(reportedLocation) ?? NormalizeFrame(FirstFrame(stackTrace));

    /// <summary>The first line starting with "at ", or else the first non-empty line.</summary>
    public static string? FirstFrame(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
        {
            return null;
        }

        var lines = stackTrace.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.FirstOrDefault(line => line.StartsWith("at ", StringComparison.Ordinal)) ?? lines.FirstOrDefault();
    }

    /// <summary>Normalizes one frame or location. Idempotent. Null when nothing meaningful is left.</summary>
    public static string? NormalizeFrame(string? frame)
    {
        if (string.IsNullOrWhiteSpace(frame))
        {
            return null;
        }

        var text = Normalize(TextRules.Cut(frame, MaxInputLength));
        if (text.Length > MaxLength)
        {
            text = Normalize(TextRules.Cut(text, MaxLength));
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Repeats the cleanup until nothing changes: a removal can expose a new match for an earlier step
    /// (<c>$&lt;T&gt;1</c> becomes <c>$1</c>). Every pass that changes the text makes it shorter; real frames settle
    /// in two passes, and the cap bounds the work for hostile input.
    /// </summary>
    private static string Normalize(string frame)
    {
        var text = frame;
        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var next = NormalizeOnce(text);
            if (next == text)
            {
                break;
            }

            text = next;
        }

        return text;
    }

    private static string NormalizeOnce(string frame)
    {
        var text = LeadingKeywords().Replace(frame.Trim(), string.Empty);

        // Parameter lists, and everything after them (" in /src/File.cs:line 42", Node's " (/app/x.js:1:2)").
        var parenthesis = text.IndexOf('(', StringComparison.Ordinal);
        if (parenthesis >= 0)
        {
            text = text[..parenthesis];
        }

        text = IlOffset().Replace(text, string.Empty);
        text = Address().Replace(text, string.Empty);
        text = LineMarker().Replace(text, string.Empty);
        text = TrailingNumbers().Replace(text, string.Empty);

        // A bare file path (an anonymous Node frame): keep only the file name.
        var separator = text.LastIndexOfAny(['/', '\\']);
        if (separator >= 0)
        {
            text = text[(separator + 1)..];
        }

        text = GenericArity().Replace(text, string.Empty);
        text = JavaSyntheticSuffix().Replace(text, string.Empty);
        text = RemoveEnclosed(text, '[', ']');
        text = string.Join('.', SimplifySegments(text.Split('.')));
        text = RemoveEnclosed(text, '<', '>');
        text = StrayCharacters().Replace(text, string.Empty);
        return string.Join('.', text.Split('.', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Drops closure classes and <c>MoveNext</c>, and replaces generated names with the user's member name.</summary>
    private static IEnumerable<string> SimplifySegments(string[] segments)
    {
        var afterStateMachine = false;
        foreach (var segment in segments)
        {
            if (afterStateMachine && segment == "MoveNext")
            {
                afterStateMachine = false;
                continue;
            }

            var simplified = SimplifyGeneratedName(segment, 0, out afterStateMachine);
            if (!string.IsNullOrEmpty(simplified))
            {
                yield return simplified;
            }
        }
    }

    /// <summary>
    /// <c>&lt;CreateAsync&gt;d__12</c> → CreateAsync (a state machine), <c>&lt;CreateAsync&gt;b__5_0</c> → CreateAsync,
    /// <c>&lt;CreateAsync&gt;g__Validate|5_0</c> → CreateAsync.Validate, <c>&lt;&lt;Main&gt;b__0_0&gt;d</c> → Main,
    /// <c>&lt;&gt;c</c> and <c>&lt;&gt;c__DisplayClass5_0</c> → nothing.
    /// </summary>
    private static string? SimplifyGeneratedName(string segment, int depth, out bool isStateMachine)
    {
        isStateMachine = false;
        if (segment.Length == 0 || segment[0] != '<' || depth >= MaxGeneratedNameDepth)
        {
            return segment;
        }

        var close = FindClosingAngle(segment);
        if (close < 0)
        {
            return segment;
        }

        var name = close == 1 ? null : SimplifyGeneratedName(segment[1..close], depth + 1, out _);
        var suffix = segment[(close + 1)..];
        if (suffix.StartsWith("g__", StringComparison.Ordinal))
        {
            var localFunction = suffix[3..];
            var bar = localFunction.IndexOf('|', StringComparison.Ordinal);
            localFunction = bar >= 0 ? localFunction[..bar] : localFunction;
            return string.IsNullOrEmpty(name) ? localFunction : name + "." + localFunction;
        }

        isStateMachine = suffix == "d" || suffix.StartsWith("d__", StringComparison.Ordinal);
        return name;
    }

    private static int FindClosingAngle(string segment)
    {
        var depth = 0;
        for (var index = 0; index < segment.Length; index++)
        {
            if (segment[index] == '<')
            {
                depth++;
            }
            else if (segment[index] == '>' && --depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Removes bracketed parts, nested ones included, in one pass; unmatched closing brackets are dropped.</summary>
    private static string RemoveEnclosed(string text, char open, char close)
    {
        if (!text.Contains(open, StringComparison.Ordinal) && !text.Contains(close, StringComparison.Ordinal))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        var depth = 0;
        foreach (var character in text)
        {
            if (character == open)
            {
                depth++;
            }
            else if (character == close)
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth == 0)
            {
                result.Append(character);
            }
        }

        return result.ToString();
    }

    [GeneratedRegex(@"^(at\s+)?((async|new)\s+)*")]
    private static partial Regex LeadingKeywords();

    [GeneratedRegex(@"\s*\+\s*0x[0-9A-Fa-f]+")]
    private static partial Regex IlOffset();

    [GeneratedRegex(@"\b0x[0-9A-Fa-f]+\b")]
    private static partial Regex Address();

    [GeneratedRegex(@"\s*:\s*line\s*\d+", RegexOptions.IgnoreCase)]
    private static partial Regex LineMarker();

    [GeneratedRegex(@"(:\d+)+\s*$")]
    private static partial Regex TrailingNumbers();

    [GeneratedRegex(@"`\d+")]
    private static partial Regex GenericArity();

    // Java anonymous classes and lambdas: Foo$1 -> Foo, lambda$send$0 -> lambda$send.
    [GeneratedRegex(@"\$\d+")]
    private static partial Regex JavaSyntheticSuffix();

    [GeneratedRegex(@"[\s<>|]")]
    private static partial Regex StrayCharacters();
}
