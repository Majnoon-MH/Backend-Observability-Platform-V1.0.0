namespace ObservabilityPlatform.Application.Ingestion.Sanitization;

/// <summary>
/// The detectors that run on every free-text value before it is stored (D-016, ARCHITECTURE section 9.4), in priority
/// order: when two matches overlap, the earlier detector's marker is used. They err on the side of redacting: a
/// harmless value that looks like a secret is replaced, which is visible in the event; a leaked secret is not.
/// </summary>
public static class SecretDetectors
{
    /// <summary>PEM private keys, from the BEGIN line to the END line (or the end of the text, when it was cut).</summary>
    public static SecretDetector PrivateKey { get; } = SecretDetector.Scanner("private-key", FindPrivateKeys);

    /// <summary>JSON Web Tokens: three base64url parts, the first two being JSON objects (<c>eyJ</c>).</summary>
    public static SecretDetector Jwt { get; } =
        SecretDetector.Pattern("jwt", @"eyJ[A-Za-z0-9_-]{5,}\.eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*");

    /// <summary>This platform's own source keys, <c>obs_&lt;keyId&gt;_&lt;secret&gt;</c>, also when the secret was cut short.</summary>
    public static SecretDetector PlatformApiKey { get; } =
        SecretDetector.Pattern("api-key", @"obs_[A-Za-z0-9]{16}_[A-Za-z0-9]{8,}");

    /// <summary>Well-known cloud and service key formats (AWS, GitHub, Slack, Google, Stripe, OpenAI-style, npm).</summary>
    public static SecretDetector AccessKey { get; } = SecretDetector.Pattern(
        "access-key",
        @"\b(?:(?:AKIA|ASIA|ABIA|ACCA)[A-Z0-9]{16}|gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,}|xox[abposr]-[A-Za-z0-9-]{10,}"
        + @"|AIza[A-Za-z0-9_-]{35}|[sr]k_(?:live|test)_[A-Za-z0-9]{10,}|sk-(?:ant-|proj-)?[A-Za-z0-9_-]{20,}|npm_[A-Za-z0-9]{36})");

    /// <summary>The value of an <c>Authorization</c> header in any scheme: the scheme and its credentials.</summary>
    public static SecretDetector AuthorizationHeader { get; } = SecretDetector.Pattern(
        "authorization",
        @"\b(?:proxy-)?authorization[""']?\s*[:=]\s*[""']?(?<secret>[^\s,;&""'\[][^\s,;&""']*(?:[ \t]+[^\s,;&""']+)?)",
        ignoreCase: true);

    /// <summary>The whole value of a <c>Cookie</c> or <c>Set-Cookie</c> header, to the end of the line.</summary>
    public static SecretDetector Cookie { get; } = SecretDetector.Pattern(
        "cookie", @"\b(?:set-)?cookie[""']?\s*:\s*[""']?(?<secret>[^\r\n""']+)", ignoreCase: true);

    /// <summary>A bearer token: at least 16 token characters that don't read like a plain word.</summary>
    public static SecretDetector Bearer { get; } = SecretDetector.Pattern(
        "bearer", @"\bbearer\s+(?<secret>[A-Za-z0-9._~+/=-]{16,})", ignoreCase: true, confirm: LooksLikeToken);

    /// <summary>Basic credentials: base64 text that decodes to <c>user:password</c>.</summary>
    public static SecretDetector Basic { get; } = SecretDetector.Pattern(
        "basic", @"\bbasic\s+(?<secret>[A-Za-z0-9+/]{4,}={0,2})", ignoreCase: true, confirm: IsBasicCredential);

    /// <summary>The password in a URL's user information: <c>scheme://user:password@host</c>.</summary>
    public static SecretDetector UrlPassword { get; } = SecretDetector.Pattern(
        "password", @"\b[A-Za-z][A-Za-z0-9+.-]*://[^\s:/?#@]+:(?<secret>[^\s/?#@]+)@");

    /// <summary>
    /// The value assigned to a sensitive name: <c>password=…</c>, <c>"token": "…"</c>, <c>Pwd=…;</c> in connection strings,
    /// <c>client_secret=…</c> in query strings, and so on.
    /// </summary>
    public static SecretDetector Assignment { get; } = SecretDetector.Pattern(
        "secret",
        @"(?:^|[^A-Za-z0-9])(?:password|passwd|pwd|secret|client[_-]?secret|api[_-]?key|access[_-]?key|access[_-]?token"
        + @"|refresh[_-]?token|id[_-]?token|auth[_-]?token|token|credentials?|private[_-]?key|account[_-]?key"
        + @"|shared[_-]?access[_-]?key|sig|session[_-]?id)[""']?\s*[:=]\s*"
        + @"(?:""(?<secret>[^""\r\n]+)|'(?<secret>[^'\r\n]+)|(?<secret>[^\s,;&'""]+))",
        ignoreCase: true);

    /// <summary>Payment card numbers (13 to 19 digits, plain or in groups of four, Amex 4-6-5) that pass the Luhn check.</summary>
    public static SecretDetector CardNumber { get; } = SecretDetector.Pattern(
        "card",
        @"\b(?:[2-6][0-9]{12,18}|[2-6][0-9]{3}(?: [0-9]{4}){3}|[2-6][0-9]{3}(?:-[0-9]{4}){3}|3[47][0-9]{2}[ -][0-9]{6}[ -][0-9]{5})\b",
        confirm: PassesLuhn);

    /// <summary>Email addresses: the part before <c>@</c> becomes <c>***</c>; the domain stays, for operations.</summary>
    public static SecretDetector Email { get; } = SecretDetector.Pattern(
        "email",
        @"(?:^|[^A-Za-z0-9._%+-])(?<secret>[A-Za-z0-9._%+-]+)@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,24}\b",
        replacement: EmailMask);

    public const string EmailMask = "***";

    /// <summary>Every detector, in priority order.</summary>
    public static IReadOnlyList<SecretDetector> All { get; } =
    [
        PrivateKey, Jwt, PlatformApiKey, AccessKey, AuthorizationHeader, Cookie, Bearer, Basic, UrlPassword, Assignment,
        CardNumber, Email,
    ];

    private const int MaxPemLabelLength = 64;

    /// <summary>The Luhn checksum over the digits of <paramref name="candidate"/> (separators are skipped).</summary>
    public static bool PassesLuhn(string candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        int sum = 0, digits = 0;
        for (var index = candidate.Length - 1; index >= 0; index--)
        {
            if (!char.IsAsciiDigit(candidate[index]))
            {
                continue;
            }

            var digit = candidate[index] - '0';
            if (digits % 2 == 1)
            {
                digit = digit * 2 > 9 ? (digit * 2) - 9 : digit * 2;
            }

            sum += digit;
            digits++;
        }

        return digits > 0 && sum % 10 == 0;
    }

    /// <summary>Random-looking rather than a word: a digit, a capital after the first letter, or a token symbol.</summary>
    private static bool LooksLikeToken(string value) =>
        value.Any(char.IsAsciiDigit)
        || value.Skip(1).Any(char.IsAsciiLetterUpper)
        || value.Any(character => character is '.' or '_' or '~' or '+' or '/' or '=' or '-');

    private static bool IsBasicCredential(string value)
    {
        if (value.Length % 4 != 0)
        {
            return false;
        }

        var decoded = new byte[value.Length / 4 * 3];
        return Convert.TryFromBase64String(value, decoded, out var written) && decoded.AsSpan(0, written).Contains((byte)':');
    }

    private static IEnumerable<TextSpan> FindPrivateKeys(string text)
    {
        const string Begin = "-----BEGIN ";
        const string End = "-----END ";
        const string Dashes = "-----";

        var from = 0;
        while (true)
        {
            var start = text.IndexOf(Begin, from, StringComparison.Ordinal);
            if (start < 0)
            {
                yield break;
            }

            var labelStart = start + Begin.Length;
            var labelEnd = text.IndexOf(Dashes, labelStart, StringComparison.Ordinal);
            if (labelEnd < 0)
            {
                yield break;
            }

            var label = text.AsSpan(labelStart, labelEnd - labelStart);
            if (label.Length > MaxPemLabelLength || !label.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
            {
                from = labelStart;
                continue;
            }

            var stop = text.Length;
            var footer = text.IndexOf(End, labelEnd + Dashes.Length, StringComparison.Ordinal);
            if (footer >= 0)
            {
                var close = text.IndexOf(Dashes, footer + End.Length, StringComparison.Ordinal);
                stop = close < 0 ? text.Length : close + Dashes.Length;
            }

            yield return new TextSpan(start, stop - start);
            from = stop;
        }
    }
}
