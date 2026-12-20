using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using IncidentSort = ObservabilityPlatform.Contracts.Incidents.IncidentSort;
using SearchIncidentsRequest = ObservabilityPlatform.Contracts.Incidents.SearchIncidentsRequest;

namespace ObservabilityPlatform.Application.Incidents;

/// <summary>
/// A checked incident search (spec F4, D-055): optional filters on status, severity, source, endpoint and the last time
/// an incident was seen, the order and the page. Without a period, every incident of the person's sources is listed:
/// there is one incident per failure, not per occurrence, so the list stays small.
/// </summary>
public sealed record IncidentSearchCriteria
{
    private static readonly string StatusMessage = QueryReader.NamesMessage("status", Enum.GetNames<IncidentStatus>());

    private static readonly string SeverityMessage = QueryReader.NamesMessage("severity", Domain.Events.Severities.All.Select(name => name.ToString()));

    private IncidentSearchCriteria(PageRequest page) => Page = page;

    public PageRequest Page { get; }

    /// <summary>Last seen at or after this time; null: no lower bound.</summary>
    public DateTimeOffset? LastSeenFrom { get; private init; }

    /// <summary>Last seen before this time; null: no upper bound.</summary>
    public DateTimeOffset? LastSeenTo { get; private init; }

    /// <summary>Empty: every status.</summary>
    public IReadOnlySet<IncidentStatus> Statuses { get; private init; } = new HashSet<IncidentStatus>();

    /// <summary>Empty: every severity (an incident's severity is the highest it has seen).</summary>
    public IReadOnlySet<Severity> Severities { get; private init; } = new HashSet<Severity>();

    /// <summary>Empty: every source in the person's scope. Checked against the scope by <see cref="SourceFilter"/>.</summary>
    public IReadOnlySet<Guid> SourceIds { get; private init; } = new HashSet<Guid>();

    /// <summary>Matched exactly, after the same normalization as reported endpoints.</summary>
    public Endpoint? Endpoint { get; private init; }

    public IncidentSort Sort { get; private init; } = IncidentSort.LastSeen;

    /// <summary>Checks every value and reports every invalid one, each under its query parameter.</summary>
    public static Result<IncidentSearchCriteria> Parse(SearchIncidentsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reader = new QueryReader();

        var from = reader.Timestamp(request.From, "from");
        var to = reader.Timestamp(request.To, "to");
        if (from is { Valid: true } start && to is { Valid: true } end && start.Time >= end.Time)
        {
            reader.Add(DomainError.Validation("'from' must be earlier than 'to'.", "from"));
        }

        var statuses = reader.Names<IncidentStatus>(request.Statuses, IncidentStatusTransitions.TryParse, "status", StatusMessage);
        var severities = reader.Names<Severity>(request.Severities, Domain.Events.Severities.TryParse, "severity", SeverityMessage);
        var sourceIds = reader.SourceIds(request.SourceIds);
        var endpoint = reader.Optional(request.Endpoint, Domain.Events.Endpoint.Create);
        var sort = reader.Choice(request.Sort, "sort", IncidentSort.LastSeen);
        var page = reader.Page(request.Page, request.PageSize);

        return reader.Finish(() => new IncidentSearchCriteria(page!)
        {
            LastSeenFrom = from?.Time.ToUniversalTime(),
            LastSeenTo = to?.Time.ToUniversalTime(),
            Statuses = statuses,
            Severities = severities,
            SourceIds = sourceIds,
            Endpoint = endpoint,
            Sort = sort,
        });
    }
}
