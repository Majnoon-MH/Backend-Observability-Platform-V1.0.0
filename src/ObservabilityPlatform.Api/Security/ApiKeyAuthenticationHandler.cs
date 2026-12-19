using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Application.Identity.SourceKeys;

namespace ObservabilityPlatform.Api.Security;

public static class ApiKeyDefaults
{
    public const string AuthenticationScheme = "ApiKey";

    /// <summary>The header value starts with this, followed by <c>obs_&lt;keyId&gt;_&lt;secret&gt;</c>.</summary>
    public const string AuthorizationPrefix = "ApiKey ";

    public const string FailureMessage = "The API key was not accepted.";
}

/// <summary>
/// Authenticates reporting applications (D-012): <c>Authorization: ApiKey obs_&lt;keyId&gt;_&lt;secret&gt;</c>. Every failure
/// gets the same <c>401</c> and <c>WWW-Authenticate: ApiKey</c>; only the security record says why. A request without
/// an API key is not this scheme's business (no result), and people's tokens are never accepted here.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    SourceAuthenticator authenticator,
    SecurityEventRecorder securityEvents) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var values = Request.Headers.Authorization;
        var apiKeyValues = values.Where(IsApiKeyValue).ToList();
        if (apiKeyValues.Count == 0)
        {
            return AuthenticateResult.NoResult();
        }

        // Several Authorization values are ambiguous: refuse rather than pick one.
        var presented = values.Count == 1 ? apiKeyValues[0]![ApiKeyDefaults.AuthorizationPrefix.Length..].Trim() : null;
        var result = await authenticator.AuthenticateAsync(presented, Context.RequestAborted);
        if (result.Source is not { } source)
        {
            securityEvents.ApiKeyRejected(result);
            return AuthenticateResult.Fail(ApiKeyDefaults.FailureMessage);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(PlatformClaimTypes.SourceId, source.SourceId.ToString()),
                new Claim(PlatformClaimTypes.SourceName, source.SourceName),
                new Claim(PlatformClaimTypes.ApiKeyId, source.PublicKeyId),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = ApiKeyDefaults.AuthenticationScheme;
        return Task.CompletedTask;
    }

    private static bool IsApiKeyValue(string? value) =>
        value is not null && value.StartsWith(ApiKeyDefaults.AuthorizationPrefix, StringComparison.OrdinalIgnoreCase);
}
