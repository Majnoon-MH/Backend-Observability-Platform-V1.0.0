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
    private static readonly string SeverityMessage = QueryReader.NamesMessage("severity", Domain.Events.Severities.All.Select(name => name.ToString()));

    private static readonly string ErrorCategoryMessage =
        QueryReader.NamesMessage("errorCategory", Domain.Events.ErrorCategories.All.Select(name => name.ToString()));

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
        var reader = new QueryReader();

        var period = ReadPeriod(reader, request.From, request.To, now);
        var severities = reader.Names<Severity>(request.Severities, Domain.Events.Severities.TryParse, "severity", SeverityMessage);
        var categories = reader.Names<ErrorCategory>(request.ErrorCategories, Domain.Events.ErrorCategories.TryParse, "errorCategory", ErrorCategoryMessage);
        var sourceIds = reader.SourceIds(request.SourceIds);
        var endpoint = reader.Optional(request.Endpoint, Domain.Events.Endpoint.Create);
        var correlationId = reader.Optional(request.CorrelationId, Domain.Events.CorrelationId.Create);
        var sort = reader.Choice(request.Sort, "sort", EventSort.Newest);
        var page = reader.Page(request.Page, request.PageSize);

        return reader.Finish(() => new EventSearchCriteria(period!, page!)
        {
            Severities = severities,
            ErrorCategories = categories,
            SourceIds = sourceIds,
            Endpoint = endpoint,
            CorrelationId = correlationId,
            Sort = sort,
        });
    }

    private static TimeRange? ReadPeriod(QueryReader reader, string? from, string? to, DateTimeOffset now)
    {
        var start = reader.Timestamp(from, "from");
        var end = reader.Timestamp(to, "to");
        if (start is { Valid: false } || end is { Valid: false })
        {
            return null;
        }

        var period = TimeRange.Create(start?.Time, end?.Time, now);
        if (period.IsFailure)
        {
            reader.Add(period.Error);
            return null;
        }

        return period.Value;
    }
}
