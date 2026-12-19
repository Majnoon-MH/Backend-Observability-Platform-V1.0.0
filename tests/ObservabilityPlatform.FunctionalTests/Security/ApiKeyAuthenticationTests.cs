using System.Net;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.SourceSetup;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>
/// The API-key scheme (D-012, ARCHITECTURE section 9.1) on a test endpoint behind the ingestion policy: the source comes
/// only from the key, and every refusal looks the same to the caller.
/// </summary>
public sealed class ApiKeyAuthenticationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task AValidKey_AuthenticatesAsItsSource()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var identity = await response.ReadJsonAsync<SourceIdentity>();
        identity.SourceId.ShouldBe(source.Id.ToString());
        identity.SourceName.ShouldBe(source.Name);
        identity.ApiKeyId.ShouldBe(key.KeyId);
        identity.AuthenticationType.ShouldBe("ApiKey");
    }

    [Fact]
    public async Task TheSchemeName_IsCaseInsensitive()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "apikey " + key.ApiKey).ShouldBeTrue();

        using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EveryRefusal_GetsTheSame401_AndApiKeyChallenge()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, valid) = await api.CreateSourceWithKeyAsync();
        var (revokedKeySource, revokedKey) = await api.CreateSourceWithKeyAsync();
        await RevokeKeyAsync(revokedKeySource.Id, revokedKey.Id);
        var (disabledSource, disabledSourceKey) = await api.CreateSourceWithKeyAsync();
        await api.ChangeSourceStatusAsync(disabledSource.Id, "disable");
        var (revokedSource, revokedSourceKey) = await api.CreateSourceWithKeyAsync();
        await api.ChangeSourceStatusAsync(revokedSource.Id, "revoke");
        var expiredKey = await AddExpiredKeyAsync((await api.RegisterSourceAsync()).Id);
        string[] refused =
        [
            valid.ApiKey[..^1] + (valid.ApiKey[^1] == 'a' ? "b" : "a"),
            $"obs_{ApiKeyFormat.Generate().KeyId}_{valid.ApiKey[(valid.ApiKey.LastIndexOf('_') + 1)..]}",
            "obs_not-a-valid-key",
            "obs__",
            revokedKey.ApiKey,
            disabledSourceKey.ApiKey,
            revokedSourceKey.ApiKey,
            expiredKey,
        ];

        var bodies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var apiKey in refused)
        {
            using var client = api.CreateClientWithApiKey(apiKey);
            using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
            response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey", apiKey);
            bodies.Add(StoredRecords.WithoutRequestIds(await response.ShouldBeProblemAsync(401, "unauthorized")));
        }

        bodies.Count.ShouldBe(1);
    }

    [Fact]
    public async Task NoKey_Gets401_WithAnApiKeyChallenge()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey");
    }

    [Fact]
    public async Task APersonsToken_IsNeverAcceptedForSources()
    {
        using var client = api.CreateClientFor(TestPersonas.SuperAdministrator, mfa: true);

        using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey");
    }

    [Fact]
    public async Task TwoAuthorizationValues_AreRefused()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "ApiKey " + key.ApiKey).ShouldBeTrue();

        using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(401, "unauthorized");
    }

    [Fact]
    public async Task ARevokedKey_IsRefusedFromTheNextRequestOn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var before = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
        await RevokeKeyAsync(source.Id, key.Id);
        using var after = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);

        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        after.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SuccessfulUse_IsWrittenAsTheKeysLastUse()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        using var used = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
        var usedAround = DateTimeOffset.UtcNow;

        await api.FlushSecurityRecordsAsync();

        using var admin = api.CreateClientFor(TestPersonas.Administrator);
        using var response = await admin.GetAsync($"{SourcesPath}/{source.Id}", cancellationToken);
        var details = await response.ReadJsonAsync<SourceDetails>();
        details.Keys.ShouldHaveSingleItem().LastUsedAt!.Value.ShouldBe(usedAround, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Refusals_AreRecordedPerReason_WithThePublicKeyIdOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (source, key) = await api.CreateSourceWithKeyAsync();
        var wrongSecret = ApiKeyFormat.Generate().FullKey.Split('_')[2];
        using (var client = api.CreateClientWithApiKey($"obs_{key.KeyId}_{wrongSecret}"))
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
            }
        }

        await api.ChangeSourceStatusAsync(source.Id, "disable");
        using (var client = api.CreateClientWithApiKey(key.ApiKey))
        {
            using var response = await client.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
        }

        await api.FlushSecurityRecordsAsync();

        var failures = (await api.AuditEntriesAsync(AuditActions.AuthenticationFailed)).Where(entry => entry.ActorId == key.KeyId).ToList();
        failures.Where(entry => entry.Note == "wrong API key secret").Sum(entry => entry.OccurrenceCount).ShouldBe(3);
        failures.Where(entry => entry.Note == "source disabled").Sum(entry => entry.OccurrenceCount).ShouldBe(1);
        failures.ShouldAllBe(entry => entry.ActorType == ActorType.Anonymous && entry.Outcome == AuditOutcome.Failure);
        (await api.RowsContainingAsync(wrongSecret)).ShouldBe(0);
    }

    private async Task RevokeKeyAsync(Guid sourceId, Guid keyId)
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{sourceId}/keys/{keyId}/revoke");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>A key that expired an hour ago (the API only creates keys that expire in the future).</summary>
    private async Task<string> AddExpiredKeyAsync(Guid sourceId)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var generated = ApiKeyFormat.Generate();
        var now = DateTimeOffset.UtcNow;
        await using var context = api.Database.CreateApplicationDbContext();
        var source = await context.Sources.Include(candidate => candidate.Keys).SingleAsync(candidate => candidate.Id == sourceId, cancellationToken);
        source.AddKey(Guid.CreateVersion7(), generated.KeyId, generated.SecretHash, "expired", now.AddHours(-1), Guid.CreateVersion7(), now.AddHours(-2))
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(cancellationToken);
        return generated.FullKey;
    }
}
