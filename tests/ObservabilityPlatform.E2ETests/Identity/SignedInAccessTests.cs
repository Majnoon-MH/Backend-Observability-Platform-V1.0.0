using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Identity;

/// <summary>
/// Real Keycloak tokens against the production image: people are provisioned on first sign-in with their bootstrap
/// roles, a second factor unlocks administration, and the API refuses missing, tampered and under-privileged tokens
/// with the documented problems (Features S1–S3, AC-17 and AC-18).
/// </summary>
public sealed class SignedInAccessTests(E2EEnvironment environment)
{
    private static readonly Uri MePath = new("/api/v1/me", UriKind.Relative);
    private static readonly Uri SourcesPath = new("/api/v1/admin/sources", UriKind.Relative);

    [Theory]
    [InlineData("e2e-operator", "Operator", false)]
    [InlineData("e2e-auditor", "Auditor", false)]
    [InlineData("e2e-admin", "Administrator", true)]
    [InlineData("e2e-superadmin", "SuperAdministrator", true)]
    [InlineData("e2e-admin-nootp", "Administrator", false)]
    public async Task EachDevUser_IsProvisionedWithTheirBootstrapRole_AndTheirSecondFactorIsRecognized(string username, string role, bool mfa)
    {
        using var client = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Named(username)));

        var me = await client.GetFromJsonAsync<JsonElement>(MePath, TestContext.Current.CancellationToken);

        me.GetProperty("roles").EnumerateArray().Select(value => value.GetString()).ShouldBe([role]);
        me.GetProperty("mfaAuthenticated").GetBoolean().ShouldBe(mfa);
        me.GetProperty("permissions").GetArrayLength().ShouldBeGreaterThan(0);
        me.GetProperty("displayName").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task AnAdministratorWithASecondFactor_RegistersASource_AndCreatesAKeyThatIsShownOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));

        using var registered = await client.PostAsJsonAsync(
            SourcesPath, new { name = $"E2E {Guid.NewGuid():N}", description = "Registered by the E2E tests." }, cancellationToken);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var sourceId = (await registered.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("id").GetString();
        using var created = await client.PostAsJsonAsync(
            new Uri($"{SourcesPath}/{sourceId}/keys", UriKind.Relative), new { label = "e2e" }, cancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var key = await created.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var apiKey = key.GetProperty("apiKey").GetString()!;

        apiKey.ShouldStartWith("obs_");
        var details = await client.GetStringAsync(new Uri($"{SourcesPath}/{sourceId}", UriKind.Relative), cancellationToken);
        details.ShouldContain(key.GetProperty("keyId").GetString()!);
        details.ShouldNotContain(apiKey[^20..]);
    }

    [Fact]
    public async Task AnAdministratorWithoutASecondFactor_ReadsSources_ButIsAskedForMfaToChangeThem()
    {
        using var client = environment.ApiClient(await environment.AccessTokenAsync(DevUser.AdministratorWithoutOtp));

        using var list = await client.GetAsync(SourcesPath, TestContext.Current.CancellationToken);
        using var refused = await client.PostAsJsonAsync(SourcesPath, new { name = "Never stored" }, TestContext.Current.CancellationToken);

        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeProblemAsync(refused, HttpStatusCode.Forbidden, "mfa-required");
    }

    [Fact]
    public async Task AnOperator_IsForbiddenFromAdministration()
    {
        using var client = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Operator));

        using var response = await client.GetAsync(SourcesPath, TestContext.Current.CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task WithoutAToken_TheApiChallengesForOne()
    {
        using var client = environment.ApiClient();

        using var response = await client.GetAsync(MePath, TestContext.Current.CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
    }

    [Fact]
    public async Task ATamperedToken_IsRefused()
    {
        var token = await environment.AccessTokenAsync(DevUser.Operator);
        var parts = token.Split('.');
        var claims = JwtClaims.Read(token);
        var forgedPayload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                claims.GetRawText().Replace("\"e2e-operator\"", "\"e2e-superadmin\"", StringComparison.Ordinal)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        using var client = environment.ApiClient($"{parts[0]}.{forgedPayload}.{parts[2]}");

        using var response = await client.GetAsync(MePath, TestContext.Current.CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("code").GetString().ShouldBe(code);
    }
}
