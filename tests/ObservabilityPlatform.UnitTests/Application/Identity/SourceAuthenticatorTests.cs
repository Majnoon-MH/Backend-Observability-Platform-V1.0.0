using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class SourceAuthenticatorTests
{
    private const string Secret = "Secret123";

    private readonly FakeCredentialStore _store = new();
    private readonly ApiKeyUsageTracker _usage = new();
    private readonly FakeTimeProvider _time = new(TestData.Now.AddHours(1));
    private readonly SourceAuthenticator _authenticator;

    public SourceAuthenticatorTests() => _authenticator = new SourceAuthenticator(_store, _usage, _time);

    [Fact]
    public async Task AValidKey_OfAnActiveSource_Authenticates_AndItsUseIsRecorded()
    {
        var (source, key) = Store("good1");

        var result = await AuthenticateAsync($"obs_good1_{Secret}");

        result.Source.ShouldNotBeNull();
        result.Failure.ShouldBeNull();
        result.PresentedKeyId.ShouldBe("good1");
        result.Source.ShouldBe(new AuthenticatedSource(source.Id, source.Name, key.Id, "good1"));
        _usage.TakePending().ShouldBe([new KeyValuePair<Guid, DateTimeOffset>(key.Id, _time.GetUtcNow())]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("obs_bad")]
    [InlineData("Bearer abc")]
    public async Task AMalformedKey_IsRefused_WithoutALookup(string? presented)
    {
        var result = await AuthenticateAsync(presented);

        result.Source.ShouldBeNull();
        result.Failure.ShouldBe(SourceAuthenticationFailure.Malformed);
        result.PresentedKeyId.ShouldBeNull();
        _store.Lookups.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnUnknownKey_IsRefused_NamingThePresentedKeyId()
    {
        var result = await AuthenticateAsync($"obs_nobody_{Secret}");

        result.Failure.ShouldBe(SourceAuthenticationFailure.UnknownKey);
        result.PresentedKeyId.ShouldBe("nobody");
        result.Source.ShouldBeNull();
    }

    [Fact]
    public async Task AWrongSecret_IsRefused_BeforeAnyStatusIsRevealed()
    {
        var (source, _) = Store("revoked1");
        source.Revoke(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();

        var result = await AuthenticateAsync("obs_revoked1_WrongSecret");

        result.Failure.ShouldBe(SourceAuthenticationFailure.WrongSecret);
    }

    [Fact]
    public async Task ARevokedKey_IsRefused()
    {
        var (source, key) = Store("rk1");
        source.RevokeKey(key.Id, TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();

        (await AuthenticateAsync($"obs_rk1_{Secret}")).Failure.ShouldBe(SourceAuthenticationFailure.KeyRevoked);
    }

    [Fact]
    public async Task AnExpiredKey_IsRefused_FromItsExpiryOn()
    {
        Store("exp1", expiresAt: TestData.Now.AddHours(1));

        (await AuthenticateAsync($"obs_exp1_{Secret}")).Failure.ShouldBe(SourceAuthenticationFailure.KeyExpired);
    }

    [Theory]
    [InlineData(SourceStatus.Disabled, SourceAuthenticationFailure.SourceDisabled)]
    [InlineData(SourceStatus.Revoked, SourceAuthenticationFailure.SourceRevoked)]
    public async Task AKeyOfAStoppedSource_IsRefused(SourceStatus status, SourceAuthenticationFailure expected)
    {
        var (source, key) = Store("stopped1");
        _store.Credentials["stopped1"] = new SourceCredential(key, source.Name, status);

        (await AuthenticateAsync($"obs_stopped1_{Secret}")).Failure.ShouldBe(expected);
        _usage.TakePending().ShouldBeEmpty();
    }

    private Task<SourceAuthenticationResult> AuthenticateAsync(string? presented) =>
        _authenticator.AuthenticateAsync(presented, TestContext.Current.CancellationToken);

    private (Source Source, SourceApiKey Key) Store(string keyId, DateTimeOffset? expiresAt = null)
    {
        var source = TestData.Source(name: "Source " + keyId);
        var key = TestData.AddKey(source, keyId, Secret, expiresAt);
        _store.Credentials[keyId] = new SourceCredential(key, source.Name, source.Status);
        return (source, key);
    }
}
