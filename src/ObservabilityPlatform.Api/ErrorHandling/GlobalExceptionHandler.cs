using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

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

    [LoggerMessage(EventId = 1000, Level = LogLevel.Error, Message = "Unhandled exception while processing the request.")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Rejected a malformed request with status {StatusCode}.")]
    private static partial void LogRejectedRequest(ILogger logger, int statusCode);
}
