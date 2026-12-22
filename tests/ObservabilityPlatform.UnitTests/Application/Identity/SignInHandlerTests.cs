using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class SignInHandlerTests
{
    private const string Issuer = "http://localhost:8081/realms/observability";

    private readonly InMemoryPlatformUsers _users = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAuditTrail _audit = new();
    private readonly BootstrapOptions _bootstrap = new();
    private readonly FakeTimeProvider _time = new(TestData.Now);

    [Fact]
    public async Task FirstSignIn_ProvisionsThePersonWithoutRoles_AndAuditsIt()
    {
        var result = await SignInAsync(Identity(mfa: true));

        var user = result.Value;
        user.DisplayName.ShouldBe("Pat Person");
        user.Email.ShouldBe("person-1@example.com");
        user.Roles.ShouldBeEmpty();
        user.Permissions.ShouldBeEmpty();
        user.AllSources.ShouldBeFalse();
        user.MfaAuthenticated.ShouldBeTrue();
        _users.Added.ShouldHaveSingleItem().Id.ShouldBe(user.Id);
        _unitOfWork.Saves.ShouldBe(1);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Action.ShouldBe(AuditActions.UserProvisioned);
        draft.Actor.ShouldBe(AuditActor.ForUser(new UserReference(user.Id, "Pat Person")));
        draft.TargetType.ShouldBe(AuditTargets.User);
        draft.TargetId.ShouldBe(user.Id.ToString());
        draft.Note.ShouldBeNull();
        draft.After.ShouldBe("{\"displayName\":\"Pat Person\",\"roles\":[],\"allSources\":false,\"sourceIds\":[]}");
    }

    [Fact]
    public async Task FirstSignIn_OfABootstrapUser_AppliesTheConfiguredAccess_AndSaysSo()
    {
        var sourceId = TestData.NewId();
        var otherId = TestData.NewId();
        _bootstrap.Users.Add(new BootstrapUser { Subject = "person-1", Roles = { Role.Auditor, Role.Operator }, SourceIds = { otherId, sourceId } });

        var user = (await SignInAsync(Identity())).Value;

        user.Roles.ShouldBe([Role.Operator, Role.Auditor], ignoreOrder: true);
        user.SourceIds.ShouldBe([sourceId, otherId], ignoreOrder: true);
        user.AllSources.ShouldBeFalse();
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        draft.Note!.ShouldContain("Bootstrap:Users");
        var ordered = new[] { sourceId, otherId }.Order().ToArray();
        draft.After.ShouldBe(
            $$"""{"displayName":"Pat Person","roles":["Operator","Auditor"],"allSources":false,"sourceIds":["{{ordered[0]}}","{{ordered[1]}}"]}""");
    }

    [Fact]
    public async Task FirstSignIn_OfTheConfiguredSuperAdministrator_GrantsIt_WhenNoneIsActive()
    {
        _bootstrap.SuperAdministratorSubject = "person-1";

        var user = (await SignInAsync(Identity())).Value;

        user.Roles.ShouldBe([Role.SuperAdministrator]);
        user.AllSources.ShouldBeTrue();
        _audit.Drafts.Select(draft => draft.Action).ShouldBe([AuditActions.UserProvisioned, AuditActions.BootstrapSuperAdministratorApplied]);
        var applied = _audit.Drafts[1];
        applied.Actor.ShouldBe(AuditActor.System);
        applied.TargetId.ShouldBe(user.Id.ToString());
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task TheConfiguredSuperAdministrator_IsNotGranted_WhileAnotherIsActive()
    {
        var existing = TestData.User("root-0", issuer: Issuer);
        existing.SetRoles([Role.SuperAdministrator]).IsSuccess.ShouldBeTrue();
        _users.Stored.Add(existing);
        _bootstrap.SuperAdministratorSubject = "person-1";

        var user = (await SignInAsync(Identity())).Value;

        user.Roles.ShouldBeEmpty();
        _audit.Drafts.ShouldHaveSingleItem().Action.ShouldBe(AuditActions.UserProvisioned);
    }

    [Fact]
    public async Task AnIdentityThatCantBeStored_IsRefused_AndNothingIsSaved()
    {
        var result = await SignInAsync(Identity(subject: new string('s', PlatformUser.SubjectMaxLength + 1)));

        result.IsFailure.ShouldBeTrue();
        result.Error!.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        _users.Added.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
        _audit.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task AProvisioningConflict_UsesThePersonStoredByTheOtherRequest()
    {
        var winner = TestData.User("person-1", issuer: Issuer);
        _unitOfWork.FailNextSaveWith(DomainError.Conflict("Already exists."));
        _unitOfWork.OnSave = () => _users.Stored.Add(winner);

        var user = (await SignInAsync(Identity())).Value;

        user.Id.ShouldBe(winner.Id);
        _unitOfWork.Discards.ShouldBe(1);
    }

    [Fact]
    public async Task AProvisioningSaveThatFailsForAnotherReason_IsReturned()
    {
        _unitOfWork.FailNextSaveWith(new DomainError(DomainErrorCodes.ConcurrencyConflict, "Changed."));

        var result = await SignInAsync(Identity());

        result.Error!.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);
    }

    [Fact]
    public async Task AConflictWithNobodyToReload_IsAProgrammingError()
    {
        _unitOfWork.FailNextSaveWith(DomainError.Conflict("Already exists."));

        await Should.ThrowAsync<InvalidOperationException>(() => SignInAsync(Identity()));
    }

    [Fact]
    public async Task AKnownPerson_SeenWithinTheInterval_IsNotSaved()
    {
        var stored = StoreKnownPerson();
        _time.Advance(PlatformUser.SeenInterval - TimeSpan.FromSeconds(1));

        var user = (await SignInAsync(Identity(mfa: true))).Value;

        user.Id.ShouldBe(stored.Id);
        user.MfaAuthenticated.ShouldBeTrue();
        _unitOfWork.Saves.ShouldBe(0);
        _audit.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task AKnownPerson_SeenAfterTheInterval_IsSaved_WithoutAnAuditEntry()
    {
        var stored = StoreKnownPerson();
        _time.Advance(PlatformUser.SeenInterval);

        await SignInAsync(Identity());

        stored.LastSeenAt.ShouldBe(_time.GetUtcNow());
        _unitOfWork.Saves.ShouldBe(1);
        _audit.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task AProfileChangeInTheToken_IsSaved()
    {
        StoreKnownPerson();

        var user = (await SignInAsync(Identity(name: "Pat Renamed"))).Value;

        user.DisplayName.ShouldBe("Pat Renamed");
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task AProfileChange_TogetherWithALaterVisit_IsSavedOnce()
    {
        var stored = StoreKnownPerson();
        _time.Advance(PlatformUser.SeenInterval);

        await SignInAsync(Identity(name: "Pat Renamed"));

        (stored.DisplayName, stored.LastSeenAt).ShouldBe(("Pat Renamed", _time.GetUtcNow()));
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task AKnownPerson_WhoIsTheConfiguredSuperAdministrator_IsGrantedIt_WhenNoneIsActive()
    {
        StoreKnownPerson();
        _bootstrap.SuperAdministratorSubject = "person-1";

        var user = (await SignInAsync(Identity())).Value;

        user.Roles.ShouldBe([Role.SuperAdministrator]);
        _audit.Drafts.ShouldHaveSingleItem().Action.ShouldBe(AuditActions.BootstrapSuperAdministratorApplied);
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task AKnownPerson_WhoAlreadyIsSuperAdministrator_IsLeftAlone()
    {
        var stored = StoreKnownPerson();
        stored.SetRoles([Role.SuperAdministrator]).IsSuccess.ShouldBeTrue();
        _bootstrap.SuperAdministratorSubject = "person-1";

        await SignInAsync(Identity());

        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task ADisabledPerson_IsNeverGrantedTheBootstrapRole_AndIsReturnedAsDisabled()
    {
        var stored = StoreKnownPerson();
        stored.Disable(TestData.NewId(), TestData.Now).IsSuccess.ShouldBeTrue();
        _bootstrap.SuperAdministratorSubject = "person-1";

        var user = (await SignInAsync(Identity())).Value;

        user.IsActive.ShouldBeFalse();
        user.Roles.ShouldBeEmpty();
        _audit.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARefreshConflict_ReloadsThePerson()
    {
        var stored = StoreKnownPerson();
        _time.Advance(PlatformUser.SeenInterval);
        _unitOfWork.FailNextSaveWith(DomainError.Conflict("Parallel grant."));

        var user = (await SignInAsync(Identity())).Value;

        user.Id.ShouldBe(stored.Id);
        _unitOfWork.Discards.ShouldBe(1);
    }

    [Fact]
    public async Task ARefreshThatFailsForAnotherReason_IsAProgrammingError()
    {
        StoreKnownPerson();
        _time.Advance(PlatformUser.SeenInterval);
        _unitOfWork.FailNextSaveWith(new DomainError(DomainErrorCodes.ConcurrencyConflict, "Changed."));

        await Should.ThrowAsync<InvalidOperationException>(() => SignInAsync(Identity()));
    }

    [Fact]
    public async Task AnInvalidBootstrapRole_IsAProgrammingError()
    {
        _bootstrap.Users.Add(new BootstrapUser { Subject = "person-1", AllSources = true, SourceIds = { TestData.NewId() } });

        await Should.ThrowAsync<InvalidOperationException>(() => SignInAsync(Identity()));
    }

    private static SignInIdentity Identity(string subject = "person-1", bool mfa = false, string? name = "Pat Person") =>
        new(Issuer, subject, $"{subject}@example.com", name, mfa);

    private PlatformUser StoreKnownPerson()
    {
        var user = TestData.User("person-1", "Pat Person", Issuer);
        _users.Stored.Add(user);
        return user;
    }

    private Task<ObservabilityPlatform.Domain.Common.Result<SignedInUser>> SignInAsync(SignInIdentity identity) =>
        new SignInHandler(_users, _unitOfWork, _audit, _bootstrap, _time).HandleAsync(identity, TestContext.Current.CancellationToken);
}
