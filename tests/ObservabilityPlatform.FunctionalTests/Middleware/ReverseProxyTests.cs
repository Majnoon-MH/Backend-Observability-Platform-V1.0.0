using Microsoft.AspNetCore.Mvc.Testing;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Middleware;

/// <summary>
/// Security records show the client behind a configured proxy, and nobody else can claim another address (D-063).
/// Browsers are told to stay on HTTPS when the client's own connection used it.
/// </summary>
public sealed class ReverseProxyTests(ReverseProxyTests.BehindProxyFixture proxied, ApiFixture direct)
    : IClassFixture<ReverseProxyTests.BehindProxyFixture>, IClassFixture<ApiFixture>
{
    private const string Proxy = "10.20.0.5";
    private const string Client = "203.0.113.9";
    private const string Stranger = "198.51.100.7";

    [Fact]
    public async Task ATrustedProxy_SaysWhoTheClientIs_AndThatItUsedHttps()
    {
        using var response = await SendAsync(proxied, Proxy, forwardedFor: Client);

        response.Headers.GetValues("Strict-Transport-Security").ShouldBe(["max-age=31536000"]);
        (await RecordedAddressAsync(proxied, response)).ShouldBe(Client);
    }

    [Fact]
    public async Task OnlyTheProxysOwnEntry_IsBelieved()
    {
        // The client sent the first entry itself; the proxy appended the address it really saw.
        using var response = await SendAsync(proxied, Proxy, forwardedFor: $"192.0.2.1, {Client}");

        (await RecordedAddressAsync(proxied, response)).ShouldBe(Client);
    }

    [Fact]
    public async Task ACallerThatIsNotTheProxy_CantClaimAnotherAddress()
    {
        using var response = await SendAsync(proxied, Stranger, forwardedFor: Client);

        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
        (await RecordedAddressAsync(proxied, response)).ShouldBe(Stranger);
    }

    [Fact]
    public async Task WithoutAConfiguredProxy_ForwardedHeadersAreIgnored_EvenFromThisMachine()
    {
        using var response = await SendAsync(direct, "127.0.0.1", forwardedFor: Client);

        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
        (await RecordedAddressAsync(direct, response)).ShouldBe("127.0.0.1");
    }

    /// <summary>A request without credentials: it is refused, and the refusal is recorded with the client's address.</summary>
    private static async Task<HttpResponseMessage> SendAsync(ApiFixture api, string remoteAddress, string forwardedFor)
    {
        using var client = api.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://observability.example") });
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer not-a-token").ShouldBeTrue();
        using var request = new HttpRequestMessage(HttpMethod.Get, TestUsers.MePath);
        request.Headers.Add(FunctionalApiFactory.RemoteAddressHeader, remoteAddress);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        await response.ShouldBeProblemAsync(401, "unauthorized");
        return response;
    }

    private static async Task<string?> RecordedAddressAsync(ApiFixture api, HttpResponseMessage response)
    {
        var correlationId = response.Headers.GetValues("X-Correlation-ID").Single();
        await api.FlushSecurityRecordsAsync();
        return (await api.AuditEntriesAsync(AuditActions.AuthenticationFailed))
            .Single(entry => entry.CorrelationId == correlationId).ClientIp?.ToString();
    }

    public sealed class BehindProxyFixture(PostgresServerFixture server) : ApiFixture(server)
    {
        protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } =
            new Dictionary<string, string?> { ["ReverseProxy:KnownNetworks:0"] = "10.20.0.0/16" };
    }
}
