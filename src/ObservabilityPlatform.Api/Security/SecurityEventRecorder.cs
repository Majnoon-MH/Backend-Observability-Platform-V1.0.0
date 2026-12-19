using System.Net;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Security;
using ObservabilityPlatform.Api.Middleware;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Api.Security;

/// <summary>
/// Records refused requests for the security log (ARCHITECTURE section 9.6). Notes are fixed phrases: never a token,
/// key, secret, exception message or payload. The aggregator turns floods into counted rows.
/// </summary>
public sealed class SecurityEventRecorder(SecurityEventAggregator aggregator, IRequestContext requestContext)
{
    public const string RateLimitedNote = "rate limit exceeded";

    public void TokenRejected(string reason) => Record(AuditActions.AuthenticationFailed, AuditActor.Anonymous, reason);

    public void ApiKeyRejected(SourceAuthenticationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var reason = result.Failure switch
        {
            SourceAuthenticationFailure.Malformed => "malformed API key",
            SourceAuthenticationFailure.UnknownKey => "unknown API key",
            SourceAuthenticationFailure.WrongSecret => "wrong API key secret",
            SourceAuthenticationFailure.KeyRevoked => "revoked API key",
            SourceAuthenticationFailure.KeyExpired => "expired API key",
            SourceAuthenticationFailure.SourceDisabled => "source disabled",
            SourceAuthenticationFailure.SourceRevoked => "source revoked",
            _ => "API key refused",
        };
        Record(AuditActions.AuthenticationFailed, AuditActor.Unidentified(result.PresentedKeyId), reason);
    }

    public void AccessDenied(AuditActor actor, string endpoint, string reason) =>
        Record(AuditActions.AccessDenied, actor, reason, endpoint);

    public void MfaRequired(AuditActor actor, string endpoint, string reason) =>
        Record(AuditActions.MfaRequired, actor, reason, endpoint);

    public void RateLimited(AuditActor actor, string endpoint) =>
        Record(AuditActions.RateLimited, actor, RateLimitedNote, endpoint);

    private void Record(string action, AuditActor actor, string note, string? endpoint = null) =>
        aggregator.Record(new SecurityEvent
        {
            Action = action,
            Actor = actor,
            TargetType = endpoint is null ? null : AuditTargets.Endpoint,
            TargetId = endpoint,
            Note = note,
            ClientIp = requestContext.ClientIp,
            CorrelationId = requestContext.CorrelationId,
        });
}

/// <summary>The current HTTP request's correlation ID and client address, for audit and security records.</summary>
public sealed class HttpRequestContext(IHttpContextAccessor accessor) : IRequestContext
{
    public string? CorrelationId =>
        accessor.HttpContext is { } context && CorrelationIds.TryGet(context, out var correlationId) ? correlationId : null;

    public IPAddress? ClientIp => Normalize(accessor.HttpContext?.Connection.RemoteIpAddress);

    /// <summary>IPv4 clients reached over a dual-stack socket are recorded as plain IPv4.</summary>
    public static IPAddress? Normalize(IPAddress? address) =>
        address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}
