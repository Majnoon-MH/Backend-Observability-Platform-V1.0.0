using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using ObservabilityPlatform.Api.Middleware;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Security;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Api.Security;

public sealed class SecurityRecordingTests
{
    public static TheoryData<Exception, string> TokenFailures => new()
    {
        { new SecurityTokenExpiredException(), "expired token" },
        { new SecurityTokenNotYetValidException(), "token not yet valid" },
        { new SecurityTokenInvalidAudienceException(), "wrong audience" },
        { new SecurityTokenInvalidIssuerException(), "wrong issuer" },
        { new SecurityTokenInvalidSignatureException(), "invalid signature" },
        { new SecurityTokenSignatureKeyNotFoundException(), "invalid signature" },
        { new SecurityTokenMalformedException(), "malformed token" },
        { new SecurityTokenInvalidLifetimeException(), "invalid token" },
        { new InvalidOperationException("IDX20803: Unable to obtain configuration"), "token could not be validated" },
    };

    [Theory]
    [MemberData(nameof(TokenFailures))]
    public void TokenFailures_AreRecordedWithAFixedReason_NeverTheExceptionMessage(Exception exception, string reason) =>
        PlatformJwtBearerEvents.ReasonFor(exception).ShouldBe(reason);

    [Theory]
    [InlineData(SourceAuthenticationFailure.Malformed, null, "malformed API key")]
    [InlineData(SourceAuthenticationFailure.UnknownKey, "key1", "unknown API key")]
    [InlineData(SourceAuthenticationFailure.WrongSecret, "key1", "wrong API key secret")]
    [InlineData(SourceAuthenticationFailure.KeyRevoked, "key1", "revoked API key")]
    [InlineData(SourceAuthenticationFailure.KeyExpired, "key1", "expired API key")]
    [InlineData(SourceAuthenticationFailure.SourceDisabled, "key1", "source disabled")]
    [InlineData(SourceAuthenticationFailure.SourceRevoked, "key1", "source revoked")]
    [InlineData((SourceAuthenticationFailure)99, "key1", "API key refused")]
    public void ApiKeyRefusals_AreRecordedWithTheReason_AndOnlyThePublicKeyId(SourceAuthenticationFailure failure, string? keyId, string reason)
    {
        var (recorder, aggregator) = Recorder();

        recorder.ApiKeyRejected(SourceAuthenticationResult.Failed(failure, keyId));

        var draft = aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem().Draft;
        draft.Action.ShouldBe(AuditActions.AuthenticationFailed);
        draft.Note.ShouldBe(reason);
        draft.Actor.ShouldBe(AuditActor.Unidentified(keyId));
        draft.TargetType.ShouldBeNull();
        draft.CorrelationId.ShouldBe("corr-1");
        draft.ClientIp.ShouldBe(IPAddress.Parse("192.0.2.7"));
        Should.Throw<ArgumentNullException>(() => recorder.ApiKeyRejected(null!));
    }

    [Fact]
    public void Refusals_NameTheEndpoint()
    {
        var (recorder, aggregator) = Recorder();
        var actor = AuditActor.ForUser(TestData.Operator);

        recorder.TokenRejected("expired token");
        recorder.AccessDenied(actor, "GET /api/v1/admin/sources", "missing permission sources.read");
        recorder.MfaRequired(actor, "POST /api/v1/admin/sources", "sources.manage needs a multi-factor sign-in");
        recorder.RateLimited(AuditActor.ForSource(SourceId, "orders-api"), "POST /api/v1/ingest/events");

        var drafts = aggregator.TakeCompleted(includeCurrentMinute: true).Select(entry => entry.Draft).ToList();
        drafts.Select(draft => draft.Action).ShouldBe(
            [AuditActions.AuthenticationFailed, AuditActions.AccessDenied, AuditActions.MfaRequired, AuditActions.RateLimited], ignoreOrder: true);
        var limited = drafts.Single(draft => draft.Action == AuditActions.RateLimited);
        limited.Actor.ShouldBe(AuditActor.ForSource(SourceId, "orders-api"));
        limited.TargetId.ShouldBe("POST /api/v1/ingest/events");
        limited.Outcome.ShouldBe(AuditOutcome.Denied);
        limited.Note.ShouldBe(SecurityEventRecorder.RateLimitedNote);
        var denied = drafts.Single(draft => draft.Action == AuditActions.AccessDenied);
        denied.TargetType.ShouldBe(AuditTargets.Endpoint);
        denied.TargetId.ShouldBe("GET /api/v1/admin/sources");
        denied.Actor.ShouldBe(actor);
        drafts.Single(draft => draft.Action == AuditActions.AuthenticationFailed).Actor.ShouldBe(AuditActor.Anonymous);
    }

    [Fact]
    public void TheRequestContext_ReadsTheCorrelationIdAndTheClientAddress()
    {
        var context = new DefaultHttpContext();
        context.Items[CorrelationIds.HttpContextItemKey] = "corr-9";
        context.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:198.51.100.4");
        var requestContext = new HttpRequestContext(new HttpContextAccessor { HttpContext = context });

        requestContext.CorrelationId.ShouldBe("corr-9");
        requestContext.ClientIp.ShouldBe(IPAddress.Parse("198.51.100.4"));
    }

    [Fact]
    public void OutsideARequest_TheRequestContextIsEmpty()
    {
        var requestContext = new HttpRequestContext(new HttpContextAccessor());

        requestContext.CorrelationId.ShouldBeNull();
        requestContext.ClientIp.ShouldBeNull();
        HttpRequestContext.Normalize(IPAddress.IPv6Loopback).ShouldBe(IPAddress.IPv6Loopback);
        HttpRequestContext.Normalize(null).ShouldBeNull();
    }

    private static readonly Guid SourceId = Guid.Parse("0193f4a0-0000-7000-8000-000000000005");

    private static (SecurityEventRecorder Recorder, SecurityEventAggregator Aggregator) Recorder()
    {
        var aggregator = new SecurityEventAggregator(new FakeTimeProvider(TestData.Now));
        return (new SecurityEventRecorder(aggregator, new FixedRequestContext()), aggregator);
    }

    private sealed class FixedRequestContext : IRequestContext
    {
        public string? CorrelationId => "corr-1";

        public IPAddress? ClientIp => IPAddress.Parse("192.0.2.7");
    }
}
