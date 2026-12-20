using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// Reads the query parameters of a search or list (D-048) and collects every problem, each under its parameter, so one
/// answer explains all of them. Blank values count as not given; the others are trimmed.
/// </summary>
public sealed class QueryReader
{
    private readonly List<DomainError> _errors = [];

    public delegate bool ValueParser<T>(string? value, out T parsed);

    public IReadOnlyList<DomainError> Errors => _errors;

    /// <summary>The message for a time that isn't an ISO-8601 date and time with a time zone.</summary>
    public static string TimestampMessage(string parameter) =>
        $"{parameter} must be a date and time with a time zone, such as 2026-12-19T10:00:00Z (send + as %2B).";

    /// <summary>The message for a name that isn't one of <paramref name="allowed"/>.</summary>
    public static string NamesMessage(string parameter, IEnumerable<string> allowed) =>
        $"Each {parameter} must be one of {string.Join(", ", allowed)}; repeat the parameter to choose several.";

    /// <summary>Adds the problems of a failed rule, such as a period or a page, to the others.</summary>
    public void Add(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _errors.AddRange(error.Flatten());
    }

    /// <summary>Null when not given; otherwise the time, or <c>Valid: false</c> with the problem recorded.</summary>
    public (bool Valid, DateTimeOffset Time)? Timestamp(string? text, string parameter)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (QueryValues.TryParseTimestamp(text.Trim(), out var value))
        {
            return (true, value);
        }

        _errors.Add(DomainError.Validation(TimestampMessage(parameter), parameter));
        return (false, default);
    }

    /// <summary>The names given for a repeatable parameter; one problem for the parameter if any of them is unknown.</summary>
    public HashSet<T> Names<T>(IReadOnlyList<string>? values, ValueParser<T> parse, string parameter, string message)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var parsed = new HashSet<T>();
        var invalid = false;
        foreach (var value in Given(values))
        {
            if (parse(value, out var item))
            {
                parsed.Add(item);
            }
            else
            {
                invalid = true;
            }
        }

        if (invalid)
        {
            _errors.Add(DomainError.Validation(message, parameter));
        }

        return parsed;
    }

    /// <summary>The source IDs given for <c>sourceId</c>: UUIDs, at most <see cref="SourceFilter.MaxSources"/>.</summary>
    public HashSet<Guid> SourceIds(IReadOnlyList<string>? values)
    {
        var parsed = new HashSet<Guid>();
        var invalid = false;
        foreach (var value in Given(values))
        {
            if (Guid.TryParse(value, out var sourceId))
            {
                parsed.Add(sourceId);
            }
            else
            {
                invalid = true;
            }
        }

        if (invalid)
        {
            _errors.Add(DomainError.Validation(
                "Each sourceId must be a source ID (a UUID); repeat the parameter to choose several.", SourceFilter.Target));
        }

        if (parsed.Count > SourceFilter.MaxSources)
        {
            _errors.Add(DomainError.Validation($"At most {SourceFilter.MaxSources} sources can be chosen.", SourceFilter.Target));
        }

        return parsed;
    }

    /// <summary>Null when not given; otherwise the value object, or null with its problems recorded.</summary>
    public T? Optional<T>(string? value, Func<string?, Result<T>> create)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parsed = create(value.Trim());
        if (parsed.IsFailure)
        {
            Add(parsed.Error);
            return null;
        }

        return parsed.Value;
    }

    /// <summary>One of the names of <typeparamref name="TEnum"/>, ignoring case; <paramref name="fallback"/> when not given.</summary>
    public TEnum Choice<TEnum>(string? value, string parameter, TEnum fallback)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var names = Enum.GetNames<TEnum>();
        var name = names.FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            var allowed = names.Length == 1 ? names[0] : $"{string.Join(", ", names[..^1])} or {names[^1]}";
            _errors.Add(DomainError.Validation($"{parameter} must be {allowed}.", parameter));
            return fallback;
        }

        return Enum.Parse<TEnum>(name);
    }

    /// <summary>The page, or null with its problems recorded (D-019).</summary>
    public PageRequest? Page(int? page, int? pageSize)
    {
        var parsed = PageRequest.Create(page, pageSize);
        if (parsed.IsFailure)
        {
            Add(parsed.Error);
            return null;
        }

        return parsed.Value;
    }

    /// <summary>The result of <paramref name="create"/> when nothing was wrong, otherwise every problem at once.</summary>
    public Result<T> Finish<T>(Func<T> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        return _errors.Count > 0 ? Result.Failure<T>(DomainError.Validation(_errors)) : Result.Success(create());
    }

    /// <summary>The values that were actually given: blank ones count as not given, the others are trimmed.</summary>
    private static IEnumerable<string> Given(IReadOnlyList<string>? values) =>
        values is null ? [] : values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim());
}
