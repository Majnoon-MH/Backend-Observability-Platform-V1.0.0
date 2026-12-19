using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.SourceSetup;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>Refusals become counted security records (ARCHITECTURE section 9.6); secrets and tokens never get stored or logged.</summary>
public sealed class SecurityRecordTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task MissingMfa_IsRecordedWithThePersonAndTheEndpoint()
    {
        var adminId = await TestUsers.IdOfAsync(api, TestPersonas.Administrator);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: false);
        using var response = await admin.PostJsonAsync(SourcesPath, new { name = UniqueName() });
        await response.ShouldBeProblemAsync(403, "mfa-required");

        await api.FlushSecurityRecordsAsync();

        var recorded = (await api.AuditEntriesAsync(AuditActions.MfaRequired)).Single(entry => entry.ActorId == adminId.ToString());
        recorded.ActorType.ShouldBe(ActorType.User);
        recorded.ActorDisplay.ShouldBe(TestPersonas.Administrator.DisplayName);
        recorded.Outcome.ShouldBe(AuditOutcome.Denied);
        recorded.Category.ShouldBe(AuditCategory.Security);
        recorded.TargetType.ShouldBe(AuditTargets.Endpoint);
        recorded.TargetId.ShouldBe("POST /api/v1/admin/sources");
        recorded.Note.ShouldBe("sources.manage needs a multi-factor sign-in");
        recorded.CorrelationId.ShouldBe(response.Headers.GetValues("X-Correlation-ID").Single());
    }

    [Fact]
    public async Task MissingPermission_IsRecordedAsAccessDenied_AndRepeatsAreCounted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var auditorId = await TestUsers.IdOfAsync(api, TestPersonas.Auditor);
        using var auditor = api.CreateClientFor(TestPersonas.Auditor, mfa: true);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var response = await auditor.GetAsync($"{SourcesPath}/{Guid.NewGuid()}", cancellationToken);
            await response.ShouldBeProblemAsync(403, "forbidden");
        }

        await api.FlushSecurityRecordsAsync();

        var recorded = (await api.AuditEntriesAsync(AuditActions.AccessDenied)).Where(entry => entry.ActorId == auditorId.ToString()).ToList();
        recorded.Count.ShouldBeInRange(1, 2, "one row per minute and group");
        recorded.Sum(entry => entry.OccurrenceCount).ShouldBe(4);
        recorded.ShouldAllBe(entry => entry.TargetId == "GET /api/v1/admin/sources/{id:guid}" && entry.Note == "missing permission sources.read");
    }

    [Fact]
    public async Task ADisabledAccount_IsRecordedAsAccessDenied()
    {
        await TestUsers.DisableAsync(api, TestPersonas.DisabledAdministrator);
        using var client = api.CreateClientFor(TestPersonas.DisabledAdministrator, mfa: true);
        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        await api.FlushSecurityRecordsAsync();

        (await api.AuditEntriesAsync(AuditActions.AccessDenied)).ShouldContain(entry =>
            entry.ActorDisplay == TestPersonas.DisabledAdministrator.DisplayName
            && entry.Note == "account disabled"
            && entry.TargetId == "GET /api/v1/me");
    }

    [Fact]
    public async Task KeysSecretsAndTokens_AreNeverStoredOrLogged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (source, key) = await api.CreateSourceWithKeyAsync();
        var secret = key.ApiKey[(key.ApiKey.LastIndexOf('_') + 1)..];
        var wrongSecret = ApiKeyFormat.Generate().FullKey.Split('_')[2];
        var adminToken = TestTokenIssuer.CreateToken(TestPersonas.Administrator, mfa: true);
        using (var accepted = api.CreateClientWithApiKey(key.ApiKey))
        using (var refused = api.CreateClientWithApiKey($"obs_{key.KeyId}_{wrongSecret}"))
        using (var admin = api.Factory.CreateClientWithToken(adminToken))
        {
            using var ok = await accepted.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
            using var unauthorized = await refused.GetAsync(FunctionalApiFactory.SourceIdentityPath, cancellationToken);
            using var details = await admin.GetAsync($"{SourcesPath}/{source.Id}", cancellationToken);
            (await details.Content.ReadAsStringAsync(cancellationToken)).ShouldNotContain(secret);
        }

        await api.FlushSecurityRecordsAsync();

        foreach (var canary in new[] { key.ApiKey, secret, wrongSecret, adminToken })
        {
            (await api.RowsContainingAsync(canary)).ShouldBe(0);
            api.Factory.Logs.Lines.ShouldNotContain(line => line.Contains(canary, StringComparison.Ordinal));
        }

        api.Factory.Logs.Lines.ShouldNotBeEmpty("the canary check needs the logs to be captured");
    }
}
