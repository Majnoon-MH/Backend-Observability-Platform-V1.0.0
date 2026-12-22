using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;
using DomainSource = ObservabilityPlatform.Domain.Sources.Source;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.UnitTests.Application.Administration;

public sealed class SourceHandlerTests
{
    private static readonly SignedInUser Admin = new()
    {
        Id = TestData.NewId(),
        DisplayName = "Ada Admin",
        Status = global::ObservabilityPlatform.Domain.Identity.UserStatus.Active,
        Roles = new HashSet<Role> { Role.Administrator },
        Permissions = PermissionCatalog.For([Role.Administrator]),
        AllSources = false,
        SourceIds = new HashSet<Guid>(),
        MfaAuthenticated = true,
    };

    private static readonly DomainError SaveFailure = DomainError.Conflict("A source with this name already exists.");

    private readonly InMemorySources _sources = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAuditTrail _audit = new();
    private readonly FakeTimeProvider _time = new(TestData.Now.AddMinutes(5));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_AddsAnActiveSource_AndAuditsIt()
    {
        var result = await new RegisterSourceHandler(_sources, _unitOfWork, _audit, _time)
            .HandleAsync(Admin, new RegisterSourceRequest(" Orders API ", "Takes orders."), Cancel);

        var details = result.Value;
        details.Name.ShouldBe("Orders API");
        details.Status.ShouldBe(SourceStatus.Active);
        details.CreatedAt.ShouldBe(_time.GetUtcNow());
        details.CreatedByUserId.ShouldBe(Admin.Id);
        _sources.Added.ShouldHaveSingleItem().Id.ShouldBe(details.Id);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Action.ShouldBe(AuditActions.SourceRegistered);
        draft.Actor.ShouldBe(AuditActor.ForUser(Admin.Reference));
        draft.TargetType.ShouldBe(AuditTargets.Source);
        draft.TargetId.ShouldBe(details.Id.ToString());
        draft.After.ShouldBe("{\"name\":\"Orders API\",\"description\":\"Takes orders.\",\"status\":\"Active\"}");
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Register_WithInvalidInput_ChangesNothing()
    {
        var result = await new RegisterSourceHandler(_sources, _unitOfWork, _audit, _time)
            .HandleAsync(Admin, new RegisterSourceRequest(null, new string('d', 501)), Cancel);

        result.Error!.Flatten().Select(error => error.Target).ShouldBe(["name", "description"]);
        _sources.Added.ShouldBeEmpty();
        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Register_ReturnsAFailedSave()
    {
        _unitOfWork.FailNextSaveWith(SaveFailure);

        var result = await new RegisterSourceHandler(_sources, _unitOfWork, _audit, _time)
            .HandleAsync(Admin, new RegisterSourceRequest("Orders", null), Cancel);

        result.Error.ShouldBe(SaveFailure);
    }

    [Theory]
    [InlineData(SourceStatusChange.Disable, DomainSourceStatus.Active, SourceStatus.Disabled, AuditActions.SourceDisabled)]
    [InlineData(SourceStatusChange.Enable, DomainSourceStatus.Disabled, SourceStatus.Active, AuditActions.SourceEnabled)]
    public async Task ChangeStatus_AppliesTheChange_AndAuditsBeforeAndAfter(
        SourceStatusChange change, DomainSourceStatus from, SourceStatus to, string action)
    {
        var source = StoreSource();
        if (from == DomainSourceStatus.Disabled)
        {
            source.Disable(Admin.Id, TestData.Now).IsSuccess.ShouldBeTrue();
        }

        var details = (await ChangeStatusAsync(source.Id, change)).Value;

        details.Status.ShouldBe(to);
        details.StatusChangedByUserId.ShouldBe(Admin.Id);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Action.ShouldBe(action);
        draft.Before.ShouldBe($"{{\"status\":\"{from}\"}}");
        draft.After.ShouldBe($"{{\"status\":\"{to}\"}}");
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Revoke_RevokesEveryKey_AndCountsThemInTheAudit()
    {
        var source = StoreSource();
        TestData.AddKey(source, "key1");
        TestData.AddKey(source, "key2");

        var details = (await ChangeStatusAsync(source.Id, SourceStatusChange.Revoke)).Value;

        details.Status.ShouldBe(SourceStatus.Revoked);
        details.Keys.ShouldAllBe(key => key.Status == SourceKeyStatus.Revoked);
        _audit.Drafts.ShouldHaveSingleItem().After.ShouldBe("{\"status\":\"Revoked\",\"revokedKeys\":2}");
    }

    [Fact]
    public async Task ChangeStatus_RefusesUnknownSourcesAndInvalidTransitions_WithoutSaving()
    {
        var source = StoreSource();

        (await ChangeStatusAsync(TestData.NewId(), SourceStatusChange.Disable)).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);
        (await ChangeStatusAsync(source.Id, SourceStatusChange.Enable)).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ChangeStatusAsync(source.Id, (SourceStatusChange)99));
        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task ChangeStatus_ReturnsAFailedSave()
    {
        var source = StoreSource();
        _unitOfWork.FailNextSaveWith(SaveFailure);

        (await ChangeStatusAsync(source.Id, SourceStatusChange.Disable)).Error.ShouldBe(SaveFailure);
    }

    [Fact]
    public async Task CreateKey_ReturnsTheFullKeyOnce_StoringOnlyItsHash_AndAuditsWithoutTheSecret()
    {
        var source = StoreSource();
        var expiresAt = _time.GetUtcNow().AddDays(1);

        var created = (await CreateKeyAsync(source.Id, new CreateSourceKeyRequest("ci", expiresAt))).Value;

        ApiKeyFormat.TryParse(created.ApiKey, out var keyId, out var secret).ShouldBeTrue();
        keyId.ShouldBe(created.KeyId);
        created.Label.ShouldBe("ci");
        created.ExpiresAt.ShouldBe(expiresAt);
        created.CreatedAt.ShouldBe(_time.GetUtcNow());
        var stored = source.Keys.ShouldHaveSingleItem();
        stored.Id.ShouldBe(created.Id);
        stored.SecretHashMatches(ApiKeyFormat.HashSecret(secret)).ShouldBeTrue();
        stored.CreatedByUserId.ShouldBe(Admin.Id);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Action.ShouldBe(AuditActions.SourceKeyCreated);
        draft.TargetType.ShouldBe(AuditTargets.SourceKey);
        draft.TargetId.ShouldBe(created.Id.ToString());
        draft.After!.ShouldNotContain(secret);
        using var after = JsonDocument.Parse(draft.After!);
        after.RootElement.GetProperty("keyId").GetString().ShouldBe(created.KeyId);
        after.RootElement.GetProperty("sourceId").GetGuid().ShouldBe(source.Id);
    }

    [Fact]
    public async Task CreateKey_RefusesUnknownSources_RevokedSources_AndInvalidInput()
    {
        var revoked = StoreSource();
        revoked.Revoke(Admin.Id, TestData.Now).IsSuccess.ShouldBeTrue();
        var active = StoreSource();

        (await CreateKeyAsync(TestData.NewId(), new CreateSourceKeyRequest(null, null))).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);
        (await CreateKeyAsync(revoked.Id, new CreateSourceKeyRequest(null, null))).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        (await CreateKeyAsync(active.Id, new CreateSourceKeyRequest(null, TestData.Now))).Error!.Target.ShouldBe("expiresAt");
        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task CreateKey_ReturnsAFailedSave()
    {
        var source = StoreSource();
        _unitOfWork.FailNextSaveWith(SaveFailure);

        (await CreateKeyAsync(source.Id, new CreateSourceKeyRequest(null, null))).Error.ShouldBe(SaveFailure);
    }

    [Fact]
    public async Task RevokeKey_RevokesIt_AndAuditsIt()
    {
        var source = StoreSource();
        var key = TestData.AddKey(source, "key1");

        var details = (await RevokeKeyAsync(source.Id, key.Id)).Value;

        details.Keys.ShouldHaveSingleItem().Status.ShouldBe(SourceKeyStatus.Revoked);
        key.RevokedByUserId.ShouldBe(Admin.Id);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Action.ShouldBe(AuditActions.SourceKeyRevoked);
        draft.TargetId.ShouldBe(key.Id.ToString());
        draft.After!.ShouldContain("\"keyId\":\"key1\"");
    }

    [Fact]
    public async Task RevokeKey_RefusesUnknownSourcesAndKeys_AndKeysAlreadyRevoked()
    {
        var source = StoreSource();
        var key = TestData.AddKey(source, "key1");
        source.RevokeKey(key.Id, Admin.Id, TestData.Now).IsSuccess.ShouldBeTrue();

        (await RevokeKeyAsync(TestData.NewId(), key.Id)).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);
        (await RevokeKeyAsync(source.Id, TestData.NewId())).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);
        (await RevokeKeyAsync(source.Id, key.Id)).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task RevokeKey_ReturnsAFailedSave()
    {
        var source = StoreSource();
        var key = TestData.AddKey(source, "key1");
        _unitOfWork.FailNextSaveWith(SaveFailure);

        (await RevokeKeyAsync(source.Id, key.Id)).Error.ShouldBe(SaveFailure);
    }

    [Fact]
    public async Task List_ValidatesPaging_AndPassesTheStatusFilter()
    {
        var queries = new FakeSourceQueries();
        var handler = new ListSourcesHandler(queries);

        (await handler.HandleAsync(null, 0, null, Cancel)).Error!.Target.ShouldBe("page");
        queries.LastList.ShouldBeNull();

        (await handler.HandleAsync(SourceStatus.Disabled, 2, 10, Cancel)).IsSuccess.ShouldBeTrue();
        queries.LastList!.Value.Status.ShouldBe(DomainSourceStatus.Disabled);
        queries.LastList!.Value.Page.Skip.ShouldBe(10);

        (await handler.HandleAsync(null, null, null, Cancel)).Value.PageSize.ShouldBe(50);
        queries.LastList!.Value.Status.ShouldBeNull();
    }

    [Fact]
    public async Task Get_ReturnsTheDetails_OrNotFound()
    {
        var queries = new FakeSourceQueries();
        var source = StoreSource();
        queries.Details[source.Id] = SourceMapping.ToDetails(source, TestData.Now);
        var handler = new GetSourceHandler(queries);

        (await handler.HandleAsync(source.Id, Cancel)).Value.Id.ShouldBe(source.Id);
        (await handler.HandleAsync(TestData.NewId(), Cancel)).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);
    }

    [Fact]
    public void Mapping_CoversEveryStatus_InBothDirections_AndTheContractUsesTheDomainNames()
    {
        Enum.GetNames<SourceStatus>().ShouldBe(Enum.GetNames<DomainSourceStatus>());
        foreach (var status in Enum.GetValues<DomainSourceStatus>())
        {
            SourceMapping.ToDomain(SourceMapping.ToContract(status)).ShouldBe(status);
            SourceMapping.ToContract(status).ToString().ShouldBe(status.ToString());
        }

        Should.Throw<ArgumentOutOfRangeException>(() => SourceMapping.ToContract((DomainSourceStatus)99));
        Should.Throw<ArgumentOutOfRangeException>(() => SourceMapping.ToDomain((SourceStatus)99));
    }

    [Fact]
    public void KeyStatus_IsRevoked_ThenExpired_ThenActive()
    {
        var source = StoreSource();
        var active = TestData.AddKey(source, "active1");
        var expiring = TestData.AddKey(source, "expiring1", expiresAt: TestData.Now.AddMinutes(1));
        var revoked = TestData.AddKey(source, "revoked1", expiresAt: TestData.Now.AddMinutes(1));
        source.RevokeKey(revoked.Id, Admin.Id, TestData.Now).IsSuccess.ShouldBeTrue();
        var later = TestData.Now.AddMinutes(2);

        SourceMapping.KeyStatus(active, later).ShouldBe(SourceKeyStatus.Active);
        SourceMapping.KeyStatus(expiring, later).ShouldBe(SourceKeyStatus.Expired);
        SourceMapping.KeyStatus(expiring, TestData.Now).ShouldBe(SourceKeyStatus.Active);
        SourceMapping.KeyStatus(revoked, later).ShouldBe(SourceKeyStatus.Revoked);
        Should.Throw<ArgumentNullException>(() => SourceMapping.KeyStatus(null!, later));
        Should.Throw<ArgumentNullException>(() => SourceMapping.ToDetails(null!, later));
    }

    [Fact]
    public void Details_ListKeysNewestFirst()
    {
        var source = StoreSource();
        var older = TestData.AddKey(source, "bbb");
        var sameTime = TestData.AddKey(source, "aaa");
        var newer = source.AddKey(TestData.NewId(), "ccc", TestData.SecretHash(), null, null, Admin.Id, TestData.Now.AddMinutes(1)).Value;

        SourceMapping.ToDetails(source, TestData.Now).Keys.Select(key => key.Id).ShouldBe([newer.Id, sameTime.Id, older.Id]);
    }

    private DomainSource StoreSource()
    {
        var source = TestData.Source(name: "Source " + Guid.NewGuid().ToString("N")[..8]);
        _sources.Stored.Add(source);
        return source;
    }

    private Task<ObservabilityPlatform.Domain.Common.Result<SourceDetails>> ChangeStatusAsync(Guid id, SourceStatusChange change) =>
        new ChangeSourceStatusHandler(_sources, _unitOfWork, _audit, _time).HandleAsync(Admin, id, change, Cancel);

    private Task<ObservabilityPlatform.Domain.Common.Result<CreatedSourceKey>> CreateKeyAsync(Guid id, CreateSourceKeyRequest request) =>
        new CreateSourceKeyHandler(_sources, _unitOfWork, _audit, _time).HandleAsync(Admin, id, request, Cancel);

    private Task<ObservabilityPlatform.Domain.Common.Result<SourceDetails>> RevokeKeyAsync(Guid id, Guid keyId) =>
        new RevokeSourceKeyHandler(_sources, _unitOfWork, _audit, _time).HandleAsync(Admin, id, keyId, Cancel);
}
