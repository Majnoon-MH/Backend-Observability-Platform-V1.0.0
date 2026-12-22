using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.Api.ErrorHandling;

/// <summary>Default error code for a status code when the producer didn't set a more specific one.</summary>
internal static class ProblemCodeMap
{
    public static string ForStatus(int statusCode) => statusCode switch
    {
        StatusCodes.Status401Unauthorized => ProblemCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ProblemCodes.Forbidden,
        StatusCodes.Status404NotFound => ProblemCodes.NotFound,
        StatusCodes.Status405MethodNotAllowed => ProblemCodes.MethodNotAllowed,
        StatusCodes.Status409Conflict => ProblemCodes.Conflict,
        StatusCodes.Status413PayloadTooLarge => ProblemCodes.PayloadTooLarge,
        StatusCodes.Status415UnsupportedMediaType => ProblemCodes.UnsupportedMediaType,
        StatusCodes.Status429TooManyRequests => ProblemCodes.RateLimited,
        StatusCodes.Status503ServiceUnavailable => ProblemCodes.ServiceUnavailable,
        StatusCodes.Status504GatewayTimeout => ProblemCodes.Timeout,
        >= StatusCodes.Status500InternalServerError => ProblemCodes.InternalError,
        _ => ProblemCodes.BadRequest,
    };
}
