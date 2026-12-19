using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// A reference that ties together the events of one request or activity (spec section 4): 1 to 128 visible ASCII
/// characters, no spaces. Searched by exact match.
/// </summary>
public sealed record CorrelationId
{
    public const int MaxLength = 128;

    private CorrelationId(string value) => Value = value;

    public string Value { get; }

    public static Result<CorrelationId> Create(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return Result.Failure<CorrelationId>(DomainError.Validation("correlationId must not be empty.", "correlationId"));
        }

        if (value.Length > MaxLength)
        {
            return Result.Failure<CorrelationId>(
                DomainError.Validation($"correlationId must not be longer than {MaxLength} characters.", "correlationId"));
        }

        return value.All(character => character is > ' ' and <= '~')
            ? Result.Success(new CorrelationId(value))
            : Result.Failure<CorrelationId>(DomainError.Validation(
                "correlationId may contain only visible ASCII characters, without spaces.", "correlationId"));
    }

    /// <summary>Restores a stored value. For persistence only.</summary>
    public static CorrelationId Rehydrate(string storedValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(storedValue);
        return new CorrelationId(storedValue);
    }

    public override string ToString() => Value;
}
