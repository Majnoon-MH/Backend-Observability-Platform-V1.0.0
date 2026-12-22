using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Api.ErrorHandling;

/// <summary>
/// Maps expected failures (<see cref="DomainError"/>) to RFC 9457 responses (D-025). Validation failures list their
/// messages per input in <c>errors</c>; the others carry their message as <c>detail</c>.
/// </summary>
public static class ResultResponses
{
    public static IResult ToHttp<T>(this Result<T> result, Func<T, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess(result.Value) : Problem(result.Error);
    }

    public static IResult Problem(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var code = new Dictionary<string, object?> { [ProblemDetailsEnricher.CodeKey] = error.Code };
        if (error.Code == DomainErrorCodes.ValidationFailed)
        {
            var errors = error.Flatten()
                .Where(detail => detail.Target is not null)
                .GroupBy(detail => detail.Target!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(detail => detail.Message).ToArray(), StringComparer.Ordinal);
            return TypedResults.ValidationProblem(errors, detail: error.Message, extensions: code);
        }

        var status = error.Code switch
        {
            DomainErrorCodes.NotFound => StatusCodes.Status404NotFound,
            DomainErrorCodes.Forbidden => StatusCodes.Status403Forbidden,
            DomainErrorCodes.Conflict or DomainErrorCodes.ConcurrencyConflict or DomainErrorCodes.InvalidStatusTransition =>
                StatusCodes.Status409Conflict,
            _ => throw new InvalidOperationException($"No HTTP status is defined for the error code '{error.Code}'."),
        };
        return TypedResults.Problem(detail: error.Message, statusCode: status, extensions: code);
    }

    /// <summary>Parses an optional enum query value by name (case-insensitive). Numbers and combinations are refused.</summary>
    public static bool TryParseQueryEnum<TEnum>(string? value, string parameterName, out TEnum? parsed, out IResult? problem)
        where TEnum : struct, Enum
    {
        parsed = null;
        problem = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var name = Enum.GetNames<TEnum>().FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            problem = Problem(DomainError.Validation(
                $"The {parameterName} must be one of: {string.Join(", ", Enum.GetNames<TEnum>())}.", parameterName));
            return false;
        }

        parsed = Enum.Parse<TEnum>(name);
        return true;
    }
}
