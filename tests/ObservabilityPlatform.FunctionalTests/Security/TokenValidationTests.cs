using System.Net;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>People's tokens (D-001, ARCHITECTURE section 9.1): issuer, audience, signature, lifetime and subject are checked.</summary>
public sealed class TokenValidationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public static TheoryData<string, string> RejectedTokens => new()
    {
        { "expired", "expired token" },
        { "not yet valid", "token not yet valid" },
        { "wrong issuer", "wrong issuer" },
        { "wrong audience", "wrong audience" },
        { "untrusted signing key", "invalid signature" },
        { "no subject", "token without a valid subject" },
        { "malformed", "malformed token" },
    };

    [Fact]
    public async Task ValidToken_SignsThePersonIn()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadJsonAsync<MeResponse>()).DisplayName.ShouldBe(TestPersonas.Operator.DisplayName);
    }

    [Theory]
    [MemberData(nameof(RejectedTokens))]
    public async Task RejectedToken_Gets401_WithAPlainBearerChallenge_AndIsRecordedWithAFixedReason(string kind, string reason)
    {
        var token = TokenOfKind(kind);
        using var client = api.Factory.CreateClientWithToken(token);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        await api.FlushSecurityRecordsAsync();
        var recorded = await api.AuditEntriesAsync(AuditActions.AuthenticationFailed);
        recorded.ShouldContain(entry => entry.Note == reason && entry.ActorType == ActorType.Anonymous && entry.Outcome == AuditOutcome.Failure);
        (await api.RowsContainingAsync(token)).ShouldBe(0);
        api.Factory.Logs.Lines.ShouldNotContain(line => line.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TokenExpiredWithinTheClockSkew_IsStillAccepted()
    {
        var issuedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        var token = TestTokenIssuer.CreateToken(new TestToken
        {
            Subject = TestPersonas.Operator.Subject,
            IssuedAt = issuedAt,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-10),
        });
        using var client = api.Factory.CreateClientWithToken(token);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MissingToken_Gets401_WithABearerChallenge()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
    }

    [Fact]
    public async Task AnApiKey_IsNeverAcceptedForPeople()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
    }

    [Fact]
    public async Task EveryRejectedToken_GetsTheSameAnswer()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var bodies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in RejectedTokens.Select(row => (string)row.Data.Item1))
        {
            using var client = api.Factory.CreateClientWithToken(TokenOfKind(kind));
            using var response = await client.GetAsync(TestUsers.MePath, cancellationToken);
            bodies.Add(StoredRecords.WithoutRequestIds(await response.ShouldBeProblemAsync(401, "unauthorized")));
        }

        bodies.Count.ShouldBe(1);
    }

    private static string TokenOfKind(string kind)
    {
        var now = DateTimeOffset.UtcNow;
        var valid = new TestToken { Subject = TestPersonas.Operator.Subject, Name = TestPersonas.Operator.DisplayName };
        return kind switch
        {
            "expired" => TestTokenIssuer.CreateToken(valid with { IssuedAt = now.AddMinutes(-10), ExpiresAt = now.AddMinutes(-5) }),
            "not yet valid" => TestTokenIssuer.CreateToken(valid with { IssuedAt = now.AddMinutes(5), ExpiresAt = now.AddMinutes(10) }),
            "wrong issuer" => TestTokenIssuer.CreateToken(valid with { Issuer = "https://elsewhere.test/realms/observability" }),
            "wrong audience" => TestTokenIssuer.CreateToken(valid with { Audience = "another-api" }),
            "untrusted signing key" => TestTokenIssuer.CreateToken(valid with { SigningKey = TestTokenIssuer.UntrustedKey }),
            "no subject" => TestTokenIssuer.CreateToken(valid with { Subject = null }),
            "malformed" => "not-a-jwt",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown token kind."),
        };
    }
}
