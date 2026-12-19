using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Deployment;

/// <summary>
/// The dev realm import (properties/docker/keycloak) works: test users can sign in and receive short-lived tokens
/// for the API audience. Real API sign-in, MFA and roles arrive in Step 3.
/// </summary>
public sealed class KeycloakRealmTests(E2EEnvironment environment)
{
    private const string Realm = "observability";
    private const string TestClient = "observability-e2e";
    private const string WebClient = "observability-web";

    public static TheoryData<string, string> DevUsers => new()
    {
        { "e2e-operator", "Dev-Operator-2026!" },
        { "e2e-auditor", "Dev-Auditor-2026!" },
        { "e2e-admin", "Dev-Admin-2026!" },
        { "e2e-superadmin", "Dev-SuperAdmin-2026!" },
    };

    [Fact]
    public async Task Discovery_PublishesTheRealmIssuer()
    {
        using var client = KeycloakClient();

        var discovery = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/realms/{Realm}/.well-known/openid-configuration", UriKind.Relative), TestContext.Current.CancellationToken);

        discovery.GetProperty("issuer").GetString().ShouldEndWith($"/realms/{Realm}");
        discovery.GetProperty("code_challenge_methods_supported").EnumerateArray()
            .Select(method => method.GetString()).ShouldContain("S256");
    }

    [Theory]
    [MemberData(nameof(DevUsers))]
    public async Task DevUser_GetsAShortLivedTokenForTheApiAudience(string username, string password)
    {
        using var client = KeycloakClient();

        using var response = await RequestTokenAsync(client, TestClient, username, password);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var claims = JwtClaims.Read(body.GetProperty("access_token").GetString()!);

        JwtClaims.Audiences(claims).ShouldContain("observability-api");
        claims.GetProperty("iss").GetString().ShouldEndWith($"/realms/{Realm}");
        claims.GetProperty("azp").GetString().ShouldBe(TestClient);
        claims.GetProperty("preferred_username").GetString().ShouldBe(username);
        (claims.GetProperty("exp").GetInt64() - claims.GetProperty("iat").GetInt64()).ShouldBe(300);
    }

    [Fact]
    public async Task FrontEndClient_RefusesThePasswordGrant()
    {
        using var client = KeycloakClient();

        using var response = await RequestTokenAsync(client, WebClient, "e2e-operator", "Dev-Operator-2026!");

        response.IsSuccessStatusCode.ShouldBeFalse();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("error").GetString().ShouldBe("unauthorized_client");
    }

    [Fact]
    public async Task UnknownUser_IsRefused()
    {
        using var client = KeycloakClient();

        using var response = await RequestTokenAsync(client, TestClient, "e2e-nobody", "wrong-password");

        // RFC 6749 section 5.2: invalid_grant is a 400 (older Keycloak versions answered 401; IS-006).
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("error").GetString().ShouldBe("invalid_grant");
    }

    private HttpClient KeycloakClient()
    {
        Assert.SkipWhen(environment.KeycloakBaseAddress is null, "E2E_BASE_URL is set without E2E_KEYCLOAK_URL.");
        return new HttpClient { BaseAddress = environment.KeycloakBaseAddress };
    }

    private static Task<HttpResponseMessage> RequestTokenAsync(HttpClient client, string clientId, string username, string password) =>
        client.PostAsync(
            new Uri($"/realms/{Realm}/protocol/openid-connect/token", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = clientId,
                ["username"] = username,
                ["password"] = password,
                ["scope"] = "openid",
            }),
            TestContext.Current.CancellationToken);
}
