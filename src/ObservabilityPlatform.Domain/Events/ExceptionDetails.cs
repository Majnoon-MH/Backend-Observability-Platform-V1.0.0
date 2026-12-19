using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Incidents;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// The exception part of an event (spec F1, F2). The type is required and kept as reported (trimmed); the message
/// and stack trace are optional and already sanitized (D-016) when this is created. <see cref="Location"/> is the
/// normalized main location (ARCHITECTURE section 7.2): the reported location, or else the first stack frame.
/// </summary>
public sealed record ExceptionDetails
{
    public const int TypeMaxLength = 512;
    public const int MessageMaxLength = 4_000;
    public const int StackTraceMaxLength = 32_000;
    public const int ReportedLocationMaxLength = 1_024;

    private ExceptionDetails(string type, string? message, string? stackTrace, string? location)
    {
        Type = type;
        Message = message;
        StackTrace = stackTrace;
        Location = location;
    }

    public string Type { get; }

    public string? Message { get; }

    public string? StackTrace { get; }

    /// <summary>The normalized main location, or null when neither a location nor a usable stack frame was reported.</summary>
    public string? Location { get; }

    public static Result<ExceptionDetails> Create(string? type, string? message, string? stackTrace, string? reportedLocation)
    {
        var trimmedType = type?.Trim();
        if (string.IsNullOrEmpty(trimmedType))
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation("exception.type is required.", "exception.type"));
        }

        if (trimmedType.Length > TypeMaxLength)
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation(
                $"exception.type must not be longer than {TypeMaxLength} characters.", "exception.type"));
        }

        if (trimmedType.Any(char.IsControl))
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation(
                "exception.type must not contain control characters.", "exception.type"));
        }

        // Free text from the reporting app is made storable (TextRules.ToStorable); the length doesn't change, and the
        // type, already free of control characters, can only have lone surrogates replaced.
        trimmedType = TextRules.ToStorable(trimmedType)!;
        message = TextRules.ToStorable(message);
        stackTrace = TextRules.ToStorable(stackTrace);
        reportedLocation = TextRules.ToStorable(reportedLocation);

        if (message?.Length > MessageMaxLength)
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation(
                $"exception.message must not be longer than {MessageMaxLength} characters.", "exception.message"));
        }

        if (stackTrace?.Length > StackTraceMaxLength)
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation(
                $"exception.stackTrace must not be longer than {StackTraceMaxLength} characters.", "exception.stackTrace"));
        }

        if (reportedLocation?.Length > ReportedLocationMaxLength)
        {
            return Result.Failure<ExceptionDetails>(DomainError.Validation(
                $"exception.location must not be longer than {ReportedLocationMaxLength} characters.", "exception.location"));
        }

        return Result.Success(new ExceptionDetails(
            trimmedType,
            string.IsNullOrEmpty(message) ? null : message,
            string.IsNullOrEmpty(stackTrace) ? null : stackTrace,
            StackFrames.MainLocation(reportedLocation, stackTrace)));
    }

    /// <summary>Restores stored values (the location is already normalized). For persistence only.</summary>
    public static ExceptionDetails Rehydrate(string type, string? message, string? stackTrace, string? location)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        return new ExceptionDetails(type, message, stackTrace, location);
    }
}
