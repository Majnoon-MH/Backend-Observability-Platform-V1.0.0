using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ObservabilityPlatform.Api.Security;

/// <summary>
/// Signs the person in as soon as their token is valid (provisioning them on first sight, ARCHITECTURE section 9.1),
/// and records rejected tokens. Resolved per request, so it can use the request's services.
/// </summary>
public sealed class PlatformJwtBearerEvents(
    CurrentUser currentUser,
    SecurityEventRecorder securityEvents,
    IOptions<AuthenticationSettings> settings) : JwtBearerEvents
{
    public const string InvalidIdentityMessage = "The token does not identify a person.";

    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var identity = context.Principal is { } principal ? PlatformClaimTypes.ReadIdentity(principal, settings.Value.Mfa) : null;
        if (identity is null || !await currentUser.SignInAsync(identity, context.HttpContext.RequestAborted))
        {
            securityEvents.TokenRejected("token without a valid subject");
            context.Fail(InvalidIdentityMessage);
        }
    }

    public override Task AuthenticationFailed(AuthenticationFailedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        securityEvents.TokenRejected(ReasonFor(context.Exception));
        return Task.CompletedTask;
    }

    /// <summary>A fixed phrase per failure kind. Exception messages may quote the token, so they are never recorded.</summary>
    public static string ReasonFor(Exception exception) => exception switch
    {
        SecurityTokenExpiredException => "expired token",
        SecurityTokenNotYetValidException => "token not yet valid",
        SecurityTokenInvalidAudienceException => "wrong audience",
        SecurityTokenInvalidIssuerException => "wrong issuer",
        SecurityTokenInvalidSignatureException => "invalid signature",
        SecurityTokenMalformedException => "malformed token",
        SecurityTokenException => "invalid token",
        _ => "token could not be validated",
    };
}
