using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// The application environment an event comes from, such as <c>production</c>. Lowercased, at most 32 characters
/// from <c>[a-z0-9._-]</c>. <see cref="None"/> (empty) means "not reported"; it is part of the incident key
/// (ARCHITECTURE section 7.2), so events with and without an environment never share an incident.
/// </summary>
public sealed record EnvironmentName
{
    public const int MaxLength = 32;

    public static readonly EnvironmentName None = new(string.Empty);

    private EnvironmentName(string value) => Value = value;

    public string Value { get; }

    public bool IsNone => Value.Length == 0;

    /// <summary>Null, empty or blank input means <see cref="None"/>; anything else is trimmed and lowercased.</summary>
    public static Result<EnvironmentName> Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Result.Success(None);
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length > MaxLength)
        {
            return Result.Failure<EnvironmentName>(
                DomainError.Validation($"environment must not be longer than {MaxLength} characters.", "environment"));
        }

        return normalized.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '.' or '_' or '-')
            ? Result.Success(new EnvironmentName(normalized))
            : Result.Failure<EnvironmentName>(DomainError.Validation(
                "environment may contain only letters, digits and the characters . _ -", "environment"));
    }

    /// <summary>Restores a stored value (empty for <see cref="None"/>). For persistence only.</summary>
    public static EnvironmentName Rehydrate(string storedValue)
    {
        ArgumentNullException.ThrowIfNull(storedValue);
        return storedValue.Length == 0 ? None : new EnvironmentName(storedValue);
    }

    public override string ToString() => Value;
}
