using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using ObservabilityPlatform.Api.Middleware;

namespace ObservabilityPlatform.UnitTests.Api.Middleware;

/// <summary>The header echo is covered end to end in the functional tests; these cover the request side.</summary>
public sealed class CorrelationIdMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_WithoutActivity_StoresTheIdAndCallsNext()
    {
        Activity.Current = null;
        var context = ContextWithHeader("client-123");
        var nextCalled = false;
        var middleware = new CorrelationIdMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<CorrelationIdMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        nextCalled.ShouldBeTrue();
        CorrelationIds.TryGet(context, out var id).ShouldBeTrue();
        id.ShouldBe("client-123");
    }

    [Fact]
    public async Task InvokeAsync_WithActivity_TagsTheTrace()
    {
        using var activity = new Activity("request").Start();
        var context = ContextWithHeader("client-123");
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, NullLogger<CorrelationIdMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        activity.GetTagItem("correlation.id").ShouldBe("client-123");
    }

    private static DefaultHttpContext ContextWithHeader(string correlationId)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIds.HeaderName] = correlationId;
        return context;
    }
}
