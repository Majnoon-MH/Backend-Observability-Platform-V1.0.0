namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>Token requests to the dev realm with the test client's direct grant (the web client refuses it).</summary>
internal static class KeycloakTokens
{
    public const string Realm = "observability";
    public const string TestClient = "observability-e2e";
    public const string WebClient = "observability-web";

    public static Uri TokenPath { get; } = new($"/realms/{Realm}/protocol/openid-connect/token", UriKind.Relative);

    public static async Task<HttpResponseMessage> RequestAsync(
        Uri keycloak, string clientId, string username, string password, string? oneTimeCode, CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "password",
            ["client_id"] = clientId,
            ["username"] = username,
            ["password"] = password,
            ["scope"] = "openid",
        };
        if (oneTimeCode is not null)
        {
            form["totp"] = oneTimeCode;
        }

        using var client = new HttpClient(new ConnectionResetRetryHandler()) { BaseAddress = keycloak };
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(TokenPath, content, cancellationToken);
    }
}
