using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// The event ID chosen by the reporting application (D-011): 1 to 64 characters from <c>[A-Za-z0-9._:-]</c>,
/// unique per source. Retrying with the same ID never stores a second copy.
/// </summary>
public sealed record ClientEventId
{
    public const int MaxLength = 64;

    private ClientEventId(string value) => Value = value;

    public string Value { get; }

    public static Result<ClientEventId> Create(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return Result.Failure<ClientEventId>(DomainError.Validation("eventId is required.", "eventId"));
        }

        if (value.Length > MaxLength)
        {
            return Result.Failure<ClientEventId>(
                DomainError.Validation($"eventId must not be longer than {MaxLength} characters.", "eventId"));
        }

        return value.All(IsAllowed)
            ? Result.Success(new ClientEventId(value))
            : Result.Failure<ClientEventId>(DomainError.Validation(
                "eventId may contain only letters, digits and the characters . _ : -", "eventId"));
    }

    /// <summary>Restores a stored value. For persistence only.</summary>
    public static ClientEventId Rehydrate(string storedValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(storedValue);
        return new ClientEventId(storedValue);
    }

    public override string ToString() => Value;

    private static bool IsAllowed(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or ':' or '-';
}
