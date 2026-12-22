using System.Globalization;
using System.Text;
using ObservabilityPlatform.Application.Ingestion.Sanitization;
using ObservabilityPlatform.UnitTests.Domain;

namespace ObservabilityPlatform.UnitTests.Application.Ingestion;

/// <summary>
/// The secret detectors (D-016): every kind is found and replaced, look-alikes are left alone, overlapping matches are
/// replaced once, and the result is stable. The canaries are made up: none is a real credential.
/// </summary>
public sealed class SecretRedactorTests
{
    private static readonly SecretRedactor Redactor = SecretRedactor.Default;

    /// <summary>Text, the secret in it that must disappear, and the text expected after redaction.</summary>
    public static TheoryData<string, string, string> Secrets => new()
    {
        {
            "token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJjYW5hcnkifQ.c2lnbmF0dXJlLWNhbmFyeQ was refused",
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJjYW5hcnkifQ.c2lnbmF0dXJlLWNhbmFyeQ",
            "token [REDACTED:jwt] was refused"
        },
        {
            "unsigned eyJhbGciOiJub25lIn0.eyJzdWIiOiJjYW5hcnkifQ. accepted",
            "eyJhbGciOiJub25lIn0.eyJzdWIiOiJjYW5hcnkifQ.",
            "unsigned [REDACTED:jwt] accepted"
        },
        {
            "key obs_AbCdEfGh12345678_abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ leaked",
            "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ",
            "key [REDACTED:api-key] leaked"
        },
        { "cut obs_AbCdEfGh12345678_abcdefgh", "obs_AbCdEfGh12345678_abcdefgh", "cut [REDACTED:api-key]" },
        { "aws AKIAIOSFODNN7EXAMPLE used", "AKIAIOSFODNN7EXAMPLE", "aws [REDACTED:access-key] used" },
        { "gh ghp_abcdefghijklmnopqrstuvwxyz0123456789", "ghp_abcdefghijklmnopqrstuvwxyz0123456789", "gh [REDACTED:access-key]" },
        {
            "pat github_pat_11ABCDEFG0123456789_abcdefghij",
            "github_pat_11ABCDEFG0123456789_abcdefghij",
            "pat [REDACTED:access-key]"
        },
        { "slack xoxb-123456789012-abcdefghij", "xoxb-123456789012-abcdefghij", "slack [REDACTED:access-key]" },
        { "maps AIzaSyA1234567890abcdefghijklmnopqrstuv", "AIzaSyA1234567890abcdefghijklmnopqrstuv", "maps [REDACTED:access-key]" },
        { "stripe sk_live_0123456789abcdefABCDEF", "sk_live_0123456789abcdefABCDEF", "stripe [REDACTED:access-key]" },
        { "llm sk-proj-abcdefghijklmnopqrstuvwxyz012345", "sk-proj-abcdefghijklmnopqrstuvwxyz012345", "llm [REDACTED:access-key]" },
        { "npm npm_abcdefghijklmnopqrstuvwxyz0123456789", "npm_abcdefghijklmnopqrstuvwxyz0123456789", "npm [REDACTED:access-key]" },
        {
            "Authorization: Digest username=canary failed",
            "username=canary",
            "Authorization: [REDACTED:authorization] failed"
        },
        { "{\"authorization\": \"Token abc123\"}", "abc123", "{\"authorization\": \"[REDACTED:authorization]\"}" },
        { "sent Bearer AbCdEf0123456789xyz now", "AbCdEf0123456789xyz", "sent Bearer [REDACTED:bearer] now" },
        { "header Basic dXNlcjpodW50ZXIy here", "dXNlcjpodW50ZXIy", "header Basic [REDACTED:basic] here" },
        {
            "db postgres://app:hunter2@db.internal:5432/platform down",
            "hunter2",
            "db postgres://app:[REDACTED:password]@db.internal:5432/platform down"
        },
        { "Host=db;Username=app;Password=hunter2;Timeout=5", "hunter2", "Host=db;Username=app;Password=[REDACTED:secret];Timeout=5" },
        { "Server=x;Pwd='hunter 2';", "hunter 2", "Server=x;Pwd='[REDACTED:secret]';" },
        { "{\"client_secret\": \"s3cr3t value\"}", "s3cr3t value", "{\"client_secret\": \"[REDACTED:secret]\"}" },
        { "GET /cb?access_token=abc123&state=x", "abc123", "GET /cb?access_token=[REDACTED:secret]&state=x" },
        { "api-key: k3y-v4lue", "k3y-v4lue", "api-key: [REDACTED:secret]" },
        { "password=[starts-with-bracket", "[starts-with-bracket", "password=[REDACTED:secret]" },
        { "Cookie: session=abc123; theme=dark", "session=abc123", "Cookie: [REDACTED:cookie]" },
        {
            "key:\n-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA\n-----END RSA PRIVATE KEY-----\nend",
            "MIIEowIBAAKCAQEA",
            "key:\n[REDACTED:private-key]\nend"
        },
        {
            "cut -----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEA",
            "b3BlbnNzaC1rZXktdjEA",
            "cut [REDACTED:private-key]"
        },
        { "card 4111 1111 1111 1111 declined", "4111 1111 1111 1111", "card [REDACTED:card] declined" },
        { "card 4111111111111111.", "4111111111111111", "card [REDACTED:card]." },
        { "card 5500-0000-0000-0004 ok", "5500-0000-0000-0004", "card [REDACTED:card] ok" },
        { "amex 3782 822463 10005", "3782 822463 10005", "amex [REDACTED:card]" },
        { "mail jane.doe+ops@example.co.uk, thanks", "jane.doe+ops", "mail ***@example.co.uk, thanks" },
    };

    /// <summary>Look-alikes that must stay as they are.</summary>
    public static TheoryData<string> Harmless =>
    [
        "Order 42 failed after 812.4 ms",
        "Created 2026-12-19T10:15:30.123Z for 9f1c2b7e-0d4a-4c8e-9a51-2f0e7c1d3b6a",
        "the bearer of bad news",
        "a bearer responsibilities clause",
        "Basic information is missing",
        "Basic auth failed",
        "timestamp 1734600000000",
        "card 4111111111111112 fails the Luhn check",
        "token_count: 42 and tokens: 7",
        "user@localhost has no domain",
        "Pwd is fine",
        "at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42",
        "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----",
        "the task-scheduler-service-instance-01 started",
        "password=***",
        "already [REDACTED:jwt] and ***@example.com",
        string.Empty,
    ];

    [Theory]
    [MemberData(nameof(Secrets))]
    public void ASecret_IsReplacedByItsMarker_AndCounted(string text, string secret, string expected)
    {
        var result = Redactor.Redact(text);

        result.Text.ShouldBe(expected);
        result.Text!.ShouldNotContain(secret, Case.Sensitive);
        result.Count.ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(Harmless))]
    public void AHarmlessText_IsLeftAsItIs(string text)
    {
        var result = Redactor.Redact(text);

        result.Text.ShouldBe(text);
        result.Count.ShouldBe(0);
    }

    [Fact]
    public void Null_StaysNull()
    {
        Redactor.Redact(null).ShouldBe(new RedactedText(null, 0));
    }

    [Fact]
    public void OverlappingMatches_AreReplacedOnce_WithTheMarkerOfTheMatchThatStartsFirst()
    {
        // The bearer and JWT detectors both match the token; the authorization header starts earlier and covers both.
        var result = Redactor.Redact("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.c2ln and more");

        result.Text.ShouldBe("Authorization: [REDACTED:authorization] and more");
        result.Count.ShouldBe(1);
    }

    [Fact]
    public void ASecretInsideALongerOne_NeverEndsTheReplacementEarly()
    {
        // Without the longest end, the tail of the outer secret would stay readable.
        var redactor = Detectors(("outer", "<[^>]*>"), ("inner", "key[0-9]"));

        redactor.Redact("a <key1 hidden-tail> b").ShouldBe(new RedactedText("a [REDACTED:outer] b", 1));
    }

    [Fact]
    public void PartlyOverlappingSecrets_AreReplacedTogether()
    {
        Detectors(("left", "abcd"), ("right", "cdef")).Redact("x abcdef y").ShouldBe(new RedactedText("x [REDACTED:left] y", 1));
    }

    [Fact]
    public void AtTheSameStart_TheLongestMatchNamesTheMarker_ThenTheFirstDetector()
    {
        Detectors(("short", "abc"), ("long", "abcdef")).Redact("abcdef").ShouldBe(new RedactedText("[REDACTED:long]", 1));
        Detectors(("first", "abc"), ("second", "abc")).Redact("abc").ShouldBe(new RedactedText("[REDACTED:first]", 1));
    }

    [Fact]
    public void AdjacentSecrets_AreCountedSeparately()
    {
        Detectors(("one", "abc"), ("two", "def")).Redact("abcdef").ShouldBe(new RedactedText("[REDACTED:one][REDACTED:two]", 2));
    }

    [Theory]
    [InlineData("abcdefghijklmnop7")]
    [InlineData("abcdefghIjklmnopq")]
    [InlineData("abcdefgh.ijklmnop")]
    [InlineData("abcdefgh_ijklmnop")]
    [InlineData("abcdefgh~ijklmnop")]
    [InlineData("abcdefgh+ijklmnop")]
    [InlineData("abcdefgh/ijklmnop")]
    [InlineData("abcdefghijklmnop=")]
    [InlineData("abcdefgh-ijklmnop")]
    public void ABearerToken_IsRecognizedByOneDigit_OneInnerCapital_OrOneSymbol(string token)
    {
        Redactor.Redact("BEARER " + token).ShouldBe(new RedactedText("BEARER [REDACTED:bearer]", 1));
    }

    [Theory]
    [InlineData("bearer responsibilitieslist")]
    [InlineData("bearer Responsibilitieslist")]
    public void AWordAfterBearer_IsNotAToken(string text)
    {
        Redactor.Redact(text).ShouldBe(new RedactedText(text, 0));
    }

    [Fact]
    public void SeveralSecrets_AreEachCounted()
    {
        var result = Redactor.Redact("a@example.com and b@example.com, password=x, AKIAIOSFODNN7EXAMPLE");

        result.Text.ShouldBe("***@example.com and ***@example.com, password=[REDACTED:secret], [REDACTED:access-key]");
        result.Count.ShouldBe(4);
    }

    [Fact]
    public void AnUnterminatedPrivateKeyLabel_OrAnOverlongOne_IsNotAKey()
    {
        Redactor.Redact("-----BEGIN PRIVATE KEY").Count.ShouldBe(0);
        Redactor.Redact("-----BEGIN " + new string('X', 70) + " PRIVATE KEY-----\nabc").Count.ShouldBe(0);
        Redactor.Redact("-----BEGIN " + new string('X', 53) + " PRIVATE KEY-----\nabc").Count.ShouldBe(0);
        Redactor.Redact("-----BEGIN " + new string('X', 52) + " PRIVATE KEY-----\nabc").Count.ShouldBe(1);
    }

    [Fact]
    public void APrivateKeyWithoutTheClosingDashes_IsRedactedToTheEnd()
    {
        var result = Redactor.Redact("x -----BEGIN PRIVATE KEY-----\nMIIE\n-----END PRIVATE KEY");

        result.Text.ShouldBe("x [REDACTED:private-key]");
    }

    [Theory]
    [InlineData("[REDACTED:jwt]", true)]
    [InlineData("***", true)]
    [InlineData("[REDACTED:]", false)]
    [InlineData("[REDACTED:a b]", false)]
    [InlineData("[REDACTED: a]", false)]
    [InlineData("[REDACTED:x]]", false)]
    [InlineData("[REDACTED:x", false)]
    [InlineData("REDACTED", false)]
    public void IsMarker_RecognizesOnlyWholeMarkers(string value, bool expected)
    {
        SecretRedactor.IsMarker(value).ShouldBe(expected);
    }

    [Theory]
    [InlineData("4111111111111111", true)]
    [InlineData("4111 1111 1111 1111", true)]
    [InlineData("378282246310005", true)]
    [InlineData("4111111111111112", false)]
    [InlineData("", false)]
    public void PassesLuhn_ChecksTheDigits(string candidate, bool expected)
    {
        SecretDetectors.PassesLuhn(candidate).ShouldBe(expected);
    }

    [Fact]
    public void AnEmptyMatch_IsNeverASecret()
    {
        var detector = SecretDetector.Pattern("test", "key=(?<secret>[0-9]*)");

        detector.Find("key= and key=42").ShouldBe([new TextSpan(13, 2)]);
        new SecretRedactor([detector]).Redact("key= and key=42").ShouldBe(new RedactedText("key= and key=[REDACTED:test]", 1));
    }

    [Fact]
    public void ADetectorWithoutAKind_IsRefused()
    {
        Should.Throw<ArgumentException>(() => SecretDetector.Pattern(" ", "x"));
        Should.Throw<ArgumentNullException>(() => SecretDetector.Scanner("kind", null!));
        Should.Throw<ArgumentNullException>(() => new SecretRedactor(null!));
        Should.Throw<ArgumentNullException>(() => SecretDetectors.Jwt.Find(null!).ToList());
    }

    [Fact]
    public void RandomTexts_NeverKeepAnEmbeddedSecret_AndRedactingAgainChangesNothing()
    {
        PropertyCheck.ForAll(seed: 20261219, Sample.Generate, sample =>
        {
            var once = Redactor.Redact(sample.Text);
            foreach (var secret in sample.Secrets)
            {
                once.Text!.ShouldNotContain(secret);
            }

            once.Count.ShouldBeGreaterThanOrEqualTo(sample.Secrets.Count);
            var twice = Redactor.Redact(once.Text);
            twice.Text.ShouldBe(once.Text);
            twice.Count.ShouldBe(0);
        }, runs: 600);
    }

    private static SecretRedactor Detectors(params (string Kind, string Pattern)[] detectors) =>
        new([.. detectors.Select(detector => SecretDetector.Pattern(detector.Kind, detector.Pattern))]);

    /// <summary>Filler words with 0 to 4 secrets of random kinds in between.</summary>
    private sealed record Sample(string Text, IReadOnlyList<string> Secrets)
    {
        private const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        private const string Base64Url = Alphanumeric + "-_";

        private static readonly string[] Words =
        [
            "order", "failed", "after", "812", "ms", "retry", "GET", "/api/orders/42", "user", "timeout", "2026-12-19",
            "status=500", "ok", "queue", "x-request-id", "deadline", "v1.2.3", "{", "}", "[", "]", "(", ")", "#7", "€", "日本",
        ];

        private static readonly string[] Separators = [" ", "\n", ", ", "; ", " | ", "\t"];

        public static Sample Generate(Random random)
        {
            var text = new StringBuilder();
            var secrets = new List<string>();
            var parts = random.Next(1, 12);
            var secretCount = random.Next(0, 5);
            for (var part = 0; part < parts + secretCount; part++)
            {
                if (part > 0)
                {
                    text.Append(random.Pick(Separators));
                }

                if (secrets.Count < secretCount && random.Chance(0.4))
                {
                    var (embedded, secret) = Secret(random);
                    text.Append(embedded);
                    secrets.Add(secret);
                }
                else
                {
                    text.Append(random.Pick(Words));
                }
            }

            return new Sample(text.ToString(), secrets);
        }

        public override string ToString() => Text;

        /// <summary>How the secret appears in the text, and the part of it that must disappear.</summary>
        private static (string Embedded, string Secret) Secret(Random random)
        {
            switch (random.Next(10))
            {
                case 0:
                    var jwt = "eyJ" + Random(random, Base64Url, 20) + ".eyJ" + Random(random, Base64Url, 30) + "." + Random(random, Base64Url, 40);
                    return (jwt, jwt);
                case 1:
                    var key = "obs_" + Random(random, Alphanumeric, 16) + "_" + Random(random, Alphanumeric, 43);
                    return (key, key);
                case 2:
                    var aws = "AKIA" + Random(random, "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567", 16);
                    return (aws, aws);
                case 3:
                    var bearer = Random(random, Alphanumeric, 24) + "9";
                    return ("Bearer " + bearer, bearer);
                case 4:
                    var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("user:" + Random(random, Alphanumeric, 12)));
                    return ("Basic " + basic, basic);
                case 5:
                    var password = Random(random, Alphanumeric, 14);
                    return ("https://svc:" + password + "@host.example/path", password);
                case 6:
                    var secret = Random(random, Alphanumeric, 18);
                    return random.Next(4) switch
                    {
                        0 => ("password=" + secret, secret),
                        1 => ("client_secret: " + secret, secret),
                        2 => ("\"token\":\"" + secret + "\"", secret),
                        _ => ("Pwd=" + secret, secret),
                    };
                case 7:
                    var card = CardNumber(random);
                    return (card, card);
                case 8:
                    var local = Random(random, "abcdefghijklmnopqrstuvwxyz", 10) + "." + Random(random, Alphanumeric, 6);
                    return (local + "@mail.example.org", local);
                default:
                    var body = Random(random, Alphanumeric + "+/", 64);
                    return ("-----BEGIN PRIVATE KEY-----\n" + body + "\n-----END PRIVATE KEY-----", body);
            }
        }

        private static string Random(Random random, string alphabet, int length) =>
            string.Create(length, (random, alphabet), (span, state) =>
            {
                for (var index = 0; index < span.Length; index++)
                {
                    span[index] = state.alphabet[state.random.Next(state.alphabet.Length)];
                }
            });

        /// <summary>A 16-digit Visa-like number with a valid Luhn check digit.</summary>
        private static string CardNumber(Random random)
        {
            var digits = "4" + Random(random, "0123456789", 14);
            for (var check = 0; check <= 9; check++)
            {
                var candidate = digits + check.ToString(CultureInfo.InvariantCulture);
                if (SecretDetectors.PassesLuhn(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException("One check digit always passes.");
        }
    }
}
