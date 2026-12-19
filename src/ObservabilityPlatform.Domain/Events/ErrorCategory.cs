using System.Collections.Frozen;

namespace ObservabilityPlatform.Domain.Events;

/// <summary>
/// A broad kind of failure (spec section 4). Stored as <c>smallint</c>, so the numbers must never change.
/// <see cref="Other"/> is zero: anything unrecognized ends up there.
/// </summary>
public enum ErrorCategory
{
    Other = 0,
    Validation = 1,
    Database = 2,
    Timeout = 3,
    ExternalService = 4,
    Authentication = 5,
    Authorization = 6,
    NotFound = 7,
    Conflict = 8,
    RateLimited = 9,
    Internal = 10,
}

public static class ErrorCategories
{
    private static readonly FrozenDictionary<string, ErrorCategory> ByName =
        Enum.GetValues<ErrorCategory>().ToFrozenDictionary(category => category.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Every category, in the order the product lists them (<see cref="ErrorCategory.Other"/> last).</summary>
    public static IReadOnlyList<ErrorCategory> All { get; } =
    [
        ErrorCategory.Validation, ErrorCategory.Database, ErrorCategory.Timeout, ErrorCategory.ExternalService,
        ErrorCategory.Authentication, ErrorCategory.Authorization, ErrorCategory.NotFound, ErrorCategory.Conflict,
        ErrorCategory.RateLimited, ErrorCategory.Internal, ErrorCategory.Other,
    ];

    /// <summary>Strict parsing for query filters: a category name, ignoring case. Anything else is rejected.</summary>
    public static bool TryParse(string? value, out ErrorCategory category)
    {
        category = default;
        return value is not null && ByName.TryGetValue(value, out category);
    }

    /// <summary>
    /// Lenient parsing for reported events (ARCHITECTURE section 5): case, spaces, hyphens and underscores are
    /// ignored ("external-service" is <see cref="ErrorCategory.ExternalService"/>). An unknown value becomes
    /// <see cref="ErrorCategory.Other"/> with <paramref name="recognized"/> false, so the caller can warn.
    /// </summary>
    public static ErrorCategory ParseReported(string value, out bool recognized)
    {
        ArgumentNullException.ThrowIfNull(value);

        var compact = string.Concat(value.Where(character => character is not (' ' or '-' or '_')));
        recognized = ByName.TryGetValue(compact, out var category);
        return recognized ? category : ErrorCategory.Other;
    }
}
