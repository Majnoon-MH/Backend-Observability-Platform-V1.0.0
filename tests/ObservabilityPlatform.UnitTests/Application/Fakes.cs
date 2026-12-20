using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.UnitTests.Application;

/// <summary>Saves succeed unless a failure is queued; <see cref="OnSave"/> simulates what other requests did meanwhile.</summary>
internal sealed class FakeUnitOfWork : IUnitOfWork
{
    private readonly Queue<Result> _results = new();

    public int Saves { get; private set; }

    public int Discards { get; private set; }

    public Action? OnSave { get; set; }

    public void FailNextSaveWith(DomainError error) => _results.Enqueue(Result.Failure(error));

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        OnSave?.Invoke();
        return Task.FromResult(_results.Count > 0 ? _results.Dequeue() : Result.Success());
    }

    public void DiscardChanges() => Discards++;
}

internal sealed class FakeAuditTrail : IAuditTrail
{
    public List<AuditDraft> Drafts { get; } = [];

    public void Record(AuditDraft draft) => Drafts.Add(draft);
}

/// <summary><see cref="Stored"/> is the database; <see cref="Added"/> holds people added in this unit of work.</summary>
internal sealed class InMemoryPlatformUsers : IPlatformUserRepository
{
    public List<PlatformUser> Stored { get; } = [];

    public List<PlatformUser> Added { get; } = [];

    public Task<PlatformUser?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.FirstOrDefault(user => user.Issuer == issuer && user.Subject == subject));

    public Task<bool> AnyActiveSuperAdministratorAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Stored.Any(user => user.IsActive && user.Roles.Contains(Role.SuperAdministrator)));

    public void Add(PlatformUser user) => Added.Add(user);

    /// <summary>How many times the SuperAdministrator lock was taken.</summary>
    public int Locks { get; private set; }

    public Task<PlatformUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.FirstOrDefault(user => user.Id == id));

    public Task<int> LockAndCountOtherActiveSuperAdministratorsAsync(Guid exceptUserId, CancellationToken cancellationToken)
    {
        Locks++;
        return Task.FromResult(Stored.Count(user => user.Id != exceptUserId && user.IsActive && user.Roles.Contains(Role.SuperAdministrator)));
    }
}

internal sealed class InMemorySources : ISourceRepository
{
    public List<DomainSource> Stored { get; } = [];

    public List<DomainSource> Added { get; } = [];

    public Task<DomainSource?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.FirstOrDefault(source => source.Id == id));

    public void Add(DomainSource source) => Added.Add(source);
}

internal sealed class FakeSourceQueries : ISourceQueries
{
    public (DomainSourceStatus? Status, PageRequest Page)? LastList { get; private set; }

    public Dictionary<Guid, SourceDetails> Details { get; } = [];

    public Task<PagedResponse<SourceListItem>> ListAsync(DomainSourceStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        LastList = (status, page);
        return Task.FromResult(new PagedResponse<SourceListItem>([], page.Page, page.PageSize, 0, 0));
    }

    public Task<SourceDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Details.GetValueOrDefault(id));
}

internal sealed class FakeCredentialStore : ISourceCredentialStore
{
    public Dictionary<string, SourceCredential> Credentials { get; } = new(StringComparer.Ordinal);

    public List<string> Lookups { get; } = [];

    public Task<SourceCredential?> FindAsync(string keyId, CancellationToken cancellationToken)
    {
        Lookups.Add(keyId);
        return Task.FromResult(Credentials.GetValueOrDefault(keyId));
    }
}

/// <summary>Knows the sources it was given and counts the lookups.</summary>
internal sealed class FakeSourceDirectory(params Guid[] existing) : ISourceDirectory
{
    public int Lookups { get; private set; }

    /// <summary>The scope and page of each listing.</summary>
    public List<(SourceScope Scope, PageRequest Page)> Listings { get; } = [];

    public Task<IReadOnlySet<Guid>> FindExistingAsync(IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken)
    {
        Lookups++;
        return Task.FromResult<IReadOnlySet<Guid>>(sourceIds.Where(existing.Contains).ToHashSet());
    }

    /// <summary>Lists the known sources inside the scope, named after their position, all active.</summary>
    public Task<PagedResponse<VisibleSource>> ListVisibleAsync(SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        Listings.Add((scope, page));
        List<VisibleSource> visible =
        [
            .. existing.Where(scope.Includes).Select((id, index) => new VisibleSource(id, $"Source {index + 1}", SourceStatus.Active)),
        ];
        return Task.FromResult(new PagedResponse<VisibleSource>(
            [.. visible.Skip(page.Skip).Take(page.PageSize)], page.Page, page.PageSize, visible.Count, page.TotalPages(visible.Count)));
    }
}

/// <summary>Remembers what was asked; returns an empty page, or the stored events that are inside the scope.</summary>
internal sealed class FakeEventQueries : IEventQueries
{
    public List<(EventSearchCriteria Criteria, SourceScope Scope)> Searches { get; } = [];

    public List<StoredEvent> Stored { get; } = [];

    public Task<EventSearchResponse> SearchAsync(EventSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        Searches.Add((criteria, scope));
        return Task.FromResult(new EventSearchResponse(
            new Period(criteria.Period.From, criteria.Period.To), [], criteria.Page.Page, criteria.Page.PageSize, 0, 0, TotalCountCapped: false));
    }

    public Task<StoredEvent?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken) =>
        Task.FromResult(Stored.SingleOrDefault(stored => stored.Event.Id == id && scope.Includes(stored.Event.SourceId)));
}

/// <summary>Incidents kept in memory; records every status change it is asked to store.</summary>
internal sealed class InMemoryIncidents : IIncidentRepository
{
    public Dictionary<Guid, Incident> Items { get; } = [];

    public List<(Incident Incident, IncidentStatusChange Change)> StatusChanges { get; } = [];

    public Incident Add(Incident incident)
    {
        Items[incident.Id] = incident;
        return incident;
    }

    public Task<Incident?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.GetValueOrDefault(id));

    public void AddStatusChange(Incident incident, IncidentStatusChange change) => StatusChanges.Add((incident, change));
}

/// <summary>Answers from <see cref="InMemoryIncidents"/>, honouring the scope; remembers searches.</summary>
internal sealed class FakeIncidentQueries(InMemoryIncidents incidents) : IIncidentQueries
{
    public const string SourceName = "Orders API";

    public List<(IncidentSearchCriteria Criteria, SourceScope Scope)> Searches { get; } = [];

    public List<(Guid Id, PageRequest Page)> PageRequests { get; } = [];

    public Task<PagedResponse<IncidentListItem>> SearchAsync(IncidentSearchCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        Searches.Add((criteria, scope));
        return Task.FromResult(new PagedResponse<IncidentListItem>([], criteria.Page.Page, criteria.Page.PageSize, 0, 0));
    }

    public Task<IncidentDetails?> FindAsync(Guid id, SourceScope scope, CancellationToken cancellationToken) =>
        Task.FromResult(Visible(id, scope) is { } incident ? Details(incident) : null);

    public Task<EventPage?> EventsAsync(Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        PageRequests.Add((incidentId, page));
        return Task.FromResult(Visible(incidentId, scope) is null ? null : new EventPage([], page.Page, page.PageSize, 0, 0, TotalCountCapped: false));
    }

    public Task<PagedResponse<IncidentHistoryItem>?> HistoryAsync(Guid incidentId, SourceScope scope, PageRequest page, CancellationToken cancellationToken)
    {
        PageRequests.Add((incidentId, page));
        return Task.FromResult(Visible(incidentId, scope) is null ? null : new PagedResponse<IncidentHistoryItem>([], page.Page, page.PageSize, 0, 0));
    }

    private Incident? Visible(Guid id, SourceScope scope) =>
        incidents.Items.GetValueOrDefault(id) is { } incident && scope.Includes(incident.SourceId) ? incident : null;

    private static IncidentDetails Details(Incident incident) => new(
        incident.Id,
        incident.Title,
        incident.SourceId,
        SourceName,
        EventMapping.EnvironmentOrNull(incident.Environment),
        IncidentMapping.ExceptionTypeOrNull(incident.ExceptionType),
        incident.Location,
        incident.Endpoint?.Value,
        EventMapping.ToContract(incident.Severity),
        IncidentMapping.ToContract(incident.Status),
        incident.StatusVersion,
        incident.FirstSeenAt,
        incident.LastSeenAt,
        incident.OccurrenceCount,
        incident.LastReviewedAt,
        incident.OccurrencesSinceReview,
        incident.StatusChangedAt,
        StatusChangedBy: null,
        IncidentMapping.AllowedNext(incident.Status));
}

/// <summary>Remembers each summary request and answers with an empty summary of the period.</summary>
internal sealed class FakeMetricsQueries : IMetricsQueries
{
    public List<(MetricsCriteria Criteria, SourceScope Scope)> Requests { get; } = [];

    public Task<MetricsSummary> SummaryAsync(MetricsCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        Requests.Add((criteria, scope));
        return Task.FromResult(new MetricsSummary(
            new Period(criteria.Period.From, criteria.Period.To),
            criteria.Period.To,
            FromCache: false,
            new Dictionary<string, long>(StringComparer.Ordinal),
            [],
            new RequestDuration(null, 0)));
    }
}

/// <summary>Builds details from <see cref="InMemoryPlatformUsers"/>; remembers searches.</summary>
internal sealed class FakeUserQueries(InMemoryPlatformUsers users) : IUserQueries
{
    public List<UserSearchCriteria> Searches { get; } = [];

    public Task<PagedResponse<UserListItem>> ListAsync(UserSearchCriteria criteria, CancellationToken cancellationToken)
    {
        Searches.Add(criteria);
        return Task.FromResult(new PagedResponse<UserListItem>([], criteria.Page.Page, criteria.Page.PageSize, 0, 0));
    }

    public Task<UserDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(users.Stored.FirstOrDefault(user => user.Id == id) is { } user
            ? new UserDetails(
                user.Id,
                user.DisplayName,
                user.Email,
                user.Issuer,
                user.Subject,
                user.IsActive ? global::ObservabilityPlatform.Contracts.Administration.UserStatus.Active : global::ObservabilityPlatform.Contracts.Administration.UserStatus.Disabled,
                UserRoles.Names(user.Roles),
                [.. PlatformPermissions.All.Where(user.Permissions.Contains)],
                user.AllSources,
                [.. user.ExplicitSourceIds.Select(sourceId => new VisibleSource(sourceId, "Source", SourceStatus.Active))],
                user.CreatedAt,
                user.LastSeenAt,
                user.StatusChangedAt,
                user.StatusChangedByUserId)
            : null);
}
