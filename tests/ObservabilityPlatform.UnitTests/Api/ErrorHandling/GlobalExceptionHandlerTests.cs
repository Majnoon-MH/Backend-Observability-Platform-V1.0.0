using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.UnitTests.Api.ErrorHandling;

public sealed class GlobalExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_UnexpectedException_WritesGeneric500WithoutDetails()
    {
        var writer = new RecordingProblemDetailsService();
        var handler = new GlobalExceptionHandler(writer, NullLogger<GlobalExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();

        var handled = await handler.TryHandleAsync(
            httpContext, new InvalidOperationException("connection string Password=secret"), TestContext.Current.CancellationToken);

        handled.ShouldBeTrue();
        httpContext.Response.StatusCode.ShouldBe(500);
        var problem = writer.Written.ShouldHaveSingleItem().ProblemDetails;
        problem.Status.ShouldBe(500);
        problem.Title.ShouldBe(GlobalExceptionHandler.UnexpectedErrorTitle);
        problem.Detail.ShouldBeNull();
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)]
    public async Task TryHandleAsync_BadHttpRequest_KeepsItsStatus(int status)
    {
        var writer = new RecordingProblemDetailsService();
        var handler = new GlobalExceptionHandler(writer, NullLogger<GlobalExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();

        await handler.TryHandleAsync(httpContext, new BadHttpRequestException("bad", status), TestContext.Current.CancellationToken);

        httpContext.Response.StatusCode.ShouldBe(status);
        var problem = writer.Written.ShouldHaveSingleItem().ProblemDetails;
        problem.Status.ShouldBe(status);
        problem.Title.ShouldBe(GlobalExceptionHandler.BadRequestTitle);
        problem.Detail.ShouldBeNull();
    }

    [Fact]
    public async Task TryHandleAsync_ATimeoutAnywhereInTheChain_Is504()
    {
        var writer = new RecordingProblemDetailsService();
        var handler = new GlobalExceptionHandler(writer, NullLogger<GlobalExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        var exception = new InvalidOperationException("transient", new NpgsqlException("reading from db.internal", new TimeoutException()));

        (await handler.TryHandleAsync(httpContext, exception, TestContext.Current.CancellationToken)).ShouldBeTrue();

        httpContext.Response.StatusCode.ShouldBe(504);
        var problem = writer.Written.ShouldHaveSingleItem().ProblemDetails;
        problem.Status.ShouldBe(504);
        problem.Title.ShouldBe("The request took too long");
        problem.Detail.ShouldBe("The request was cancelled because it took too long. Try again, or ask for less, such as a shorter period.");
        problem.Extensions["code"].ShouldBe(ProblemCodes.Timeout);
        GlobalExceptionHandler.IsTimeout(new InvalidOperationException("other", new NpgsqlException("refused"))).ShouldBeFalse();
        GlobalExceptionHandler.IsTimeout(null).ShouldBeFalse();
    }

    [Fact]
    public async Task TryHandleAsync_WriterCannotWrite_ReportsNotHandled()
    {
        var handler = new GlobalExceptionHandler(new RecordingProblemDetailsService(canWrite: false), NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(new DefaultHttpContext(), new InvalidOperationException(), TestContext.Current.CancellationToken);

        handled.ShouldBeFalse();
    }

    private sealed class RecordingProblemDetailsService(bool canWrite = true) : IProblemDetailsService
    {
        public List<ProblemDetailsContext> Written { get; } = [];

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Written.Add(context);
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            if (canWrite)
            {
                Written.Add(context);
            }

            return ValueTask.FromResult(canWrite);
        }
    }
}
