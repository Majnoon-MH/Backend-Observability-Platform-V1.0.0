using System.Net;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Identity;

/// <summary><c>GET /me</c>, provisioning on first sign-in, bootstrap and disabled accounts (ARCHITECTURE section 9.1).</summary>
public sealed class MeTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Me_DescribesTheSignedInPerson(bool mfa)
    {
        var persona = TestPersonas.Operator;
        using var client = api.CreateClientFor(persona, mfa);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var me = await response.ReadJsonAsync<MeResponse>();
        me.DisplayName.ShouldBe(persona.DisplayName);
        me.Email.ShouldBe(persona.Email);
        me.Roles.ShouldBe(["Operator"]);
        me.SourceScope.AllSources.ShouldBeTrue();
        me.SourceScope.SourceIds.ShouldBeEmpty();
        me.MfaAuthenticated.ShouldBe(mfa);
    }

    [Fact]
    public async Task Me_ListsEachRolesPermissions_InCatalogOrder()
    {
        foreach (var persona in new[] { TestPersonas.Operator, TestPersonas.Auditor, TestPersonas.Administrator, TestPersonas.SuperAdministrator })
        {
            using var client = api.CreateClientFor(persona, mfa: true);
            using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

            var me = await response.ReadJsonAsync<MeResponse>();
            me.Roles.ShouldBe(persona.Roles.Select(role => role.ToString()));
            me.Permissions.ShouldBe(PlatformPermissions.All.Where(PermissionCatalog.For(persona.Roles).Contains));
            me.SourceScope.AllSources.ShouldBe(persona.AllSources);
        }
    }

    [Fact]
    public async Task FirstSignIn_ProvisionsAPersonWithoutRoles_AndAuditsIt()
    {
        using var client = api.CreateClientFor(TestPersonas.Newcomer);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var me = await response.ReadJsonAsync<MeResponse>();
        me.Roles.ShouldBeEmpty();
        me.Permissions.ShouldBeEmpty();
        me.SourceScope.AllSources.ShouldBeFalse();
        var provisioned = (await api.AuditEntriesAsync(AuditActions.UserProvisioned)).Single(entry => entry.TargetId == me.Id.ToString());
        provisioned.ActorType.ShouldBe(ActorType.User);
        provisioned.ActorId.ShouldBe(me.Id.ToString());
        provisioned.ActorDisplay.ShouldBe(TestPersonas.Newcomer.DisplayName);
        provisioned.Note.ShouldBeNull();
        var after = StoredRecords.Json(provisioned.After);
        after.GetProperty("roles").GetArrayLength().ShouldBe(0);
        after.GetProperty("allSources").GetBoolean().ShouldBeFalse();
        after.GetProperty("displayName").GetString().ShouldBe(TestPersonas.Newcomer.DisplayName);
    }

    [Fact]
    public async Task BootstrappedPerson_GetsTheConfiguredAccess_AndTheAuditSaysWhere()
    {
        var operatorId = await TestUsers.IdOfAsync(api, TestPersonas.Operator);

        var provisioned = (await api.AuditEntriesAsync(AuditActions.UserProvisioned)).Single(entry => entry.TargetId == operatorId.ToString());

        provisioned.Note!.ShouldContain("Bootstrap:Users");
        var after = StoredRecords.Json(provisioned.After);
        after.GetProperty("roles").EnumerateArray().Select(role => role.GetString()).ShouldBe(["Operator"]);
        after.GetProperty("allSources").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task ProfileChangesInTheToken_UpdateThePerson()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = "renamed-" + Guid.NewGuid().ToString("N");

        using var before = api.Factory.CreateClientWithToken(TestTokenIssuer.CreateToken(new TestToken { Subject = subject, Name = "Before Name" }));
        using var first = await before.GetAsync(TestUsers.MePath, cancellationToken);
        using var after = api.Factory.CreateClientWithToken(
            TestTokenIssuer.CreateToken(new TestToken { Subject = subject, Name = "After Name", Email = "after@example.test" }));
        using var second = await after.GetAsync(TestUsers.MePath, cancellationToken);

        var firstMe = await first.ReadJsonAsync<MeResponse>();
        var secondMe = await second.ReadJsonAsync<MeResponse>();
        firstMe.DisplayName.ShouldBe("Before Name");
        secondMe.Id.ShouldBe(firstMe.Id);
        secondMe.DisplayName.ShouldBe("After Name");
        secondMe.Email.ShouldBe("after@example.test");
    }

    [Fact]
    public async Task DisabledAccount_IsRefused_EvenWithAValidMfaToken()
    {
        await TestUsers.DisableAsync(api, TestPersonas.DisabledAdministrator);
        using var client = api.CreateClientFor(TestPersonas.DisabledAdministrator, mfa: true);

        using var response = await client.GetAsync(TestUsers.MePath, TestContext.Current.CancellationToken);

        var problem = await response.ShouldBeProblemAsync(403, "account-disabled");
        problem.GetProperty("title").GetString().ShouldBe("Account disabled");
    }

    [Fact]
    public async Task ConfiguredSuperAdministrator_IsGrantedOnFirstSignIn_WhenNoneIsActive_AndItIsAudited()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await api.Server.CreateDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(
            database.ApplicationConnectionString,
            new Dictionary<string, string?> { ["Bootstrap:SuperAdministratorSubject"] = "root-1" });
        using var client = factory.CreateClientWithToken(TestTokenIssuer.CreateToken(new TestToken { Subject = "root-1", Name = "Root" }));

        using var response = await client.GetAsync(TestUsers.MePath, cancellationToken);

        var me = await response.ReadJsonAsync<MeResponse>();
        me.Roles.ShouldBe(["SuperAdministrator"]);
        me.SourceScope.AllSources.ShouldBeTrue();
        await using var context = database.CreateOwnerDbContext();
        var applied = context.AuditLog.Single(entry => entry.Action == AuditActions.BootstrapSuperAdministratorApplied);
        applied.ActorType.ShouldBe(ActorType.System);
        applied.TargetId.ShouldBe(me.Id.ToString());
    }
}
