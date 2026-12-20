using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using EventSort = ObservabilityPlatform.Contracts.Events.EventSort;
using SearchEventsRequest = ObservabilityPlatform.Contracts.Events.SearchEventsRequest;

namespace ObservabilityPlatform.Application.Events;

/// <summary>
/// A checked event search (spec F3, D-048): the period (default the last 24 hours, at most 30 days), the optional
/// filters, the order and the page. Several values of one filter match any of them; different filters must all match.
/// </summary>
public sealed record EventSearchCriteria
{
    private static readonly string SeverityMessage =
        $"Each severity must be one of {string.Join(", ", Domain.Events.Severities.All)}; repeat the parameter to choose several.";

    private static readonly string ErrorCategoryMessage =
        $"Each errorCategory must be one of {string.Join(", ", Domain.Events.ErrorCategories.All)}; repeat the parameter to choose several.";

    private delegate bool ValueParser<T>(string? value, out T parsed);

    private EventSearchCriteria(TimeRange period, PageRequest page)
    {
        Period = period;
        Page = page;
    }

    public TimeRange Period { get; }

    public PageRequest Page { get; }

    /// <summary>Empty: every severity.</summary>
    public IReadOnlySet<Severity> Severities { get; private init; } = new HashSet<Severity>();

    /// <summary>Empty: every category, and events without one.</summary>
    public IReadOnlySet<ErrorCategory> ErrorCategories { get; private init; } = new HashSet<ErrorCategory>();

    /// <summary>Empty: every source in the person's scope. Checked against the scope by <see cref="SourceFilter"/>.</summary>
    public IReadOnlySet<Guid> SourceIds { get; private init; } = new HashSet<Guid>();

    /// <summary>Matched exactly, after the same normalization as reported endpoints (ARCHITECTURE section 7.3).</summary>
    public Endpoint? Endpoint { get; private init; }

    /// <summary>Matched exactly.</summary>
    public CorrelationId? CorrelationId { get; private init; }

    public EventSort Sort { get; private init; } = EventSort.Newest;

    /// <summary>Checks every value and reports every invalid one, each under its query parameter.</summary>
    public static Result<EventSearchCriteria> Parse(SearchEventsRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<DomainError>();

        var period = ParsePeriod(request.From, request.To, now, errors);
        var severities = ParseNames<Severity>(request.Severities, Domain.Events.Severities.TryParse, "severity", SeverityMessage, errors);
        var categories = ParseNames<ErrorCategory>(
            request.ErrorCategories, Domain.Events.ErrorCategories.TryParse, "errorCategory", ErrorCategoryMessage, errors);
        var sourceIds = ParseSourceIds(request.SourceIds, errors);
        var endpoint = ParseOptional(request.Endpoint, Domain.Events.Endpoint.Create, errors);
        var correlationId = ParseOptional(request.CorrelationId, Domain.Events.CorrelationId.Create, errors);
        var sort = ParseSort(request.Sort, errors);
        var page = PageRequest.Create(request.Page, request.PageSize);
        if (page.IsFailure)
        {
            errors.AddRange(page.Error.Flatten());
        }

        if (errors.Count > 0)
        {
            return Result.Failure<EventSearchCriteria>(DomainError.Validation(errors));
        }

        return Result.Success(new EventSearchCriteria(period!, page.Value)
        {
            Severities = severities,
            ErrorCategories = categories,
            SourceIds = sourceIds,
            Endpoint = endpoint,
            CorrelationId = correlationId,
            Sort = sort,
        });
    }

    /// <summary>The message for a time that isn't an ISO-8601 date and time with a time zone.</summary>
    public static string TimestampMessage(string parameter) =>
        $"{parameter} must be a date and time with a time zone, such as 2026-12-19T10:00:00Z (send + as %2B).";

    private static TimeRange? ParsePeriod(string? from, string? to, DateTimeOffset now, List<DomainError> errors)
    {
        var start = ParseTimestamp(from, "from", errors);
        var end = ParseTimestamp(to, "to", errors);
        if (start is { Valid: false } || end is { Valid: false })
        {
            return null;
        }

        var period = TimeRange.Create(start?.Time, end?.Time, now);
        if (period.IsFailure)
        {
            errors.AddRange(period.Error.Flatten());
            return null;
        }

        return period.Value;
    }

    /// <summary>Null when not given; otherwise the value, or <c>Valid: false</c> with the error recorded.</summary>
    private static (bool Valid, DateTimeOffset Time)? ParseTimestamp(string? text, string parameter, List<DomainError> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (QueryValues.TryParseTimestamp(text.Trim(), out var value))
        {
            return (true, value);
        }

        errors.Add(DomainError.Validation(TimestampMessage(parameter), parameter));
        return (false, default);
    }

    private static HashSet<T> ParseNames<T>(
        IReadOnlyList<string>? values, ValueParser<T> parse, string parameter, string message, List<DomainError> errors)
    {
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
            errors.Add(DomainError.Validation(message, parameter));
        }

        return parsed;
    }

    private static HashSet<Guid> ParseSourceIds(IReadOnlyList<string>? values, List<DomainError> errors)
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
            errors.Add(DomainError.Validation(
                "Each sourceId must be a source ID (a UUID); repeat the parameter to choose several.", SourceFilter.Target));
        }

        if (parsed.Count > SourceFilter.MaxSources)
        {
            errors.Add(DomainError.Validation($"At most {SourceFilter.MaxSources} sources can be chosen.", SourceFilter.Target));
        }

        return parsed;
    }

    private static T? ParseOptional<T>(string? value, Func<string?, Result<T>> create, List<DomainError> errors)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parsed = create(value.Trim());
        if (parsed.IsFailure)
        {
            errors.AddRange(parsed.Error.Flatten());
            return null;
        }

        return parsed.Value;
    }

    private static EventSort ParseSort(string? value, List<DomainError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return EventSort.Newest;
        }

        var name = Enum.GetNames<EventSort>().FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            errors.Add(DomainError.Validation($"sort must be {string.Join(" or ", Enum.GetNames<EventSort>())}.", "sort"));
            return EventSort.Newest;
        }

        return Enum.Parse<EventSort>(name);
    }

    /// <summary>The values that were actually given: blank ones count as not given, the others are trimmed.</summary>
    private static IEnumerable<string> Given(IReadOnlyList<string>? values) =>
        values is null ? [] : values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim());
}
