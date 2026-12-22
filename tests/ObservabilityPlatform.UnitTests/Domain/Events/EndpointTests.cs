using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.UnitTests.Domain.Events;

public sealed class EndpointTests
{
    private const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private const string Hex = "0123456789abcdefABCDEF";
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly string[] Literals =
        ["api", "Orders", "v1", "v2", "users", "ITEMS", "health", "search", "items:batchGet", "a.b", "x-y", "%20", "~me"];

    private static readonly string[] Placeholders = ["{id}", "{orderId:int}", "{*slug}", ":name", "{_x}"];

    private static readonly string[] Methods = ["GET", "get", "Post", "DELETE", "patch", "PROPFIND", "purge"];

    [Theory]
    // The examples of ARCHITECTURE section 7.3.
    [InlineData("post /api/Orders/123?x=1", "POST /api/orders/{id}")]
    [InlineData("job:send-invoices", "job:send-invoices")]
    // Methods: uppercased, extension methods kept, request-line trailers ignored.
    [InlineData("GET /api/orders", "GET /api/orders")]
    [InlineData("propfind /dav/files/42", "PROPFIND /dav/files/{id}")]
    [InlineData("GET /api/orders HTTP/1.1", "GET /api/orders")]
    [InlineData("  GET    /api/orders  ", "GET /api/orders")]
    // Paths without a method, slashes collapsed, query and fragment dropped.
    [InlineData("/api//orders/", "/api/orders")]
    [InlineData("/", "/")]
    [InlineData("/api/orders#top", "/api/orders")]
    [InlineData("/search?q=a b", "/search")]
    // Absolute URLs keep only their path.
    [InlineData("https://shop.example.com/api/Orders/7?token=abc", "/api/orders/{id}")]
    [InlineData("PUT http://localhost:8080/api/carts/99", "PUT /api/carts/{id}")]
    // Identifiers of every supported shape.
    [InlineData("/api/orders/0f8fe5c2-6b5e-4f2a-9d0e-9c1f3c2a7b11", "/api/orders/{id}")]
    [InlineData("/api/orders/{0F8FE5C2-6B5E-4F2A-9D0E-9C1F3C2A7B11}", "/api/orders/{id}")]
    [InlineData("/api/orders/01ARZ3NDEKTSV4RRFFQ69G5FAV", "/api/orders/{id}")]
    [InlineData("/api/blobs/deadbeefcafebabe", "/api/blobs/{id}")]
    [InlineData("/api/users/jane.doe@example.com/roles", "/api/users/{id}/roles")]
    [InlineData("/reset/eyJhbGciOiJIUzI1NiJ9xQ2a", "/reset/{id}")]
    [InlineData("/files/a1b2c3d4e5f6g7h8i9j0k", "/files/{id}")]
    [InlineData("/api/orders/0ABCDEFGHJKMNPQRSTVWXYZABC", "/api/orders/{id}")]
    // Tokens may contain any URL-safe separator, and need exactly 25% digits or 30% to 70% capitals.
    [InlineData("/files/a1b2c3d4-e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4_e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4.e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4~e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4+e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4=e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/a1b2c3d4%e5f6g7h8i9j", "/files/{id}")]
    [InlineData("/files/abcdefghijklmno12345", "/files/{id}")]
    [InlineData("/files/ABCDEFghijklmnopqrst1", "/files/{id}")]
    [InlineData("/files/ABCDEFGHIJKLMNopqrst1", "/files/{id}")]
    // Existing placeholders stay as they are; other literals are lowercased.
    [InlineData("/api/Orders/{orderId}/Lines/:lineNo", "/api/orders/{orderId}/lines/:lineNo")]
    [InlineData("/api/{*slug}", "/api/{*slug}")]
    [InlineData("/api/{*Slug}/{_Tenant}/:line_No", "/api/{*Slug}/{_Tenant}/:line_No")]
    // Not identifiers: short hex, version segments, readable words.
    [InlineData("/api/v1/cafe", "/api/v1/cafe")]
    [InlineData("/api/reports/summary-by-month", "/api/reports/summary-by-month")]
    [InlineData("/Products/ElectricToothbrushesAndAccessories", "/products/electrictoothbrushesandaccessories")]
    // Long segments with a few digits are tokens only with a random-looking mix of cases, not few or nearly all capitals.
    [InlineData("/docs/GettingStartedWithTheApiVersion2", "/docs/gettingstartedwiththeapiversion2")]
    [InlineData("/api/codes/ABCDEFGHIJKLMNOPQRST1", "/api/codes/abcdefghijklmnopqrst1")]
    // Not tokens: another separator, no digits, no letters. Not a ULID: over the largest timestamp, or a letter it never has.
    [InlineData("/files/A1b2c3d4:e5f6g7h8i9j0", "/files/a1b2c3d4:e5f6g7h8i9j0")]
    [InlineData("/docs/AbCdEfGhIjKlMnOpQrStUv", "/docs/abcdefghijklmnopqrstuv")]
    [InlineData("/periods/2026010100-2026013123", "/periods/2026010100-2026013123")]
    [InlineData("/api/codes/8ABCDEFGHJKMNPQRSTVWXYZABC", "/api/codes/8abcdefghjkmnpqrstvwxyzabc")]
    [InlineData("/api/codes/0ABCDEFGHJKMNPQRSTVWXYZABI", "/api/codes/0abcdefghjkmnpqrstvwxyzabi")]
    // Not placeholders, so lowercased like any literal: an unclosed or empty brace, a digit after the brace, a bare colon.
    [InlineData("/api/{Abc/{1}/{}/:/X", "/api/{abc/{1}/{}/:/x")]
    [InlineData("/api/{1X}/ABx}/:line-No", "/api/{1x}/abx}/:line-no")]
    // Operation names: kept, whitespace collapsed; URL-like names lose their query and fragment.
    [InlineData("Delete expired sessions", "Delete expired sessions")]
    [InlineData("SendInvoices   job", "SendInvoices job")]
    [InlineData("GET", "GET")]
    [InlineData("GET orders", "GET orders")]
    [InlineData("step2 /Data/7", "step2 /Data/7")]
    [InlineData("amqp://orders-queue?password=secret", "amqp://orders-queue")]
    [InlineData("kafka://topic/orders #fragment", "kafka://topic/orders")]
    [InlineData("://orders-queue?password=secret", "://orders-queue")]
    [InlineData("GET ftp://files.example.com/x?y=1", "GET ftp://files.example.com/x")]
    [InlineData("averyveryverylongwordthatisnotamethod /path/1", "averyveryverylongwordthatisnotamethod /path/1")]
    public void Create_Normalizes(string raw, string expected)
    {
        var endpoint = Endpoint.Create(raw);

        endpoint.IsSuccess.ShouldBeTrue(endpoint.Error?.Message);
        endpoint.Value.Value.ShouldBe(expected);
        endpoint.Value.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData(null, "must not be empty")]
    [InlineData("", "must not be empty")]
    [InlineData("   ", "must not be empty")]
    [InlineData("GET /api\u0007", "control characters")]
    [InlineData("job\nname", "control characters")]
    public void Create_Invalid_FailsOnEndpoint(string? raw, string messagePart)
    {
        var error = Endpoint.Create(raw).Error!;

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Target.ShouldBe("endpoint");
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void Create_InputTooLong_Fails()
    {
        Endpoint.Create("/" + new string('a', Endpoint.MaxInputLength)).Error!.Message.ShouldContain("2048");
        Endpoint.Create("/a?" + new string('a', Endpoint.MaxInputLength - 3)).Value.Value.ShouldBe("/a");
    }

    [Fact]
    public void Create_AMethodHasAtMost20Letters()
    {
        var longest = new string('m', Endpoint.MaxMethodLength);

        Endpoint.Create(longest + " /Path/1").Value.Value.ShouldBe(longest.ToUpperInvariant() + " /path/{id}");
        Endpoint.Create(longest + "m /Path/1").Value.Value.ShouldBe(longest + "m /Path/1");
    }

    [Fact]
    public void Create_NormalizedValueTooLong_Fails() =>
        Endpoint.Create("/" + string.Join('/', Enumerable.Repeat("segment", 40))).Error!.Message.ShouldContain("after normalization");

    [Fact]
    public void Create_LongInputThatShrinks_Succeeds() =>
        Endpoint.Create("/api/orders?" + new string('x', 1_500)).Value.Value.ShouldBe("/api/orders");

    [Fact]
    public void Rehydrate_KeepsTheStoredValue()
    {
        Endpoint.Rehydrate("POST /api/orders/{id}").Value.ShouldBe("POST /api/orders/{id}");
        Should.Throw<ArgumentException>(() => Endpoint.Rehydrate(" "));
    }

    [Fact]
    public void Property_NormalizingTwice_ChangesNothing() =>
        PropertyCheck.ForAll(seed: 7301, GenerateEndpoint, raw =>
        {
            var once = Endpoint.Create(raw);
            if (once.IsSuccess)
            {
                Endpoint.Create(once.Value.Value).Value.Value.ShouldBe(once.Value.Value);
            }
        });

    [Fact]
    public void Property_Requests_KeepNoQueryAndNoIdentifiers() =>
        PropertyCheck.ForAll(seed: 7302, GenerateRequest, request =>
        {
            var result = Endpoint.Create(request.Raw);
            if (result.IsFailure)
            {
                return;
            }

            var value = result.Value.Value;
            value.ShouldNotContain('?');
            value.ShouldNotContain('#');
            value.Length.ShouldBeLessThanOrEqualTo(Endpoint.MaxLength);
            foreach (var identifier in request.Identifiers)
            {
                value.ShouldNotContain(identifier, Case.Insensitive);
            }

            foreach (var segment in value.Split(' ')[^1].Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                segment.All(char.IsAsciiDigit).ShouldBeFalse();
                Guid.TryParse(segment, out _).ShouldBeFalse();
            }
        });

    [Fact]
    public void Property_AnyPrintableInput_NeverThrows() =>
        PropertyCheck.ForAll(seed: 7303, random => random.Chars(" !\"#$%&'()*+,-./0123456789:;<=>?@ABCxyz[\\]^_`{|}~", 1, 80), raw =>
        {
            var result = Endpoint.Create(raw);
            if (result.IsSuccess)
            {
                result.Value.Value.ShouldNotBeNullOrWhiteSpace();
                Endpoint.Create(result.Value.Value).Value.Value.ShouldBe(result.Value.Value);
            }
        });

    private static string GenerateEndpoint(Random random) =>
        random.Chance(0.15) ? random.Chars(Alphanumeric + " :-_./", 1, 40) : GenerateRequest(random).Raw;

    private static GeneratedRequest GenerateRequest(Random random)
    {
        var identifiers = new List<string>();
        var segments = new List<string>();
        for (var index = random.Next(0, 7); index > 0; index--)
        {
            var (segment, isIdentifier) = GenerateSegment(random);
            segments.Add(segment);
            if (isIdentifier)
            {
                identifiers.Add(segment);
            }
        }

        var separator = random.Chance(0.2) ? "//" : "/";
        var path = separator + string.Join(separator, segments) + (random.Chance(0.2) ? "/" : string.Empty);
        if (random.Chance(0.3))
        {
            path += "?token=" + random.Chars(Alphanumeric, 1, 30);
        }

        if (random.Chance(0.2))
        {
            path += "#" + random.Chars(Alphanumeric, 0, 10);
        }

        if (random.Chance(0.15))
        {
            path = (random.Chance(0.5) ? "https://" : "http://") + "host.example.com" + path;
        }

        var raw = random.Chance(0.6) ? random.Pick(Methods) + " " + path : path;
        if (random.Chance(0.1))
        {
            raw += " HTTP/1.1";
        }

        return new GeneratedRequest(raw, identifiers);
    }

    // Numbers have at least 5 digits and tokens at least 25% digits, so neither can match a literal by chance.
    private static (string Segment, bool IsIdentifier) GenerateSegment(Random random) => random.Next(9) switch
    {
        0 => (random.NextInt64(10_000, 10_000_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture), true),
        1 => (NextGuid(random).ToString(random.Chance(0.5) ? "D" : "B"), true),
        2 => (random.Chars("01234567", 1, 1) + random.Chars(Crockford, 25, 25), true),
        3 => (random.Chars(Hex, 16, 40), true),
        4 => (random.Chars(Alphanumeric, 3, 8) + "@" + random.Chars(Alphanumeric, 3, 8) + ".com", true),
        5 => (random.Chars("0123456789", 8, 8) + random.Chars(Alphanumeric, 12, 24), true),
        6 => (random.Pick(Placeholders), false),
        _ => (random.Pick(Literals), false),
    };

    private static Guid NextGuid(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    private sealed record GeneratedRequest(string Raw, IReadOnlyList<string> Identifiers)
    {
        public override string ToString() => Raw;
    }
}
