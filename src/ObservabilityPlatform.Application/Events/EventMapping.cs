using ObservabilityPlatform.Contracts.Events;
using DomainErrorCategory = ObservabilityPlatform.Domain.Events.ErrorCategory;
using DomainEvent = ObservabilityPlatform.Domain.Events.Event;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;
using EnvironmentName = ObservabilityPlatform.Domain.Events.EnvironmentName;

namespace ObservabilityPlatform.Application.Events;

/// <summary>Explicit mapping between stored events and their contracts (no mapping library, D-020).</summary>
public static class EventMapping
{
    public static Severity ToContract(DomainSeverity severity) => severity switch
    {
        DomainSeverity.Information => Severity.Information,
        DomainSeverity.Warning => Severity.Warning,
        DomainSeverity.Error => Severity.Error,
        DomainSeverity.Critical => Severity.Critical,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown severity."),
    };

    public static ErrorCategory ToContract(DomainErrorCategory category) => category switch
    {
        DomainErrorCategory.Validation => ErrorCategory.Validation,
        DomainErrorCategory.Database => ErrorCategory.Database,
        DomainErrorCategory.Timeout => ErrorCategory.Timeout,
        DomainErrorCategory.ExternalService => ErrorCategory.ExternalService,
        DomainErrorCategory.Authentication => ErrorCategory.Authentication,
        DomainErrorCategory.Authorization => ErrorCategory.Authorization,
        DomainErrorCategory.NotFound => ErrorCategory.NotFound,
        DomainErrorCategory.Conflict => ErrorCategory.Conflict,
        DomainErrorCategory.RateLimited => ErrorCategory.RateLimited,
        DomainErrorCategory.Internal => ErrorCategory.Internal,
        DomainErrorCategory.Other => ErrorCategory.Other,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown error category."),
    };

    public static ErrorCategory? ToContract(DomainErrorCategory? category) => category is { } value ? ToContract(value) : null;

    /// <summary>Events reported without an environment are shown without one (null), not with an empty name.</summary>
    public static string? EnvironmentOrNull(EnvironmentName environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.IsNone ? null : environment.Value;
    }

    /// <summary>
    /// The event as shown in its details (spec F2). The exception's type and location are always shown; its message
    /// and stack trace only when <paramref name="includeExceptionDetails"/> (<c>events.read-exception-details</c>),
    /// and otherwise <see cref="EventDetails.ExceptionDetailsHidden"/> says that something was left out.
    /// </summary>
    public static EventDetails ToDetails(DomainEvent stored, string sourceName, bool includeExceptionDetails)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(sourceName);
        var exception = stored.Exception;
        return new EventDetails(
            stored.Id,
            stored.ClientEventId.Value,
            stored.SourceId,
            sourceName,
            stored.OccurredAt,
            stored.ReceivedAt,
            ToContract(stored.Severity),
            EnvironmentOrNull(stored.Environment),
            stored.Endpoint?.Value,
            stored.HttpStatus,
            stored.DurationMs,
            stored.Message,
            ToContract(stored.ErrorCategory),
            stored.CorrelationId?.Value,
            stored.IncidentId,
            HasException: exception is not null,
            ExceptionType: exception?.Type,
            stored.RedactionCount,
            exception is null
                ? null
                : new EventExceptionInfo(
                    exception.Type,
                    exception.Location,
                    includeExceptionDetails ? exception.Message : null,
                    includeExceptionDetails ? exception.StackTrace : null),
            ExceptionDetailsHidden: exception is not null && !includeExceptionDetails,
            stored.Attributes);
    }
}
