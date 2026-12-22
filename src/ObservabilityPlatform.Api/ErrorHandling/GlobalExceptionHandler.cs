using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ObservabilityPlatform.Api.Hosting;

namespace ObservabilityPlatform.Api.ErrorHandling;

/// <summary>
/// Turns unhandled exceptions into a generic ProblemDetails response that never reveals internal details
/// (S4, D-025). Malformed-request exceptions keep their 4xx status.
/// </summary>
public sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const string UnexpectedErrorTitle = "An unexpected error occurred.";
    public const string BadRequestTitle = "The request could not be processed.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (IsTimeout(exception))
        {
            // The database's own command timeout can expire just before the request's: the caller gets the same answer.
            LogTimedOut(logger, exception);
            httpContext.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = RequestLimitsSetup.TimedOut(),
            });
        }

        int status;
        string title;
        if (exception is BadHttpRequestException badRequest)
        {
            status = badRequest.StatusCode;
            title = BadRequestTitle;
            LogRejectedRequest(logger, status);
        }
        else
        {
            status = StatusCodes.Status500InternalServerError;
            title = UnexpectedErrorTitle;
            LogUnhandledException(logger, exception);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Title = title },
        });
    }

    /// <summary>A timeout anywhere in the chain (Npgsql wraps the <see cref="TimeoutException"/>, and EF Core wraps Npgsql's).</summary>
    public static bool IsTimeout(Exception? exception) => exception switch
    {
        null => false,
        TimeoutException => true,
        _ => IsTimeout(exception.InnerException),
    };

    [LoggerMessage(EventId = 1000, Level = LogLevel.Error, Message = "Unhandled exception while processing the request.")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Rejected a malformed request with status {StatusCode}.")]
    private static partial void LogRejectedRequest(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = "A dependency timed out while processing the request.")]
    private static partial void LogTimedOut(ILogger logger, Exception exception);
}
