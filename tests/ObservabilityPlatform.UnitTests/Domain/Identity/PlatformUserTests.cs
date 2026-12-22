using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Identity;

public sealed class PlatformUserTests
{
    private const string Issuer = "http://localhost:8081/realms/observability";
    private static readonly Guid Admin = TestData.Operator.UserId;

    [Fact]
    public void Provision_HasNoRolesAndNoSources()
    {
        var id = TestData.NewId();

        var user = PlatformUser.Provision(id, Issuer, "subject-1", " jane@example.com ", " Jane Doe ", TestData.Now).Value;

        user.Id.ShouldBe(id);
        user.Issuer.ShouldBe(Issuer);
        user.Subject.ShouldBe("subject-1");
        user.Email.ShouldBe("jane@example.com");
        user.DisplayName.ShouldBe("Jane Doe");
        user.Status.ShouldBe(UserStatus.Active);
        user.IsActive.ShouldBeTrue();
        user.AllSources.ShouldBeFalse();
        user.Roles.ShouldBeEmpty();
        user.RoleAssignments.ShouldBeEmpty();
        user.ExplicitSourceIds.ShouldBeEmpty();
        user.SourceAccessGrants.ShouldBeEmpty();
        user.Permissions.ShouldBeEmpty();
        user.CreatedAt.ShouldBe(TestData.Now);
        user.LastSeenAt.ShouldBe(TestData.Now);
        user.StatusChangedAt.ShouldBeNull();
        user.StatusChangedByUserId.ShouldBeNull();
        user.Reference.ShouldBe(new UserReference(id, "Jane Doe"));
        user.CanAccessSource(TestData.NewId()).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Jane", "jane@example.com", "Jane")]
    [InlineData(null, "jane@example.com", "jane@example.com")]
    [InlineData("  ", null, "subject-1")]
    public void Provision_DisplayName_FallsBackToEmailThenSubject(string? displayName, string? email, string expected) =>
        PlatformUser.Provision(TestData.NewId(), Issuer, "subject-1", email, displayName, TestData.Now).Value.DisplayName
            .ShouldBe(expected);

    [Fact]
    public void Provision_LongProfileValues_AreCut()
    {
        var user = PlatformUser.Provision(TestData.NewId(), Issuer, "s", new string('e', 400), new string('d', 300), TestData.Now).Value;

        user.Email!.Length.ShouldBe(PlatformUser.EmailMaxLength);
        user.DisplayName.Length.ShouldBe(PlatformUser.DisplayNameMaxLength);
    }

    [Fact]
    public void Provision_InvalidIdentity_ReportsIssuerAndSubject()
    {
        var error = PlatformUser.Provision(TestData.NewId(), " ", new string('s', 256), null, null, TestData.Now).Error!;

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Flatten().Select(detail => detail.Target).ShouldBe(["issuer", "subject"]);
    }

    [Theory]
    [InlineData(" padded")]
    [InlineData("tab\there")]
    public void Provision_IdentityWithSpacesOrControls_Fails(string subject) =>
        PlatformUser.Provision(TestData.NewId(), Issuer, subject, null, null, TestData.Now).Error!.Target.ShouldBe("subject");

    [Fact]
    public void Provision_IssuerAndSubject_HaveAMaximumLength()
    {
        PlatformUser.Provision(TestData.NewId(), new string('i', 501), "s", null, null, TestData.Now).Error!.Target.ShouldBe("issuer");
        PlatformUser.Provision(TestData.NewId(), new string('i', 500), new string('s', 255), null, null, TestData.Now).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void UpdateProfile_ReportsWhetherSomethingChanged()
    {
        var user = TestData.User(displayName: "Jane");

        user.UpdateProfile(user.Email, "Jane").ShouldBeFalse();
        user.UpdateProfile("new@example.com", "Jane").ShouldBeTrue();
        user.UpdateProfile("new@example.com", "Janet").ShouldBeTrue();
        user.Email.ShouldBe("new@example.com");
        user.DisplayName.ShouldBe("Janet");
    }

    [Fact]
    public void RecordSeen_WritesAtMostOncePerMinute()
    {
        var user = TestData.User();

        user.RecordSeen(TestData.Now.AddSeconds(30)).ShouldBeFalse();
        user.RecordSeen(TestData.Now.AddMinutes(-5)).ShouldBeFalse();
        user.RecordSeen(TestData.Now.AddMinutes(1)).ShouldBeTrue();
        user.LastSeenAt.ShouldBe(TestData.Now.AddMinutes(1));
    }

    [Fact]
    public void SetRoles_ReplacesTheSet_KeepingUnchangedAssignments()
    {
        var user = TestData.User();
        user.SetRoles([Role.Operator, Role.Auditor, Role.Operator]).IsSuccess.ShouldBeTrue();
        var operatorAssignment = user.RoleAssignments.Single(assignment => assignment.Role == Role.Operator);

        user.SetRoles([Role.Operator, Role.Administrator]).IsSuccess.ShouldBeTrue();

        user.Roles.ShouldBe([Role.Operator, Role.Administrator], ignoreOrder: true);
        user.RoleAssignments.ShouldContain(operatorAssignment);
        user.RoleAssignments.Select(assignment => assignment.Role).ShouldBe([Role.Operator, Role.Administrator], "new roles are added in role order");
        user.HasPermission(PlatformPermissions.UsersManage).ShouldBeTrue();
        user.HasPermission(PlatformPermissions.AuditRead).ShouldBeTrue();
        user.HasPermission(PlatformPermissions.UsersManagePrivileged).ShouldBeFalse();

        user.SetRoles([]).IsSuccess.ShouldBeTrue();
        user.Roles.ShouldBeEmpty();
    }

    [Fact]
    public void SetRoles_UndefinedRole_FailsWithoutChanges()
    {
        var user = TestData.User();
        user.SetRoles([Role.Auditor]);

        user.SetRoles([Role.Operator, (Role)9]).Error!.Target.ShouldBe("roles");
        user.Roles.ShouldBe([Role.Auditor]);
        Should.Throw<ArgumentNullException>(() => user.SetRoles(null!));
    }

    [Fact]
    public void SetSourceScope_ExplicitList_LimitsAccess()
    {
        var user = TestData.User();
        var (first, second, third) = (TestData.NewId(), TestData.NewId(), TestData.NewId());
        user.SetSourceScope(allSources: false, [first, second, first]).IsSuccess.ShouldBeTrue();
        var firstGrant = user.SourceAccessGrants.Single(grant => grant.SourceId == first);

        user.SetSourceScope(allSources: false, [first, third]).IsSuccess.ShouldBeTrue();

        user.ExplicitSourceIds.ShouldBe([first, third], ignoreOrder: true);
        user.SourceAccessGrants.ShouldContain(firstGrant);
        user.CanAccessSource(first).ShouldBeTrue();
        user.CanAccessSource(second).ShouldBeFalse();
    }

    [Fact]
    public void SetSourceScope_AllSources_ClearsTheList_AndOpensEverySource()
    {
        var user = TestData.User();
        user.SetSourceScope(allSources: false, [TestData.NewId()]);

        user.SetSourceScope(allSources: true, []).IsSuccess.ShouldBeTrue();

        user.AllSources.ShouldBeTrue();
        user.SourceAccessGrants.ShouldBeEmpty();
        user.CanAccessSource(TestData.NewId()).ShouldBeTrue();
    }

    [Fact]
    public void SetSourceScope_InvalidInput_Fails()
    {
        var user = TestData.User();

        user.SetSourceScope(allSources: true, [TestData.NewId()]).Error!.Target.ShouldBe("sourceIds");
        user.SetSourceScope(allSources: false, [Guid.Empty]).Error!.Target.ShouldBe("sourceIds");
        user.SetSourceScope(allSources: false, Enumerable.Range(0, 1_001).Select(_ => Guid.NewGuid())).Error!.Message
            .ShouldContain("1000");
        user.SetSourceScope(allSources: false, Enumerable.Range(0, 1_000).Select(_ => Guid.NewGuid())).IsSuccess.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => user.SetSourceScope(allSources: false, null!));
    }

    [Fact]
    public void DisableAndEnable_ChangeTheStatus()
    {
        var user = TestData.User();
        var later = TestData.Now.AddHours(1);

        user.Disable(Admin, later).IsSuccess.ShouldBeTrue();
        user.IsActive.ShouldBeFalse();
        user.StatusChangedAt.ShouldBe(later);
        user.StatusChangedByUserId.ShouldBe(Admin);
        user.Disable(Admin, later).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);

        user.Enable(Admin, later).IsSuccess.ShouldBeTrue();
        user.Status.ShouldBe(UserStatus.Active);
        user.Enable(Admin, later).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
    }

    [Fact]
    public void UserReference_RequiresAnIdAndAName_AndCutsLongNames()
    {
        Should.Throw<ArgumentException>(() => new UserReference(Guid.Empty, "x"));
        Should.Throw<ArgumentException>(() => new UserReference(TestData.NewId(), " "));
        new UserReference(TestData.NewId(), new string('n', 300)).DisplayName.Length.ShouldBe(PlatformUser.DisplayNameMaxLength);
    }
}
