using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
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
