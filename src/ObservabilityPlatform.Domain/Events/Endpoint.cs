using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// The route or operation an event belongs to, normalized so that grouping and "top failing endpoints" work and
/// IDs or tokens never stay in stored URLs (ARCHITECTURE section 7.3, spec S4). The value is one of:
/// <list type="bullet">
/// <item><c>METHOD /path/template</c>, for example <c>POST /api/orders/{id}</c>;</item>
/// <item>a path template without a method, for example <c>/api/orders/{id}</c>;</item>
/// <item>an operation name, kept as reported with whitespace collapsed, for example <c>job:send-invoices</c>.</item>
/// </list>
/// Normalization is idempotent: normalizing a normalized value returns it unchanged.
/// </summary>
public sealed record Endpoint
{
    public const int MaxLength = 300;
    public const int MaxInputLength = 2_048;
    public const int MaxMethodLength = 20;
    public const string IdPlaceholder = "{id}";

    private const string CrockfordBase32 = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private Endpoint(string value) => Value = value;

    public string Value { get; }

    /// <summary>Normalizes a reported endpoint, or explains why it can't be used.</summary>
    public static Result<Endpoint> Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Invalid("The endpoint must not be empty.");
        }

        if (raw.Length > MaxInputLength)
        {
            return Invalid($"The endpoint must not be longer than {MaxInputLength} characters.");
        }

        if (raw.Any(char.IsControl))
        {
            return Invalid("The endpoint must not contain control characters.");
        }

        var tokens = TextRules.ToStorable(raw)!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var normalized = NormalizeRequest(tokens) ?? NormalizeOperationName(tokens);
        return normalized.Length > MaxLength
            ? Invalid($"The endpoint must not be longer than {MaxLength} characters after normalization.")
            : Result.Success(new Endpoint(normalized));
    }

    /// <summary>Restores a value that was normalized before it was stored. For persistence only.</summary>
    public static Endpoint Rehydrate(string storedValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storedValue);
        return new Endpoint(storedValue);
    }

    public override string ToString() => Value;

    private static Result<Endpoint> Invalid(string message) =>
        Result.Failure<Endpoint>(DomainError.Validation(message, "endpoint"));

    /// <summary>
    /// <c>/path</c> or <c>https://host/path</c> becomes a path template; a word followed by a path or URL becomes
    /// <c>WORD /template</c> (the HTTP method, extension methods included). Anything after the path, such as the
    /// <c>HTTP/1.1</c> of a request line, is ignored. Null when the value is not a request.
    /// </summary>
    private static string? NormalizeRequest(string[] tokens)
    {
        if (PathOf(tokens[0]) is { } path)
        {
            return NormalizePath(path);
        }

        return tokens.Length > 1 && IsMethod(tokens[0]) && PathOf(tokens[1]) is { } methodPath
            ? tokens[0].ToUpperInvariant() + " " + NormalizePath(methodPath)
            : null;
    }

    /// <summary>Whitespace is collapsed. A URL-like name (<c>amqp://…</c>) loses its query and fragment, which often carry credentials.</summary>
    private static string NormalizeOperationName(string[] tokens)
    {
        var name = string.Join(' ', tokens);
        var scheme = name.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0)
        {
            return name;
        }

        var end = name.IndexOfAny(['?', '#'], scheme);
        return end < 0 ? name : name[..end].TrimEnd();
    }

    /// <summary>The token itself when it is a path, the path of an absolute http(s) URL, or null.</summary>
    private static string? PathOf(string token)
    {
        if (token[0] == '/')
        {
            return token;
        }

        return token.Contains("://", StringComparison.Ordinal)
               && Uri.TryCreate(token, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.AbsolutePath
            : null;
    }

    private static bool IsMethod(string token) => token.Length <= MaxMethodLength && token.All(char.IsAsciiLetter);

    /// <summary>Drops the query and fragment, collapses slashes and normalizes each segment.</summary>
    private static string NormalizePath(string path)
    {
        var end = path.AsSpan().IndexOfAny('?', '#');
        if (end >= 0)
        {
            path = path[..end];
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(NormalizeSegment);
        return "/" + string.Join('/', segments);
    }

    private static string NormalizeSegment(string segment)
    {
        if (IsIdentifier(segment))
        {
            return IdPlaceholder;
        }

#pragma warning disable CA1308 // Route segments are lowercase by convention; this is a normalization, not a comparison.
        return IsPlaceholder(segment) ? segment : segment.ToLowerInvariant();
#pragma warning restore CA1308
    }

    /// <summary>Route parameters that are already templated: <c>{name}</c>, <c>{id:int}</c>, <c>{*slug}</c>, <c>:name</c>.</summary>
    private static bool IsPlaceholder(string segment) =>
        (segment.Length > 2 && segment[0] == '{' && segment[^1] == '}'
            && (char.IsAsciiLetter(segment[1]) || segment[1] is '_' or '*'))
        || (segment.Length > 1 && segment[0] == ':'
            && segment.Skip(1).All(character => char.IsAsciiLetterOrDigit(character) || character == '_'));

    /// <summary>Segments that identify one record or carry a token: they would explode cardinality and may be sensitive.</summary>
    private static bool IsIdentifier(string segment) =>
        segment.All(char.IsAsciiDigit)
        || Guid.TryParseExact(segment, "D", out _)
        || Guid.TryParseExact(segment, "B", out _)
        || IsUlid(segment)
        || (segment.Length >= 16 && segment.All(char.IsAsciiHexDigit))
        || segment.Contains('@', StringComparison.Ordinal)
        || IsOpaqueToken(segment);

    private static bool IsUlid(string segment) =>
        segment.Length == 26
        && segment[0] is >= '0' and <= '7'
        && segment.All(character => CrockfordBase32.Contains(char.ToUpperInvariant(character), StringComparison.Ordinal));

    /// <summary>
    /// A long, random-looking token: at least 20 URL-safe characters with both letters and digits, and either at least
    /// 25% digits or a random-looking mix of upper and lower case (30% to 70% capitals). Literal segments are
    /// lowercased after this check, and a lowercase segment can only match on its digits, so the result is stable.
    /// </summary>
    private static bool IsOpaqueToken(string segment)
    {
        if (segment.Length < 20)
        {
            return false;
        }

        int digits = 0, upper = 0, lower = 0;
        foreach (var character in segment)
        {
            if (char.IsAsciiDigit(character))
            {
                digits++;
            }
            else if (char.IsAsciiLetterUpper(character))
            {
                upper++;
            }
            else if (char.IsAsciiLetterLower(character))
            {
                lower++;
            }
            else if (character is not ('-' or '_' or '.' or '~' or '+' or '=' or '%'))
            {
                return false;
            }
        }

        var letters = upper + lower;
        if (digits == 0 || letters == 0)
        {
            return false;
        }

        if (digits * 4 >= segment.Length)
        {
            return true;
        }

        var upperShare = (double)upper / letters;
        return upperShare is >= 0.3 and <= 0.7;
    }
}
