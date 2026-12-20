using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Audit;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Audit;

/// <summary>Reads the audit log and the security records in it (port; Infrastructure.Audit).</summary>
public interface IAuditQueries
{
    Task<AuditSearchResponse> SearchAsync(AuditSearchCriteria criteria, CancellationToken cancellationToken);

    Task<SecurityActivityResponse> SecurityActivityAsync(SecurityActivityCriteria criteria, CancellationToken cancellationToken);
}

/// <summary>The values audit and security searches accept (D-061).</summary>
public static class AuditQueryValues
{
    /// <summary>Every kind of record an entry can point at.</summary>
    public static IReadOnlyList<string> TargetTypes { get; } =
        [AuditTargets.Incident, AuditTargets.Source, AuditTargets.SourceKey, AuditTargets.User, AuditTargets.Endpoint];

    public static IReadOnlyList<string> SecurityActions { get; } =
        [.. AuditActions.All.Where(action => AuditActions.CategoryOf(action) == AuditCategory.Security)];

    public static readonly string CategoryMessage = QueryReader.NamesMessage("category", Enum.GetNames<AuditCategory>());

    public static readonly string ActionMessage = QueryReader.NamesMessage("action", AuditActions.All);

    public static readonly string SecurityActionMessage = QueryReader.NamesMessage("action", SecurityActions);

    public static readonly string TargetTypeMessage = $"targetType must be one of {string.Join(", ", TargetTypes)}.";

    /// <summary>A known action, written as recorded; the name is matched ignoring case.</summary>
    public static bool TryParseAction(string? value, out string action) => TryParseFrom(AuditActions.All, value, out action);

    public static bool TryParseSecurityAction(string? value, out string action) => TryParseFrom(SecurityActions, value, out action);

    public static bool TryParseCategory(string? value, out AuditCategory category)
    {
        category = default;
        var name = Enum.GetNames<AuditCategory>().FirstOrDefault(candidate => string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase));
        return name is not null && Enum.TryParse(name, out category);
    }

    /// <summary>The period of an audit or security search: the last 24 hours by default, at most 30 days (D-024).</summary>
    public static TimeRange? ReadPeriod(QueryReader reader, string? from, string? to, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reader);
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

    private static bool TryParseFrom(IReadOnlyList<string> known, string? value, out string action)
    {
        action = known.FirstOrDefault(candidate => string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        return action.Length > 0;
    }
}

/// <summary>A checked audit search (spec F8, D-061): period, categories, actions, actor and target; newest first, paged.</summary>
public sealed record AuditSearchCriteria
{
    private AuditSearchCriteria(TimeRange period, PageRequest page)
    {
        Period = period;
        Page = page;
    }

    public TimeRange Period { get; }

    public PageRequest Page { get; }

    public IReadOnlySet<AuditCategory> Categories { get; private init; } = new HashSet<AuditCategory>();

    public IReadOnlySet<string> Actions { get; private init; } = new HashSet<string>();

    public string? ActorId { get; private init; }

    public string? TargetType { get; private init; }

    public string? TargetId { get; private init; }

    public static Result<AuditSearchCriteria> Parse(SearchAuditRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reader = new QueryReader();
        var period = AuditQueryValues.ReadPeriod(reader, request.From, request.To, now);
        var categories = reader.Names<AuditCategory>(request.Categories, AuditQueryValues.TryParseCategory, "category", AuditQueryValues.CategoryMessage);
        var actions = reader.Names<string>(request.Actions, AuditQueryValues.TryParseAction, "action", AuditQueryValues.ActionMessage);
        var actorId = Text(reader, request.ActorId, "actorId", AuditEntry.TargetIdMaxLength);
        var targetId = Text(reader, request.TargetId, "targetId", AuditEntry.TargetIdMaxLength);
        string? targetType = null;
        if (!string.IsNullOrWhiteSpace(request.TargetType))
        {
            targetType = AuditQueryValues.TargetTypes.FirstOrDefault(type => string.Equals(type, request.TargetType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (targetType is null)
            {
                reader.Add(DomainError.Validation(AuditQueryValues.TargetTypeMessage, "targetType"));
            }
        }
        else if (targetId is not null)
        {
            reader.Add(DomainError.Validation("targetId needs targetType.", "targetType"));
        }

        var page = reader.Page(request.Page, request.PageSize);
        return reader.Finish(() => new AuditSearchCriteria(period!, page!)
        {
            Categories = categories,
            Actions = actions.ToHashSet(StringComparer.Ordinal),
            ActorId = actorId,
            TargetType = targetType,
            TargetId = targetId,
        });
    }

    private static string? Text(QueryReader reader, string? value, string parameter, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            reader.Add(DomainError.Validation($"{parameter} must not be longer than {maxLength} characters.", parameter));
        }

        return trimmed;
    }
}

/// <summary>A checked security-activity request (spec S9, S10, D-061): period, security actions, paging.</summary>
public sealed record SecurityActivityCriteria
{
    private SecurityActivityCriteria(TimeRange period, PageRequest page)
    {
        Period = period;
        Page = page;
    }

    public TimeRange Period { get; }

    public PageRequest Page { get; }

    /// <summary>Empty: every security action.</summary>
    public IReadOnlySet<string> Actions { get; private init; } = new HashSet<string>();

    public static Result<SecurityActivityCriteria> Parse(SecurityActivityRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reader = new QueryReader();
        var period = AuditQueryValues.ReadPeriod(reader, request.From, request.To, now);
        var actions = reader.Names<string>(request.Actions, AuditQueryValues.TryParseSecurityAction, "action", AuditQueryValues.SecurityActionMessage);
        var page = reader.Page(request.Page, request.PageSize);
        return reader.Finish(() => new SecurityActivityCriteria(period!, page!) { Actions = actions.ToHashSet(StringComparer.Ordinal) });
    }
}

/// <summary><c>GET /api/v1/audit</c> (<c>audit.read</c>): audit entries of a period, newest first.</summary>
public sealed class SearchAuditHandler(IAuditQueries queries, TimeProvider timeProvider)
{
    public async Task<Result<AuditSearchResponse>> HandleAsync(SearchAuditRequest request, CancellationToken cancellationToken)
    {
        var criteria = AuditSearchCriteria.Parse(request, timeProvider.GetUtcNow());
        return criteria.IsFailure
            ? Result.Failure<AuditSearchResponse>(criteria.Error)
            : Result.Success(await queries.SearchAsync(criteria.Value, cancellationToken));
    }
}

/// <summary><c>GET /api/v1/security/activity</c> (<c>security-events.read</c>): refused requests of a period, summarized.</summary>
public sealed class SecurityActivityHandler(IAuditQueries queries, TimeProvider timeProvider)
{
    public async Task<Result<SecurityActivityResponse>> HandleAsync(SecurityActivityRequest request, CancellationToken cancellationToken)
    {
        var criteria = SecurityActivityCriteria.Parse(request, timeProvider.GetUtcNow());
        return criteria.IsFailure
            ? Result.Failure<SecurityActivityResponse>(criteria.Error)
            : Result.Success(await queries.SecurityActivityAsync(criteria.Value, cancellationToken));
    }
}
