using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Incidents;

public sealed class IncidentSignatureTests
{
    /// <summary>
    /// The fingerprint format is a stored contract: changing it would split every existing incident after an upgrade.
    /// Expected values computed independently with <c>sha256sum</c>.
    /// </summary>
    [Theory]
    [InlineData("Npgsql.PostgresException", "Orders.OrderService.CreateAsync", "POST /api/orders",
        "8f6a5e433640150bb1c77a079b15f9edca371ed8132facc1dbadd82e7cfff695")]
    [InlineData("System.InvalidOperationException", "-", "-",
        "1f4608744dc8b9697a72569963b1cafdaf5c1a4fefdad1dd70d744288fe74a0a")]
    public void Fingerprint_Compute_MatchesTheKnownVector(string type, string location, string endpoint, string expected)
    {
        var fingerprint = Fingerprint.Compute(type, location, endpoint);

        fingerprint.Value.ShouldBe(expected);
        fingerprint.ToString().ShouldBe(expected);
        Fingerprint.IsWellFormed(fingerprint.Value).ShouldBeTrue();
    }

    [Fact]
    public void Fingerprint_Compute_NullPart_Throws()
    {
        Should.Throw<ArgumentNullException>(() => Fingerprint.Compute(null!, "-", "-"));
        Should.Throw<ArgumentNullException>(() => Fingerprint.Compute("-", null!, "-"));
        Should.Throw<ArgumentNullException>(() => Fingerprint.Compute("-", "-", null!));
    }

    [Fact]
    public void Fingerprint_Rehydrate_AcceptsOnlyLowercaseHex()
    {
        const string stored = "8f6a5e433640150bb1c77a079b15f9edca371ed8132facc1dbadd82e7cfff695";

        Fingerprint.Rehydrate(stored).ShouldBe(Fingerprint.Compute("Npgsql.PostgresException", "Orders.OrderService.CreateAsync", "POST /api/orders"));
        Should.Throw<FormatException>(() => Fingerprint.Rehydrate(stored.ToUpperInvariant()));
        Should.Throw<FormatException>(() => Fingerprint.Rehydrate(stored[..63]));
        Should.Throw<FormatException>(() => Fingerprint.Rehydrate(stored[..63] + "g"));
        Should.Throw<ArgumentNullException>(() => Fingerprint.Rehydrate(null!));
    }

    [Fact]
    public void For_UsesNormalizedTypeLocationAndEndpoint()
    {
        var exception = ExceptionDetails.Create(
            "System.Collections.Generic.KeyNotFoundException, System.Private.CoreLib",
            "boom",
            "   at Orders.Cache`1.<GetAsync>d__4.MoveNext() in /src/Cache.cs:line 7",
            reportedLocation: null).Value;
        var endpoint = Endpoint.Create("get /api/Orders/42").Value;

        var signature = IncidentSignature.For(exception, endpoint);

        signature.ExceptionType.ShouldBe("System.Collections.Generic.KeyNotFoundException");
        signature.Location.ShouldBe("Orders.Cache.GetAsync");
        signature.Endpoint!.Value.ShouldBe("GET /api/orders/{id}");
        signature.Fingerprint.ShouldBe(Fingerprint.Compute(
            "System.Collections.Generic.KeyNotFoundException", "Orders.Cache.GetAsync", "GET /api/orders/{id}"));
        signature.Title.ShouldBe("KeyNotFoundException at Orders.Cache.GetAsync (GET /api/orders/{id})");
    }

    [Fact]
    public void For_MissingParts_UseADash()
    {
        var signature = IncidentSignature.For(ExceptionDetails.Create("`1", null, null, null).Value, endpoint: null);

        signature.ExceptionType.ShouldBe(IncidentSignature.Missing);
        signature.Location.ShouldBe(IncidentSignature.Missing);
        signature.Endpoint.ShouldBeNull();
        signature.Fingerprint.ShouldBe(Fingerprint.Compute("-", "-", "-"));
        signature.Title.ShouldBe("-");
    }

    [Theory]
    [InlineData(null, "POST /api/orders", "PostgresException (POST /api/orders)")]
    [InlineData("Orders.OrderService.Create", null, "PostgresException at Orders.OrderService.Create")]
    public void Title_LeavesOutMissingParts(string? location, string? endpoint, string expected)
    {
        var exception = ExceptionDetails.Create("Npgsql.PostgresException", null, null, location).Value;

        IncidentSignature.For(exception, endpoint is null ? null : Endpoint.Create(endpoint).Value).Title.ShouldBe(expected);
    }

    [Fact]
    public void Title_IsCutTo500Characters()
    {
        var exception = ExceptionDetails.Create(
            "Errors." + new string('T', 250), null, null, string.Join('.', Enumerable.Repeat("Segment", 37))).Value;
        var endpoint = Endpoint.Create("/" + string.Join('/', Enumerable.Repeat("segment", 37))).Value;

        var title = IncidentSignature.For(exception, endpoint).Title;

        title.Length.ShouldBe(IncidentSignature.TitleMaxLength);
        title.ShouldEndWith("…");
    }

    [Fact]
    public void For_NullException_Throws() =>
        Should.Throw<ArgumentNullException>(() => IncidentSignature.For(null!, endpoint: null));

    [Fact]
    public void Fingerprint_IgnoresLineNumbersPathsAndMessages()
    {
        var first = TestData.Exception(line: 42, path: "/src/Orders/OrderService.cs");
        var second = ExceptionDetails.Create(
            "Npgsql.PostgresException",
            "a completely different message",
            @"   at Orders.OrderService.CreateAsync(Order order) in C:\agent\_work\7\s\Orders\OrderService.cs:line 977",
            reportedLocation: null).Value;

        IncidentSignature.For(second, endpoint: null).Fingerprint
            .ShouldBe(IncidentSignature.For(first, endpoint: null).Fingerprint);
    }

    [Fact]
    public void Fingerprint_DependsOnTypeLocationAndEndpoint()
    {
        var baseline = IncidentSignature.For(TestData.Exception(), Endpoint.Create("POST /api/orders").Value).Fingerprint;

        IncidentSignature.For(TestData.Exception(type: "System.TimeoutException"), Endpoint.Create("POST /api/orders").Value)
            .Fingerprint.ShouldNotBe(baseline);
        IncidentSignature.For(TestData.Exception(location: "Orders.Api.Post"), Endpoint.Create("POST /api/orders").Value)
            .Fingerprint.ShouldNotBe(baseline);
        IncidentSignature.For(TestData.Exception(), Endpoint.Create("PUT /api/orders").Value)
            .Fingerprint.ShouldNotBe(baseline);
        IncidentSignature.For(TestData.Exception(), endpoint: null).Fingerprint.ShouldNotBe(baseline);
    }

    [Fact]
    public void Property_SameFailureFromDifferentBuilds_SharesAFingerprint() =>
        PropertyCheck.ForAll(seed: 9101, random => (Line: random.Next(1, 100_000), Build: random.Next(1_000)), noise =>
        {
            var exception = TestData.Exception(line: noise.Line, path: $"/home/runner/work/{noise.Build}/src/Orders/OrderService.cs");
            var endpoint = Endpoint.Create($"POST /api/orders/{noise.Line}").Value;

            IncidentSignature.For(exception, endpoint).Fingerprint.Value
                .ShouldBe(Fingerprint.Compute("Npgsql.PostgresException", "Orders.OrderService.CreateAsync", "POST /api/orders/{id}").Value);
        });
}
