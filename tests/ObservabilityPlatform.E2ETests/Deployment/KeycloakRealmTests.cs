using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Deployment;

/// <summary>
/// The dev realm import (properties/docker/keycloak) works: test users sign in and receive short-lived tokens for the
/// API audience, with their fixed subject, and the <c>amr</c> claim says whether a second factor was used. Members of
/// <c>platform-admins</c> cannot sign in without their one-time code.
/// </summary>
/// <remarks>
/// The realm locks a user for a minute after two failed sign-ins within a second (brute-force protection), so each
/// test that fails on purpose uses a different user, and only once.
/// </remarks>
public sealed class KeycloakRealmTests(E2EEnvironment environment)
{
    public static TheoryData<string> DevUsers => [.. DevUser.All.Select(user => user.Username)];

    [Fact]
    public async Task Discovery_PublishesTheRealmIssuer()
    {
        using var client = KeycloakClient();

        var discovery = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/realms/{KeycloakTokens.Realm}/.well-known/openid-configuration", UriKind.Relative), TestContext.Current.CancellationToken);

        discovery.GetProperty("issuer").GetString().ShouldEndWith($"/realms/{KeycloakTokens.Realm}");
        discovery.GetProperty("code_challenge_methods_supported").EnumerateArray()
            .Select(method => method.GetString()).ShouldContain("S256");
    }

    [Theory]
    [MemberData(nameof(DevUsers))]
    public async Task DevUser_GetsAShortLivedTokenForTheApiAudience_SayingHowTheySignedIn(string username)
    {
        var user = DevUser.Named(username);

        var claims = JwtClaims.Read(await environment.AccessTokenAsync(user));

        JwtClaims.Audiences(claims).ShouldContain("observability-api");
        claims.GetProperty("iss").GetString().ShouldEndWith($"/realms/{KeycloakTokens.Realm}");
        claims.GetProperty("azp").GetString().ShouldBe(KeycloakTokens.TestClient);
        claims.GetProperty("sub").GetString().ShouldBe(user.Subject);
        claims.GetProperty("preferred_username").GetString().ShouldBe(username);
        (claims.GetProperty("exp").GetInt64() - claims.GetProperty("iat").GetInt64()).ShouldBe(300);
        var methods = claims.GetProperty("amr").EnumerateArray().Select(method => method.GetString()).ToList();
        methods.ShouldBe(user.OtpSecret is null ? ["pwd"] : ["pwd", "otp"], ignoreOrder: true);
    }

    [Fact]
    public async Task APlatformAdmin_WithoutTheOneTimeCode_IsRefused()
    {
        var admin = DevUser.Administrator;

        using var response = await KeycloakTokens.RequestAsync(
            KeycloakAddress(), KeycloakTokens.TestClient, admin.Username, admin.Password, oneTimeCode: null, TestContext.Current.CancellationToken);

        await ShouldBeInvalidGrantAsync(response);
    }

    [Fact]
    public async Task APlatformAdmin_WithAWrongOneTimeCode_IsRefused()
    {
        var superAdministrator = DevUser.SuperAdministrator;
        var code = Totp.Code(superAdministrator.OtpSecret!, DateTimeOffset.UtcNow);
        var wrong = code == "000000" ? "111111" : "000000";

        using var response = await KeycloakTokens.RequestAsync(
            KeycloakAddress(), KeycloakTokens.TestClient, superAdministrator.Username, superAdministrator.Password, wrong, TestContext.Current.CancellationToken);

        await ShouldBeInvalidGrantAsync(response);
    }

    [Fact]
    public async Task FrontEndClient_RefusesThePasswordGrant()
    {
        var operatorUser = DevUser.Operator;

        using var response = await KeycloakTokens.RequestAsync(
            KeycloakAddress(), KeycloakTokens.WebClient, operatorUser.Username, operatorUser.Password, oneTimeCode: null, TestContext.Current.CancellationToken);

        response.IsSuccessStatusCode.ShouldBeFalse();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("error").GetString().ShouldBe("unauthorized_client");
    }

    [Fact]
    public async Task UnknownUser_IsRefused()
    {
        using var response = await KeycloakTokens.RequestAsync(
            KeycloakAddress(), KeycloakTokens.TestClient, "e2e-nobody", "wrong-password", oneTimeCode: null, TestContext.Current.CancellationToken);

        // RFC 6749 section 5.2: invalid_grant is a 400 (older Keycloak versions answered 401; IS-006).
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ShouldBeInvalidGrantAsync(response);
    }

    private static async Task ShouldBeInvalidGrantAsync(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeFalse();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("error").GetString().ShouldBe("invalid_grant");
        body.TryGetProperty("access_token", out _).ShouldBeFalse();
    }

    private Uri KeycloakAddress()
    {
        Assert.SkipWhen(environment.KeycloakBaseAddress is null, "E2E_BASE_URL is set without E2E_KEYCLOAK_URL.");
        return environment.KeycloakBaseAddress!;
    }

    private HttpClient KeycloakClient() => new() { BaseAddress = KeycloakAddress() };
}
