using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Identity;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ContractUserStatus = ObservabilityPlatform.Contracts.Administration.UserStatus;
using DomainUserStatus = ObservabilityPlatform.Domain.Identity.UserStatus;

namespace ObservabilityPlatform.IntegrationTests.Administration;

/// <summary>
/// User administration against PostgreSQL (D-060): searching people (typed text matches literally), their details, and
/// the lock that keeps one active SuperAdministrator even when two are demoted at the same moment.
/// </summary>
public sealed class UserAdministrationTests(PostgresServerFixture server)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task People_AreListedByName_AndFoundByPartOfTheirNameOrEmail_WithWildcardsTypedLiterally()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        await ArrangeAsync(database);

        (await NamesAsync(database, new SearchUsersRequest())).ShouldBe(["Alice Admin", "bob_ops", "bobXops", "Carol 100%", "dave"]);
        (await NamesAsync(database, new SearchUsersRequest { Query = "ALI" })).ShouldBe(["Alice Admin"]);
        (await NamesAsync(database, new SearchUsersRequest { Query = "corp.test" })).ShouldBe(["Alice Admin"]);
        (await NamesAsync(database, new SearchUsersRequest { Query = "_ops" })).ShouldBe(["bob_ops"]);
        (await NamesAsync(database, new SearchUsersRequest { Query = "100%" })).ShouldBe(["Carol 100%"]);
        (await NamesAsync(database, new SearchUsersRequest { Status = "Disabled" })).ShouldBe(["Carol 100%"]);
        (await NamesAsync(database, new SearchUsersRequest { Role = "Operator" })).ShouldBe(["Alice Admin", "bob_ops", "bobXops"]);
        var page = await ListAsync(database, new SearchUsersRequest { PageSize = 2, Page = 3 });
        (page.Items.ShouldHaveSingleItem().DisplayName, page.TotalCount, page.TotalPages).ShouldBe(("dave", 5, 3));
    }

    [Fact]
    public async Task Details_ShowRolesPermissionsAndNamedSources()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var (alice, sources) = await ArrangeAsync(database);
        await using var context = database.CreateApplicationDbContext();

        var details = await new UserQueries(context).FindDetailsAsync(alice.Id, Cancel);

        details.ShouldNotBeNull();
        (details.DisplayName, details.Email, details.Status, details.AllSources).ShouldBe(("Alice Admin", "alice@corp.test", ContractUserStatus.Active, false));
        details.Roles.ShouldBe(["Operator", "Administrator"]);
        details.Permissions.ShouldBe([.. PlatformPermissions.All.Where(PermissionCatalog.For([Role.Operator, Role.Administrator]).Contains)]);
        details.Sources.Select(source => source.Name).ShouldBe([.. sources.Select(source => source.Name).Order(StringComparer.OrdinalIgnoreCase)]);
        (details.Issuer, details.Subject).ShouldBe((alice.Issuer, alice.Subject));
        (await new UserQueries(context).FindDetailsAsync(TestData.NewId(), Cancel)).ShouldBeNull();
    }

    /// <summary>
    /// Two SuperAdministrators are demoted at the same moment by two people: one change waits for the other's lock,
    /// then sees that nobody else is left, and is refused. Without the lock both would see "one other" and both succeed.
    /// </summary>
    [Fact]
    public async Task TwoDemotionsAtOnce_LeaveOneActiveSuperAdministrator()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var first = await Seed.SaveAsync(database, User("first", Role.SuperAdministrator), Cancel);
        var second = await Seed.SaveAsync(database, User("second", Role.SuperAdministrator), Cancel);
        var actor = Actor();

        await using var holding = database.CreateApplicationDbContext();
        var holder = new PlatformUserRepository(holding);
        var firstCopy = (await holder.FindByIdAsync(first.Id, Cancel))!;
        (await holder.LockAndCountOtherActiveSuperAdministratorsAsync(first.Id, Cancel)).ShouldBe(1);

        await using var racing = database.CreateApplicationDbContext();
        var other = Handler(racing).HandleAsync(actor, second.Id, new SetUserRolesRequest(["Operator"]), Cancel);
        await WaitUntilSomeoneWaitsForALockAsync(database);
        firstCopy.SetRoles([Role.Operator]).IsSuccess.ShouldBeTrue();
        (await new UnitOfWork(holding).SaveChangesAsync(Cancel)).IsSuccess.ShouldBeTrue();
        var refused = await other;

        refused.Error.ShouldBe(UserErrors.LastSuperAdministrator);
        await using var check = database.CreateApplicationDbContext();
        (await check.PlatformUsers.AsNoTracking().CountAsync(
            user => user.Status == DomainUserStatus.Active && user.RoleAssignments.Any(assignment => assignment.Role == Role.SuperAdministrator), Cancel))
            .ShouldBe(1);
    }

    [Fact]
    public async Task AChange_IsSavedWithItsAuditEntry_ThroughTheRealHandler()
    {
        await using var database = await server.CreateDatabaseAsync(Cancel);
        var target = await Seed.SaveAsync(database, User("target", Role.Operator), Cancel);
        await using var context = database.CreateApplicationDbContext();

        var result = await Handler(context).HandleAsync(Actor(), target.Id, new SetUserRolesRequest(["Auditor"]), Cancel);

        result.Value.Roles.ShouldBe(["Auditor"]);
        await using var check = database.CreateApplicationDbContext();
        (await check.PlatformUsers.AsNoTracking().SingleAsync(user => user.Id == target.Id, Cancel)).Roles.ShouldBe([Role.Auditor]);
        var audit = await check.AuditLog.AsNoTracking().SingleAsync(entry => entry.Action == AuditActions.UserRolesChanged, Cancel);
        (audit.TargetId, audit.Before, audit.After).ShouldBe((target.Id.ToString(), """{"roles": ["Operator"]}""", """{"roles": ["Auditor"]}"""));
    }

    private static async Task<(PlatformUser Alice, List<Domain.Sources.Source> Sources)> ArrangeAsync(TestDatabase database)
    {
        var sources = new List<Domain.Sources.Source>
        {
            await Seed.SaveAsync(database, TestData.Source("zeta Payments"), Cancel),
            await Seed.SaveAsync(database, TestData.Source("Alpha Orders"), Cancel),
        };
        var alice = User("Alice Admin", Role.Operator, Role.Administrator);
        alice.SetSourceScope(false, sources.Select(source => source.Id)).IsSuccess.ShouldBeTrue();
        var carol = User("Carol 100%", Role.Auditor);
        carol.Disable(TestData.NewId(), TestData.Now).IsSuccess.ShouldBeTrue();
        foreach (var user in new[] { User("dave"), carol, alice, User("bobXops", Role.Operator), User("bob_ops", Role.Operator) })
        {
            await Seed.SaveAsync(database, user, Cancel);
        }

        return (alice, sources);
    }

    private static PlatformUser User(string name, params Role[] roles)
    {
        var email = name == "Alice Admin" ? "alice@corp.test" : $"{Guid.NewGuid():N}@example.test";
        var user = PlatformUser.Provision(TestData.NewId(), "https://issuer.test", $"subject-{Guid.NewGuid():N}", email, name, TestData.Now).Value;
        user.SetRoles(roles).IsSuccess.ShouldBeTrue();
        return user;
    }

    private static SignedInUser Actor() => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Sam Superadmin",
        Status = DomainUserStatus.Active,
        Roles = new HashSet<Role> { Role.SuperAdministrator },
        Permissions = PermissionCatalog.For([Role.SuperAdministrator]),
        AllSources = true,
        SourceIds = new HashSet<Guid>(),
        MfaAuthenticated = true,
    };

    private static SetUserRolesHandler Handler(PlatformDbContext context) =>
        new(new PlatformUserRepository(context), new UserQueries(context), new UnitOfWork(context), new AuditTrail(context, NoRequestContext.Instance, TimeProvider.System));

    private static async Task<Contracts.Common.PagedResponse<UserListItem>> ListAsync(TestDatabase database, SearchUsersRequest request)
    {
        await using var context = database.CreateApplicationDbContext();
        return await new UserQueries(context).ListAsync(UserSearchCriteria.Parse(request).Value, Cancel);
    }

    private static async Task<List<string>> NamesAsync(TestDatabase database, SearchUsersRequest request) =>
        [.. (await ListAsync(database, request)).Items.Select(item => item.DisplayName)];

    private static async Task WaitUntilSomeoneWaitsForALockAsync(TestDatabase database)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while ((await Sql.QueryAsync(
                   database.OwnerConnectionString,
                   "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                   Cancel))[0] == "0")
        {
            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException("The second change never waited for the lock.");
            }

            await Task.Delay(20, Cancel);
        }
    }
}
