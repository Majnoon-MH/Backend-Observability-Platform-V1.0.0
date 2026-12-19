using System.Security.Claims;
using ObservabilityPlatform.Application.Identity;

namespace ObservabilityPlatform.Api.Security;

/// <summary>Claim names. Token claims keep their JWT names (<c>MapInboundClaims = false</c>).</summary>
public static class PlatformClaimTypes
{
    public const string Issuer = "iss";
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string PreferredUsername = "preferred_username";
    public const string AuthenticationMethods = "amr";
    public const string AuthenticationContext = "acr";

    /// <summary>Set by the API-key scheme: the source the key belongs to. Events take their source only from here.</summary>
    public const string SourceId = "source_id";
    public const string SourceName = "source_name";

    /// <summary>The public key ID of the API key (never the secret).</summary>
    public const string ApiKeyId = "api_key_id";

    /// <summary>The identity a validated token describes, or null when it lacks an issuer or subject.</summary>
    public static SignInIdentity? ReadIdentity(ClaimsPrincipal principal, MfaSettings mfa)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(mfa);
        var issuer = principal.FindFirst(Issuer)?.Value;
        var subject = principal.FindFirst(Subject)?.Value;
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var displayName = principal.FindFirst(Name)?.Value ?? principal.FindFirst(PreferredUsername)?.Value;
        return new SignInIdentity(issuer, subject, principal.FindFirst(Email)?.Value, displayName, mfa.IsSatisfiedBy(principal));
    }
}
