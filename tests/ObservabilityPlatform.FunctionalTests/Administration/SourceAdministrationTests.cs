using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.SourceSetup;

namespace ObservabilityPlatform.FunctionalTests.Administration;

/// <summary>Source administration (Workflow D, Features 6): register, keys shown once, status changes, all audited.</summary>
public sealed class SourceAdministrationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Register_ReturnsTheNewActiveSource_WithItsLocation_AndAuditsIt()
    {
        var name = UniqueName("Orders");
        var adminId = await TestUsers.IdOfAsync(api, TestPersonas.Administrator);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostJsonAsync(SourcesPath, new RegisterSourceRequest($"  {name.Replace(" ", "   ", StringComparison.Ordinal)} ", " Order service "));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var source = await response.ReadJsonAsync<SourceDetails>();
        source.Name.ShouldBe(name);
        source.Description.ShouldBe("Order service");
        source.Status.ShouldBe(SourceStatus.Active);
        source.Keys.ShouldBeEmpty();
        source.CreatedByUserId.ShouldBe(adminId);
        response.Headers.Location!.OriginalString.ShouldBe($"{SourcesPath}/{source.Id}");
        var registered = (await api.AuditEntriesAsync(AuditActions.SourceRegistered)).Single(entry => entry.TargetId == source.Id.ToString());
        registered.ActorId.ShouldBe(adminId.ToString());
        registered.TargetType.ShouldBe(AuditTargets.Source);
        registered.After!.ShouldContain(name);
    }

    [Fact]
    public async Task Register_WithAnInvalidName_Returns400_NamingTheField()
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostJsonAsync(SourcesPath, new RegisterSourceRequest("-starts with a dash", null));

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").GetProperty("name")[0].GetString()!.ShouldStartWith("The name may contain only");
    }

    [Fact]
    public async Task Register_WithANameTakenIgnoringCase_Returns409()
    {
        var name = UniqueName("Billing");
        await api.RegisterSourceAsync(name);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostJsonAsync(SourcesPath, new RegisterSourceRequest(name.ToUpperInvariant(), null));

        var problem = await response.ShouldBeProblemAsync(409, "conflict");
        problem.GetProperty("detail").GetString().ShouldBe("A source with this name already exists.");
        api.Factory.Logs.Lines.ShouldNotContain(
            line => line.StartsWith("Error Microsoft.EntityFrameworkCore", StringComparison.Ordinal), "a handled conflict is not an error (IS-033)");
    }

    [Fact]
    public async Task Get_ReturnsTheSourceAndItsKeys_WithoutAnySecret()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator);

        using var response = await admin.GetAsync($"{SourcesPath}/{source.Id}", TestContext.Current.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain(SecretOf(key));
        var details = await response.ReadJsonAsync<SourceDetails>();
        var summary = details.Keys.ShouldHaveSingleItem();
        summary.Id.ShouldBe(key.Id);
        summary.KeyId.ShouldBe(key.KeyId);
        summary.Label.ShouldBe("test key");
        summary.Status.ShouldBe(SourceKeyStatus.Active);
        summary.LastUsedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Get_AnUnknownSource_Returns404()
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator);

        using var response = await admin.GetAsync($"{SourcesPath}/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(404, "not-found");
    }

    [Fact]
    public async Task List_OrdersByNameIgnoringCase_FiltersByStatus_AndCountsUsableKeys()
    {
        var prefix = "List " + Guid.NewGuid().ToString("N")[..8];
        var charlie = await api.RegisterSourceAsync($"{prefix} charlie");
        var alpha = await api.RegisterSourceAsync($"{prefix} Alpha");
        var bravo = await api.RegisterSourceAsync($"{prefix} bravo");
        await api.CreateKeyAsync(alpha.Id);
        await api.CreateKeyAsync(alpha.Id);
        await api.ChangeSourceStatusAsync(bravo.Id, "disable");
        using var admin = api.CreateClientFor(TestPersonas.Administrator);
        var cancellationToken = TestContext.Current.CancellationToken;

        using var all = await admin.GetAsync($"{SourcesPath}?pageSize=200", cancellationToken);
        using var disabled = await admin.GetAsync($"{SourcesPath}?status=disabled&pageSize=200", cancellationToken);

        var allPage = await all.ReadJsonAsync<PagedResponse<SourceListItem>>();
        var ours = allPage.Items.Where(item => item.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        ours.Select(item => item.Id).ShouldBe([alpha.Id, bravo.Id, charlie.Id]);
        ours[0].ActiveKeyCount.ShouldBe(2);
        ours[1].Status.ShouldBe(SourceStatus.Disabled);
        allPage.Page.ShouldBe(1);
        allPage.PageSize.ShouldBe(200);
        allPage.TotalCount.ShouldBeGreaterThanOrEqualTo(3);
        var disabledPage = await disabled.ReadJsonAsync<PagedResponse<SourceListItem>>();
        disabledPage.Items.ShouldAllBe(item => item.Status == SourceStatus.Disabled);
        disabledPage.Items.ShouldContain(item => item.Id == bravo.Id);
    }

    [Theory]
    [InlineData("?page=0", "page")]
    [InlineData("?pageSize=201", "pageSize")]
    [InlineData("?page=51&pageSize=200", "page")]
    [InlineData("?status=Unknown", "status")]
    [InlineData("?status=1", "status")]
    public async Task List_WithInvalidQueryValues_Returns400_NamingTheField(string query, string field)
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator);

        using var response = await admin.GetAsync(SourcesPath + query, TestContext.Current.CancellationToken);

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task CreateKey_ShowsTheKeyOnce_StoresOnlyItsHash_AndAuditsItWithoutTheSecret()
    {
        var source = await api.RegisterSourceAsync();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(30);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostJsonAsync($"{SourcesPath}/{source.Id}/keys", new CreateSourceKeyRequest(" ci pipeline ", expiresAt));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var key = await response.ReadJsonAsync<CreatedSourceKey>();
        key.ApiKey.ShouldMatch("^obs_[A-Za-z0-9]{16}_[A-Za-z0-9]{43}$");
        key.ApiKey.ShouldStartWith($"obs_{key.KeyId}_");
        key.Label.ShouldBe("ci pipeline");
        key.ExpiresAt!.Value.ShouldBe(expiresAt, TimeSpan.FromMilliseconds(1));
        var secret = SecretOf(key);
        await using (var context = api.Database.CreateOwnerDbContext())
        {
            var stored = await context.SourceApiKeys.SingleAsync(candidate => candidate.Id == key.Id, TestContext.Current.CancellationToken);
            stored.SecretHashMatches(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ShouldBeTrue();
        }

        (await api.RowsContainingAsync(secret)).ShouldBe(0);
        var created = (await api.AuditEntriesAsync(AuditActions.SourceKeyCreated)).Single(entry => entry.TargetId == key.Id.ToString());
        created.TargetType.ShouldBe(AuditTargets.SourceKey);
        created.After!.ShouldContain(key.KeyId);
        created.After!.ShouldNotContain(secret);
    }

    [Fact]
    public async Task CreateKey_WithAnExpiryInThePast_Returns400()
    {
        var source = await api.RegisterSourceAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostJsonAsync(
            $"{SourcesPath}/{source.Id}/keys", new CreateSourceKeyRequest(null, DateTimeOffset.UtcNow.AddMinutes(-1)));

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").GetProperty("expiresAt")[0].GetString().ShouldBe("The expiry must be in the future.");
    }

    [Fact]
    public async Task CreateKey_WithoutABody_CreatesAnUnlabelledKeyWithoutExpiry()
    {
        var source = await api.RegisterSourceAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{source.Id}/keys");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var key = await response.ReadJsonAsync<CreatedSourceKey>();
        key.Label.ShouldBeNull();
        key.ExpiresAt.ShouldBeNull();
    }

    [Fact]
    public async Task CreateKey_BeyondTenUsableKeys_Returns409()
    {
        var source = await api.RegisterSourceAsync();
        for (var count = 0; count < 10; count++)
        {
            await api.CreateKeyAsync(source.Id);
        }

        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{source.Id}/keys");

        await response.ShouldBeProblemAsync(409, "conflict");
    }

    [Fact]
    public async Task RevokeKey_MarksItRevoked_OnceOnly_AndAuditsIt()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        var path = $"{SourcesPath}/{source.Id}/keys/{key.Id}/revoke";

        using var first = await admin.PostEmptyAsync(path);
        using var second = await admin.PostEmptyAsync(path);
        using var unknown = await admin.PostEmptyAsync($"{SourcesPath}/{source.Id}/keys/{Guid.NewGuid()}/revoke");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await first.ReadJsonAsync<SourceDetails>();
        var revoked = details.Keys.ShouldHaveSingleItem();
        revoked.Status.ShouldBe(SourceKeyStatus.Revoked);
        revoked.RevokedAt.ShouldNotBeNull();
        await second.ShouldBeProblemAsync(409, "conflict");
        await unknown.ShouldBeProblemAsync(404, "not-found");
        (await api.AuditEntriesAsync(AuditActions.SourceKeyRevoked)).ShouldHaveSingleItem().TargetId.ShouldBe(key.Id.ToString());
    }

    [Fact]
    public async Task StatusChanges_FollowTheLifecycle_RevokingEveryKey_AndAreAudited()
    {
        var (source, _) = await api.CreateSourceWithKeyAsync();
        await api.CreateKeyAsync(source.Id);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        var path = $"{SourcesPath}/{source.Id}";

        var disabled = await api.ChangeSourceStatusAsync(source.Id, "disable");
        using var disabledAgain = await admin.PostEmptyAsync($"{path}/disable");
        var enabled = await api.ChangeSourceStatusAsync(source.Id, "enable");
        var revoked = await api.ChangeSourceStatusAsync(source.Id, "revoke");
        using var enableRevoked = await admin.PostEmptyAsync($"{path}/enable");
        using var keyForRevoked = await admin.PostEmptyAsync($"{path}/keys");

        disabled.Status.ShouldBe(SourceStatus.Disabled);
        disabled.StatusChangedAt.ShouldNotBeNull();
        await disabledAgain.ShouldBeProblemAsync(409, "conflict");
        enabled.Status.ShouldBe(SourceStatus.Active);
        revoked.Status.ShouldBe(SourceStatus.Revoked);
        revoked.Keys.Count.ShouldBe(2);
        revoked.Keys.ShouldAllBe(key => key.Status == SourceKeyStatus.Revoked);
        await enableRevoked.ShouldBeProblemAsync(409, "conflict");
        (await keyForRevoked.ShouldBeProblemAsync(409, "conflict")).GetProperty("detail").GetString().ShouldBe("A revoked source can't get new keys.");
        var target = source.Id.ToString();
        (await api.AuditEntriesAsync(AuditActions.SourceDisabled)).ShouldContain(entry => entry.TargetId == target);
        (await api.AuditEntriesAsync(AuditActions.SourceEnabled)).ShouldContain(entry => entry.TargetId == target);
        var revokedEntry = (await api.AuditEntriesAsync(AuditActions.SourceRevoked)).Single(entry => entry.TargetId == target);
        StoredRecords.Json(revokedEntry.Before).GetProperty("status").GetString().ShouldBe("Active");
        var after = StoredRecords.Json(revokedEntry.After);
        after.GetProperty("status").GetString().ShouldBe("Revoked");
        after.GetProperty("revokedKeys").GetInt32().ShouldBe(2);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("enable")]
    [InlineData("revoke")]
    [InlineData("keys")]
    public async Task Actions_OnAnUnknownSource_Return404(string action)
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{Guid.NewGuid()}/{action}");

        await response.ShouldBeProblemAsync(404, "not-found");
    }

    private static string SecretOf(CreatedSourceKey key) => key.ApiKey[(key.ApiKey.LastIndexOf('_') + 1)..];
}
