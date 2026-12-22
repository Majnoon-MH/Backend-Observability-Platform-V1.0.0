using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Application.Audit;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Audit;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;
using ContractUserStatus = ObservabilityPlatform.Contracts.Administration.UserStatus;
using DomainUserStatus = ObservabilityPlatform.Domain.Identity.UserStatus;

namespace ObservabilityPlatform.UnitTests.Application.Administration;

/// <summary>
/// The privilege rules of user administration (spec §5.4–5.5, S10, D-060): nobody changes themselves, only a
/// SuperAdministrator touches admin roles or admins, and one active SuperAdministrator always stays.
/// </summary>
public sealed class PrivilegeRulesTests
{
    private static readonly IReadOnlySet<string> Administrator = PermissionCatalog.For([Role.Administrator]);
    private static readonly IReadOnlySet<string> SuperAdministrator = PermissionCatalog.For([Role.SuperAdministrator]);

    [Theory]
    [InlineData(false, new Role[0], new[] { Role.Operator }, null)]
    [InlineData(false, new[] { Role.Operator }, new[] { Role.Auditor }, null)]
    [InlineData(false, new[] { Role.Operator }, new[] { Role.Operator, Role.Administrator }, "role")]
    [InlineData(false, new[] { Role.Operator }, new[] { Role.SuperAdministrator }, "role")]
    [InlineData(false, new[] { Role.Administrator }, new[] { Role.Administrator, Role.Operator }, "target")]
    [InlineData(false, new[] { Role.SuperAdministrator }, new Role[0], "target")]
    [InlineData(true, new[] { Role.Operator }, new[] { Role.Operator, Role.Administrator }, null)]
    [InlineData(true, new[] { Role.Administrator }, new[] { Role.SuperAdministrator }, null)]
    [InlineData(true, new[] { Role.SuperAdministrator }, new Role[0], null)]
    public void RoleChanges_FollowThePrivilegeRules(bool bySuperAdministrator, Role[] current, Role[] wanted, string? refusal)
    {
        var target = User(current);

        var result = PrivilegeRules.CanSetRoles(TestData.NewId(), bySuperAdministrator ? SuperAdministrator : Administrator, target, wanted.ToHashSet());

        Expected(refusal).ShouldBe(result.IsSuccess ? null : result.Error);
    }

    [Theory]
    [InlineData(false, new Role[0], null)]
    [InlineData(false, new[] { Role.Auditor }, null)]
    [InlineData(false, new[] { Role.Administrator }, "target")]
    [InlineData(false, new[] { Role.Operator, Role.SuperAdministrator }, "target")]
    [InlineData(true, new[] { Role.Administrator }, null)]
    public void OtherChanges_ToAnAdmin_NeedASuperAdministrator(bool bySuperAdministrator, Role[] current, string? refusal)
    {
        var result = PrivilegeRules.CanChange(TestData.NewId(), bySuperAdministrator ? SuperAdministrator : Administrator, User(current));

        Expected(refusal).ShouldBe(result.IsSuccess ? null : result.Error);
    }

    [Fact]
    public void NobodyChangesThemselves_EvenASuperAdministrator()
    {
        var self = User([Role.SuperAdministrator]);

        PrivilegeRules.CanChange(self.Id, SuperAdministrator, self).Error.ShouldBe(PrivilegeRules.SelfChange);
        PrivilegeRules.CanSetRoles(self.Id, SuperAdministrator, self, new HashSet<Role> { Role.SuperAdministrator, Role.Operator })
            .Error.ShouldBe(PrivilegeRules.SelfChange);
        PrivilegeRules.SelfChange.Code.ShouldBe(DomainErrorCodes.Forbidden);
    }

    [Fact]
    public void OnlyTakingAwayAnActiveSuperAdministrator_NeedsAnotherOne()
    {
        var active = User([Role.SuperAdministrator]);
        var disabled = User([Role.SuperAdministrator]);
        disabled.Disable(TestData.NewId(), TestData.Now).IsSuccess.ShouldBeTrue();

        PrivilegeRules.RemovesAnActiveSuperAdministrator(active, newRoles: new HashSet<Role> { Role.Operator }).ShouldBeTrue();
        PrivilegeRules.RemovesAnActiveSuperAdministrator(active, disabling: true).ShouldBeTrue();
        PrivilegeRules.RemovesAnActiveSuperAdministrator(active, newRoles: new HashSet<Role> { Role.SuperAdministrator }).ShouldBeFalse();
        PrivilegeRules.RemovesAnActiveSuperAdministrator(active).ShouldBeFalse();
        PrivilegeRules.RemovesAnActiveSuperAdministrator(disabled, disabling: true).ShouldBeFalse();
        PrivilegeRules.RemovesAnActiveSuperAdministrator(User([Role.Administrator]), disabling: true).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => PrivilegeRules.RemovesAnActiveSuperAdministrator(null!));
        Should.Throw<ArgumentNullException>(() => PrivilegeRules.CanChange(TestData.NewId(), null!, active));
        Should.Throw<ArgumentNullException>(() => PrivilegeRules.CanChange(TestData.NewId(), Administrator, null!));
        Should.Throw<ArgumentNullException>(() => PrivilegeRules.CanSetRoles(TestData.NewId(), Administrator, active, null!));
    }

    internal static PlatformUser User(IEnumerable<Role> roles)
    {
        var user = TestData.User(subject: $"user-{Guid.NewGuid():N}");
        user.SetRoles(roles).IsSuccess.ShouldBeTrue();
        return user;
    }

    private static DomainError? Expected(string? refusal) => refusal switch
    {
        null => null,
        "role" => PrivilegeRules.PrivilegedRole,
        _ => PrivilegeRules.PrivilegedTarget,
    };
}

/// <summary>User changes through their handlers (D-060): rules first, the lock for the last SuperAdministrator, then audit and save.</summary>
public sealed class UserChangeHandlerTests
{
    private readonly InMemoryPlatformUsers _users = new();
    private readonly FakeUserQueries _queries;
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAuditTrail _audit = new();
    private readonly Guid _knownSource = TestData.NewId();

    public UserChangeHandlerTests() => _queries = new FakeUserQueries(_users);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAdministrator_GivesAnOperatorRole_AndItIsAudited()
    {
        var target = Stored([]);
        var admin = Actor(Role.Administrator);

        var result = await RolesHandler().HandleAsync(admin, target.Id, new SetUserRolesRequest([" operator ", "Auditor", "OPERATOR"]), Cancel);

        result.Value.Roles.ShouldBe(["Operator", "Auditor"]);
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        (draft.Action, draft.TargetType, draft.TargetId).ShouldBe((AuditActions.UserRolesChanged, AuditTargets.User, target.Id.ToString()));
        (draft.Before, draft.After).ShouldBe(("""{"roles":[]}""", """{"roles":["Operator","Auditor"]}"""));
        draft.Actor.ShouldBe(AuditActor.ForUser(admin.Reference));
        (_unitOfWork.Saves, _users.Locks).ShouldBe((1, 0));
    }

    [Theory]
    [InlineData(null, "roles")]
    [InlineData(new[] { "Operator", "Owner" }, "roles")]
    [InlineData(new[] { "2" }, "roles")]
    public async Task AnInvalidRoleList_IsExplained_WithoutLookingAnyoneUp(string[]? roles, string target)
    {
        var result = await RolesHandler().HandleAsync(Actor(Role.SuperAdministrator), TestData.NewId(), new SetUserRolesRequest(roles), Cancel);

        result.Error!.Target.ShouldBe(target);
        Nothing();
    }

    [Fact]
    public async Task TheRules_AreApplied_BeforeAnythingChanges()
    {
        var admin = Actor(Role.Administrator);
        var otherAdmin = Stored([Role.Administrator]);
        var operatorUser = Stored([Role.Operator]);
        var self = Stored([Role.Administrator], admin.Id);

        (await RolesHandler().HandleAsync(admin, operatorUser.Id, new SetUserRolesRequest(["Administrator"]), Cancel)).Error.ShouldBe(PrivilegeRules.PrivilegedRole);
        (await RolesHandler().HandleAsync(admin, otherAdmin.Id, new SetUserRolesRequest(["Administrator", "Operator"]), Cancel)).Error.ShouldBe(PrivilegeRules.PrivilegedTarget);
        (await RolesHandler().HandleAsync(admin, self.Id, new SetUserRolesRequest(["Administrator", "Operator"]), Cancel)).Error.ShouldBe(PrivilegeRules.SelfChange);
        (await RolesHandler().HandleAsync(admin, TestData.NewId(), new SetUserRolesRequest(["Operator"]), Cancel)).Error.ShouldBe(UserErrors.UserNotFound);
        Nothing();
        operatorUser.Roles.ShouldBe([Role.Operator]);
    }

    [Fact]
    public async Task TheLastActiveSuperAdministrator_KeepsTheRole_AndStaysEnabled()
    {
        var actor = Actor(Role.SuperAdministrator);
        var last = Stored([Role.SuperAdministrator]);

        var demoted = await RolesHandler().HandleAsync(actor, last.Id, new SetUserRolesRequest(["Operator"]), Cancel);
        var disabled = await StatusHandler().HandleAsync(actor, last.Id, UserStatusChange.Disable, Cancel);

        (demoted.Error, disabled.Error).ShouldBe((UserErrors.LastSuperAdministrator, UserErrors.LastSuperAdministrator));
        _users.Locks.ShouldBe(2);
        (last.IsActive, last.Roles.Contains(Role.SuperAdministrator)).ShouldBe((true, true));
        Nothing(locks: 2);
    }

    [Fact]
    public async Task WithAnotherActiveSuperAdministrator_OneCanStepDown()
    {
        var actor = Actor(Role.SuperAdministrator);
        Stored([Role.SuperAdministrator]);
        var leaving = Stored([Role.SuperAdministrator, Role.Operator]);

        var result = await RolesHandler().HandleAsync(actor, leaving.Id, new SetUserRolesRequest(["Operator"]), Cancel);

        result.Value.Roles.ShouldBe(["Operator"]);
        _users.Locks.ShouldBe(1);
    }

    [Fact]
    public async Task SourceAccess_IsSet_AfterEverySourceIsKnown()
    {
        var target = Stored([Role.Operator]);
        var admin = Actor(Role.Administrator);
        var unknownA = TestData.NewId();
        var unknownB = TestData.NewId();

        var missing = await AccessHandler().HandleAsync(admin, target.Id, new SetUserSourceAccessRequest(null, []), Cancel);
        var unknown = await AccessHandler().HandleAsync(admin, target.Id, new SetUserSourceAccessRequest(false, [_knownSource, unknownB, unknownA]), Cancel);
        var set = await AccessHandler().HandleAsync(admin, target.Id, new SetUserSourceAccessRequest(false, [_knownSource]), Cancel);

        missing.Error!.Target.ShouldBe("allSources");
        unknown.Error!.Flatten().Select(error => error.Message).ShouldBe(
            [.. new[] { unknownA, unknownB }.Order().Select(id => $"The source {id} doesn't exist.")]);
        (set.Value.AllSources, set.Value.Sources.ShouldHaveSingleItem().Id).ShouldBe((false, _knownSource));
        var draft = _audit.Drafts.ShouldHaveSingleItem();
        (draft.Action, draft.Before, draft.After).ShouldBe(
            (AuditActions.UserSourceAccessChanged, """{"allSources":false,"sourceIds":[]}""", $$"""{"allSources":false,"sourceIds":["{{_knownSource}}"]}"""));
    }

    [Fact]
    public async Task SeveralSources_AreAuditedInOneFixedOrder()
    {
        var target = Stored([Role.Operator]);
        Guid[] ordered = [.. new[] { _knownSource, TestData.NewId(), TestData.NewId() }.Order()];
        var handler = new SetUserSourceAccessHandler(_users, _queries, _unitOfWork, _audit, new FakeSourceDirectory(ordered));

        await handler.HandleAsync(Actor(Role.Administrator), target.Id, new SetUserSourceAccessRequest(false, [ordered[2], ordered[0], ordered[1]]), Cancel);

        _audit.Drafts.ShouldHaveSingleItem().After.ShouldBe(
            $$"""{"allSources":false,"sourceIds":["{{ordered[0]}}","{{ordered[1]}}","{{ordered[2]}}"]}""");
    }

    [Fact]
    public async Task EveryoneAndAListAtOnce_IsRefusedByTheDomain()
    {
        var target = Stored([Role.Operator]);

        var result = await AccessHandler().HandleAsync(Actor(Role.Administrator), target.Id, new SetUserSourceAccessRequest(true, [_knownSource]), Cancel);

        result.Error!.Target.ShouldBe("sourceIds");
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task DisableAndEnable_AreRecorded_AndRepeatingOneIsAConflict()
    {
        var target = Stored([Role.Auditor]);
        var admin = Actor(Role.Administrator);

        var disabled = await StatusHandler().HandleAsync(admin, target.Id, UserStatusChange.Disable, Cancel);
        var again = await StatusHandler().HandleAsync(admin, target.Id, UserStatusChange.Disable, Cancel);
        var enabled = await StatusHandler().HandleAsync(admin, target.Id, UserStatusChange.Enable, Cancel);

        disabled.Value.Status.ShouldBe(ContractUserStatus.Disabled);
        again.Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        enabled.Value.Status.ShouldBe(ContractUserStatus.Active);
        _audit.Drafts.Select(draft => (draft.Action, draft.Before, draft.After)).ShouldBe(
        [
            (AuditActions.UserDisabled, """{"status":"Active"}""", """{"status":"Disabled"}"""),
            (AuditActions.UserEnabled, """{"status":"Disabled"}""", """{"status":"Active"}"""),
        ]);
        (target.StatusChangedByUserId, target.StatusChangedAt).ShouldBe((admin.Id, TestData.Now));
    }

    [Fact]
    public async Task AFailedSave_IsTheAnswer()
    {
        var target = Stored([]);
        _unitOfWork.FailNextSaveWith(DomainError.Conflict("busy"));

        (await RolesHandler().HandleAsync(Actor(Role.Administrator), target.Id, new SetUserRolesRequest(["Operator"]), Cancel)).Error!.Message.ShouldBe("busy");
    }

    [Fact]
    public async Task ListsAndDetails_CheckTheirInput()
    {
        var target = Stored([Role.Operator]);

        (await new GetUserHandler(_queries).HandleAsync(target.Id, Cancel)).Value.Id.ShouldBe(target.Id);
        (await new GetUserHandler(_queries).HandleAsync(TestData.NewId(), Cancel)).Error.ShouldBe(UserErrors.UserNotFound);
        (await new ListUsersHandler(_queries).HandleAsync(new SearchUsersRequest { Query = " jane ", Status = "disabled", Role = "auditor" }, Cancel)).IsSuccess.ShouldBeTrue();
        var criteria = _queries.Searches.ShouldHaveSingleItem();
        (criteria.Query, criteria.Status, criteria.Role).ShouldBe(("jane", DomainUserStatus.Disabled, Role.Auditor));
        var invalid = await new ListUsersHandler(_queries).HandleAsync(
            new SearchUsersRequest { Query = new string('q', 201), Status = "Gone", Role = "Owner", Page = 0 }, Cancel);
        invalid.Error!.Flatten().Select(error => error.Target).ShouldBe(["query", "status", "role", "page"]);
        UserSearchCriteria.Parse(new SearchUsersRequest { Query = new string('q', UserSearchCriteria.QueryMaxLength) }).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheHandlersRejectMissingArguments()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => RolesHandler().HandleAsync(null!, TestData.NewId(), new SetUserRolesRequest([]), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => RolesHandler().HandleAsync(Actor(Role.Administrator), TestData.NewId(), null!, Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => AccessHandler().HandleAsync(null!, TestData.NewId(), new SetUserSourceAccessRequest(true, null), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => AccessHandler().HandleAsync(Actor(Role.Administrator), TestData.NewId(), null!, Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => StatusHandler().HandleAsync(null!, TestData.NewId(), UserStatusChange.Enable, Cancel));
        Should.Throw<ArgumentNullException>(() => UserSearchCriteria.Parse(null!));
        UserRoles.TryParse(null, out _).ShouldBeFalse();
    }

    private SetUserRolesHandler RolesHandler() => new(_users, _queries, _unitOfWork, _audit);

    private SetUserSourceAccessHandler AccessHandler() => new(_users, _queries, _unitOfWork, _audit, new FakeSourceDirectory(_knownSource));

    private ChangeUserStatusHandler StatusHandler() => new(_users, _queries, _unitOfWork, _audit, new FakeTimeProvider(TestData.Now));

    private PlatformUser Stored(IEnumerable<Role> roles, Guid? id = null)
    {
        var user = PlatformUser.Provision(id ?? TestData.NewId(), "https://issuer.test", $"subject-{Guid.NewGuid():N}", null, "Jane Doe", TestData.Now).Value;
        user.SetRoles(roles).IsSuccess.ShouldBeTrue();
        _users.Stored.Add(user);
        return user;
    }

    private void Nothing(int locks = 0)
    {
        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
        _users.Locks.ShouldBe(locks);
    }

    private static SignedInUser Actor(Role role) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Ada Admin",
        Status = DomainUserStatus.Active,
        Roles = new HashSet<Role> { role },
        Permissions = PermissionCatalog.For([role]),
        AllSources = false,
        SourceIds = new HashSet<Guid>(),
        MfaAuthenticated = true,
    };
}

/// <summary>Reading audit and security searches (D-061): known values only, every problem explained.</summary>
public sealed class AuditCriteriaTests
{
    [Fact]
    public void AnAuditSearch_ReadsEveryFilter_IgnoringCase()
    {
        var criteria = AuditSearchCriteria.Parse(new SearchAuditRequest
        {
            Categories = ["security", "Incident"],
            Actions = ["USER.ROLES_CHANGED"],
            ActorId = " key-1 ",
            TargetType = "User",
            TargetId = " 42 ",
            Page = 2,
        }, TestData.Now).Value;

        criteria.Categories.ShouldBe([AuditCategory.Security, AuditCategory.Incident], ignoreOrder: true);
        criteria.Actions.ShouldBe([AuditActions.UserRolesChanged]);
        (criteria.ActorId, criteria.TargetType, criteria.TargetId, criteria.Page.Page).ShouldBe(("key-1", AuditTargets.User, "42", 2));
        criteria.Period.To.ShouldBe(TestData.Now);
    }

    [Fact]
    public void AnAuditSearch_ExplainsEveryProblem()
    {
        var errors = AuditSearchCriteria.Parse(new SearchAuditRequest
        {
            From = "yesterday",
            Categories = ["Billing"],
            Actions = ["user.deleted"],
            ActorId = new string('a', 129),
            TargetId = "7",
            PageSize = 0,
        }, TestData.Now).Error!.Flatten();

        errors.Select(error => error.Target).ShouldBe(["from", "category", "action", "actorId", "targetType", "pageSize"]);
        AuditSearchCriteria.Parse(new SearchAuditRequest { ActorId = new string('a', AuditEntry.TargetIdMaxLength) }, TestData.Now).IsSuccess.ShouldBeTrue();
        AuditSearchCriteria.Parse(new SearchAuditRequest { TargetType = "invoice" }, TestData.Now).Error!.Message
            .ShouldBe("targetType must be one of incident, source, source_key, user, endpoint.");
        Should.Throw<ArgumentNullException>(() => AuditSearchCriteria.Parse(null!, TestData.Now));
    }

    [Fact]
    public void ASecuritySearch_AcceptsOnlySecurityActions()
    {
        SecurityActivityCriteria.Parse(new SecurityActivityRequest { Actions = ["security.access_denied"] }, TestData.Now)
            .Value.Actions.ShouldBe([AuditActions.AccessDenied]);
        SecurityActivityCriteria.Parse(new SecurityActivityRequest { Actions = ["user.disabled"] }, TestData.Now)
            .Error!.Target.ShouldBe("action");
        SecurityActivityCriteria.Parse(new SecurityActivityRequest { From = "2026-11-01T00:00:00Z", To = "2026-12-19T00:00:00Z" }, TestData.Now)
            .Error!.Target.ShouldBe("to");
        AuditQueryValues.SecurityActions.ShouldBe(
            [AuditActions.AuthenticationFailed, AuditActions.AccessDenied, AuditActions.MfaRequired, AuditActions.RateLimited]);
        Should.Throw<ArgumentNullException>(() => SecurityActivityCriteria.Parse(null!, TestData.Now));
        Should.Throw<ArgumentNullException>(() => AuditQueryValues.ReadPeriod(null!, null, null, TestData.Now));
    }

    [Fact]
    public async Task TheHandlers_SearchOnlyWithCheckedCriteria()
    {
        var queries = new FakeAuditQueries();
        var time = new FakeTimeProvider(TestData.Now);
        var search = new SearchAuditHandler(queries, time);
        var activity = new SecurityActivityHandler(queries, time);
        var cancel = TestContext.Current.CancellationToken;

        (await search.HandleAsync(new SearchAuditRequest { PageSize = 0 }, cancel)).Error!.Target.ShouldBe("pageSize");
        (await activity.HandleAsync(new SecurityActivityRequest { PageSize = 0 }, cancel)).Error!.Target.ShouldBe("pageSize");
        (queries.Searches.Count, queries.Activities.Count).ShouldBe((0, 0));

        (await search.HandleAsync(new SearchAuditRequest { Page = 2 }, cancel)).Value.Page.ShouldBe(2);
        (await activity.HandleAsync(new SecurityActivityRequest { Page = 3 }, cancel)).Value.Page.ShouldBe(3);
        queries.Searches.ShouldHaveSingleItem().Period.To.ShouldBe(TestData.Now);
        queries.Activities.ShouldHaveSingleItem().Period.To.ShouldBe(TestData.Now);
    }

    /// <summary>Remembers the checked criteria and answers with an empty page.</summary>
    private sealed class FakeAuditQueries : IAuditQueries
    {
        public List<AuditSearchCriteria> Searches { get; } = [];

        public List<SecurityActivityCriteria> Activities { get; } = [];

        public Task<AuditSearchResponse> SearchAsync(AuditSearchCriteria criteria, CancellationToken cancellationToken)
        {
            Searches.Add(criteria);
            return Task.FromResult(new AuditSearchResponse(
                new Period(criteria.Period.From, criteria.Period.To), [], criteria.Page.Page, criteria.Page.PageSize, 0, 0, TotalCountCapped: false));
        }

        public Task<SecurityActivityResponse> SecurityActivityAsync(SecurityActivityCriteria criteria, CancellationToken cancellationToken)
        {
            Activities.Add(criteria);
            return Task.FromResult(new SecurityActivityResponse(
                new Period(criteria.Period.From, criteria.Period.To), new Dictionary<string, long>(StringComparer.Ordinal), [], [], [],
                criteria.Page.Page, criteria.Page.PageSize, 0, 0, TotalCountCapped: false));
        }
    }
}
