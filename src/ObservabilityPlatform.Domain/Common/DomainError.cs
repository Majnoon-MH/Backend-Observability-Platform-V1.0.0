namespace ObservabilityPlatform.Domain.Common;

/// <summary>
/// An expected failure of a domain operation (D-025). The API maps <see cref="Code"/> to a ProblemDetails code;
/// <see cref="Target"/> names the input that caused it, when there is one.
/// </summary>
public sealed record DomainError(string Code, string Message, string? Target = null)
{
    public const string SeveralInvalidValuesMessage = "Some values are not valid.";

    /// <summary>For a validation failure with several invalid inputs: one error per input, each with a target.</summary>
    public IReadOnlyList<DomainError> Details { get; private init; } = [];

    public static DomainError Validation(string message, string? target = null) =>
        new(DomainErrorCodes.ValidationFailed, message, target);

    /// <summary>One error stays as it is; several are wrapped in one validation error that lists them.</summary>
    public static DomainError Validation(IReadOnlyList<DomainError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.Count switch
        {
            0 => throw new ArgumentException("At least one error is required.", nameof(errors)),
            1 => errors[0],
            _ => new DomainError(DomainErrorCodes.ValidationFailed, SeveralInvalidValuesMessage) { Details = errors },
        };
    }

    public static DomainError Conflict(string message) => new(DomainErrorCodes.Conflict, message);

    public static DomainError NotFound(string message) => new(DomainErrorCodes.NotFound, message);

    /// <summary>The person may not do this to this record, whatever their permissions say (privilege rules, D-060).</summary>
    public static DomainError Forbidden(string message) => new(DomainErrorCodes.Forbidden, message);

    /// <summary>The errors per input: <see cref="Details"/> when there are several, otherwise this error.</summary>
    public IReadOnlyList<DomainError> Flatten() => Details.Count > 0 ? Details : [this];
}

/// <summary>Error codes raised by the domain. Each one is also an API problem code (checked by a unit test).</summary>
public static class DomainErrorCodes
{
    public const string ValidationFailed = "validation-failed";
    public const string NotFound = "not-found";
    public const string Conflict = "conflict";
    public const string ConcurrencyConflict = "concurrency-conflict";
    public const string InvalidStatusTransition = "invalid-status-transition";
    public const string Forbidden = "forbidden";

    public static IReadOnlyList<string> All { get; } =
        [ValidationFailed, NotFound, Conflict, ConcurrencyConflict, InvalidStatusTransition, Forbidden];
}
