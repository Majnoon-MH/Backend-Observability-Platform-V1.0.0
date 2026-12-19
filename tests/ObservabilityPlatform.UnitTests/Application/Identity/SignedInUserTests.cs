using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class SignedInUserTests
{
    [Fact]
    public void From_CopiesThePersonsAccess_AndTheMfaState()
    {
        var sourceId = TestData.NewId();
        var person = TestData.User("person-1", "Pat Person");
        person.SetRoles([Role.Operator]).IsSuccess.ShouldBeTrue();
        person.SetSourceScope(allSources: false, [sourceId]).IsSuccess.ShouldBeTrue();

        var user = SignedInUser.From(person, mfaAuthenticated: true);

        user.Id.ShouldBe(person.Id);
        user.DisplayName.ShouldBe("Pat Person");
        user.Email.ShouldBe("person-1@example.com");
        user.IsActive.ShouldBeTrue();
        user.Roles.ShouldBe([Role.Operator]);
        user.HasPermission(PlatformPermissions.EventsRead).ShouldBeTrue();
        user.HasPermission(PlatformPermissions.SourcesRead).ShouldBeFalse();
        user.CanAccessSource(sourceId).ShouldBeTrue();
        user.CanAccessSource(TestData.NewId()).ShouldBeFalse();
        user.MfaAuthenticated.ShouldBeTrue();
        user.Reference.ShouldBe(new UserReference(person.Id, "Pat Person"));
        Should.Throw<ArgumentNullException>(() => SignedInUser.From(null!, mfaAuthenticated: false));
    }

    [Fact]
    public void AllSources_GivesAccessToAnySource_AndADisabledPersonIsNotActive()
    {
        var person = TestData.User();
        person.SetSourceScope(allSources: true, []).IsSuccess.ShouldBeTrue();
        person.Disable(TestData.NewId(), TestData.Now).IsSuccess.ShouldBeTrue();

        var user = SignedInUser.From(person, mfaAuthenticated: false);

        user.CanAccessSource(TestData.NewId()).ShouldBeTrue();
        user.IsActive.ShouldBeFalse();
    }

    [Fact]
    public void Me_ListsRolesInRoleOrder_PermissionsInCatalogOrder_AndSourcesSorted()
    {
        var first = new Guid("00000000-0000-0000-0000-000000000001");
        var second = new Guid("00000000-0000-0000-0000-000000000002");
        var roles = new HashSet<Role> { Role.SuperAdministrator, Role.Auditor };
        var user = new SignedInUser
        {
            Id = TestData.NewId(),
            DisplayName = "Pat Person",
            Email = "pat@example.com",
            Status = UserStatus.Active,
            Roles = roles,
            Permissions = PermissionCatalog.For(roles),
            AllSources = false,
            SourceIds = new HashSet<Guid> { second, first },
            MfaAuthenticated = true,
        };

        var me = GetMeHandler.Handle(user);

        me.Id.ShouldBe(user.Id);
        me.DisplayName.ShouldBe("Pat Person");
        me.Email.ShouldBe("pat@example.com");
        me.Roles.ShouldBe(["Auditor", "SuperAdministrator"]);
        me.Permissions.ShouldBe(PlatformPermissions.All.Where(PermissionCatalog.For(roles).Contains));
        me.SourceScope.AllSources.ShouldBeFalse();
        me.SourceScope.SourceIds.ShouldBe([first, second]);
        me.MfaAuthenticated.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => GetMeHandler.Handle(null!));
    }
}
