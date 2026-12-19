using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace ObservabilityPlatform.Testing.Identity;

/// <summary>
/// Stands in for Keycloak in process (TESTING.md section 2): signs RS256 access tokens that the API validates exactly
/// like real ones (issuer, audience, signature, lifetime). The E2E tier uses the real Keycloak instead.
/// </summary>
public static class TestTokenIssuer
{
    public const string Issuer = "https://identity.test/realms/observability";
    public const string Audience = "observability-api";

    /// <summary>The <c>amr</c> of a password-only sign-in, and of a sign-in with a second factor (as Keycloak issues them).</summary>
    public static readonly IReadOnlyList<string> PasswordOnly = ["pwd"];
    public static readonly IReadOnlyList<string> WithSecondFactor = ["pwd", "otp"];

    public static SecurityKey SigningKey { get; } = CreateKey();

    /// <summary>A key with the same key ID that the API does not trust, for signature tests.</summary>
    public static SecurityKey UntrustedKey { get; } = CreateKey();

    /// <summary>The discovery document the API is given instead of fetching one.</summary>
    public static OpenIdConnectConfiguration Configuration { get; } = CreateConfiguration();

    public static string CreateToken(TestToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var issuedAt = token.IssuedAt ?? DateTimeOffset.UtcNow;
        var claims = new Dictionary<string, object>(StringComparer.Ordinal) { ["typ"] = "Bearer" };
        AddIfPresent(claims, "sub", token.Subject);
        AddIfPresent(claims, "name", token.Name);
        AddIfPresent(claims, "email", token.Email);
        AddIfPresent(claims, "acr", token.AuthenticationContext);
        if (token.AuthenticationMethods.Count > 0)
        {
            claims["amr"] = token.AuthenticationMethods.ToArray();
        }

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = token.Issuer,
            Audience = token.Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = (token.NotBefore ?? issuedAt).UtcDateTime,
            Expires = (token.ExpiresAt ?? issuedAt.AddMinutes(5)).UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(token.SigningKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    public static string CreateToken(TestPersona persona, bool mfa = false)
    {
        ArgumentNullException.ThrowIfNull(persona);
        return CreateToken(new TestToken
        {
            Subject = persona.Subject,
            Name = persona.DisplayName,
            Email = persona.Email,
            AuthenticationMethods = mfa ? WithSecondFactor : PasswordOnly,
        });
    }

    private static void AddIfPresent(Dictionary<string, object> claims, string name, string? value)
    {
        if (value is not null)
        {
            claims[name] = value;
        }
    }

    private static RsaSecurityKey CreateKey() => new(RSA.Create(2048)) { KeyId = "functional-tests" };

    private static OpenIdConnectConfiguration CreateConfiguration()
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
        configuration.SigningKeys.Add(SigningKey);
        return configuration;
    }
}

/// <summary>What to put in a test token. The defaults make a valid five-minute token for the API.</summary>
public sealed record TestToken
{
    public string? Subject { get; init; }

    public string? Name { get; init; }

    public string? Email { get; init; }

    public IReadOnlyList<string> AuthenticationMethods { get; init; } = TestTokenIssuer.PasswordOnly;

    public string? AuthenticationContext { get; init; }

    public string Issuer { get; init; } = TestTokenIssuer.Issuer;

    public string Audience { get; init; } = TestTokenIssuer.Audience;

    public DateTimeOffset? IssuedAt { get; init; }

    public DateTimeOffset? NotBefore { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public SecurityKey? SigningKey { get; init; }
}
