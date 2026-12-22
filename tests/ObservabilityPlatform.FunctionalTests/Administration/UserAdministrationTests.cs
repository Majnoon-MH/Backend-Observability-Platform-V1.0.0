using System.Net;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.TestUsers;
using UserStatus = ObservabilityPlatform.Contracts.Administration.UserStatus;

namespace ObservabilityPlatform.FunctionalTests.Administration;

/// <summary>
/// User administration through the whole pipeline (spec §5.4–5.5, S10, Workflow D, AC-18, D-060): access changes work
/// from the person's next request on, only a SuperAdministrator touches admins, nobody changes themselves, and every
/// change is audited. (Keeping the last SuperAdministrator needs a race, so the integration tests prove it.)
/// </summary>
public sealed class UserAdministrationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANewPerson_GetsAccessToOneSource_AndSeesOnlyThat_FromTheirNextRequest()
    {
        var (visible, visibleKey) = await api.CreateSourceWithKeyAsync();
        var (_, hiddenKey) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(visibleKey.ApiKey, Event("seen"));
        await api.IngestAsync(hiddenKey.ApiKey, Event("hidden"));
        var person = NewPerson("Nadia New");
        var id = await IdOfAsync(api, person);
        using var client = api.CreateClientFor(person);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var before = await client.GetAsync(EventSetup.EventsPath, Cancel);
        using var rolesSet = await admin.PutJsonAsync($"{UsersPath}/{id}/roles", new SetUserRolesRequest(["operator"]));
        using var accessSet = await admin.PutJsonAsync($"{UsersPath}/{id}/source-access", new SetUserSourceAccessRequest(false, [visible.Id]));
        using var after = await client.GetAsync(EventSetup.EventsPath, Cancel);

        await before.ShouldBeProblemAsync(403, "forbidden");
        rolesSet.StatusCode.ShouldBe(HttpStatusCode.OK);
        accessSet.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await accessSet.ReadJsonAsync<UserDetails>();
        (details.Id, details.DisplayName, details.Email, details.Status, details.AllSources).ShouldBe(
            (id, person.DisplayName, person.Email, UserStatus.Active, false));
        (details.Issuer, details.Subject).ShouldBe((TestTokenIssuer.Issuer, person.Subject));
        details.Roles.ShouldBe(["Operator"]);
        details.Permissions.ShouldContain(PlatformPermissions.EventsRead);
        details.Sources.ShouldBe([new VisibleSource(visible.Id, visible.Name, SourceStatus.Active)]);
        (await after.ReadJsonAsync<EventSearchResponse>()).Items.ShouldHaveSingleItem().EventId.ShouldBe("seen");

        var adminId = (await IdOfAsync(api, TestPersonas.Administrator)).ToString();
        var roles = (await api.AuditEntriesAsync(AuditActions.UserRolesChanged)).Single(entry => entry.TargetId == id.ToString());
        (roles.ActorId, roles.TargetType).ShouldBe((adminId, AuditTargets.User));
        StoredRecords.Json(roles.Before).GetProperty("roles").GetArrayLength().ShouldBe(0);
        StoredRecords.Json(roles.After).GetProperty("roles")[0].GetString().ShouldBe("Operator");
        var access = (await api.AuditEntriesAsync(AuditActions.UserSourceAccessChanged)).Single(entry => entry.TargetId == id.ToString());
        access.ActorId.ShouldBe(adminId);
        StoredRecords.Json(access.After).GetProperty("sourceIds")[0].GetGuid().ShouldBe(visible.Id);
    }

    [Fact]
    public async Task TakingAccessAway_WorksOnTheNextRequest_WithTheSameToken()
    {
        var (source, _) = await api.CreateSourceWithKeyAsync();
        var person = NewPerson("Rita Revoked");
        await GrantAsync(api, person, [Role.Operator], [source.Id]);
        var id = await IdOfAsync(api, person);
        using var client = api.CreateClientFor(person);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        var filtered = EventSetup.SearchPath(("sourceId", source.Id.ToString()));

        using var before = await client.GetAsync(filtered, Cancel);
        using var narrowed = await admin.PutJsonAsync($"{UsersPath}/{id}/source-access", new SetUserSourceAccessRequest(false, []));
        using var outOfScope = await client.GetAsync(filtered, Cancel);
        using var removed = await admin.PutJsonAsync($"{UsersPath}/{id}/roles", new SetUserRolesRequest([]));
        using var withoutRole = await client.GetAsync(EventSetup.EventsPath, Cancel);

        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        narrowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        await outOfScope.ShouldBeProblemAsync(400, "validation-failed");
        removed.StatusCode.ShouldBe(HttpStatusCode.OK);
        await withoutRole.ShouldBeProblemAsync(403, "forbidden");
    }

    [Fact]
    public async Task ADisabledPerson_IsRefusedAtOnce_UntilTheyAreEnabled()
    {
        var person = NewPerson("Dora Disabled");
        var id = await IdOfAsync(api, person);
        var adminId = await IdOfAsync(api, TestPersonas.Administrator);
        using var client = api.CreateClientFor(person);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var disabled = await admin.PostEmptyAsync($"{UsersPath}/{id}/disable");
        using var refused = await client.GetAsync(MePath, Cancel);
        using var disabledAgain = await admin.PostEmptyAsync($"{UsersPath}/{id}/disable");
        using var enabled = await admin.PostEmptyAsync($"{UsersPath}/{id}/enable");
        using var allowed = await client.GetAsync(MePath, Cancel);

        disabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await disabled.ReadJsonAsync<UserDetails>();
        (details.Status, details.StatusChangedByUserId).ShouldBe((UserStatus.Disabled, adminId));
        details.StatusChangedAt.ShouldNotBeNull();
        await refused.ShouldBeProblemAsync(403, "account-disabled");
        await disabledAgain.ShouldBeProblemAsync(409, "conflict");
        (await enabled.ReadJsonAsync<UserDetails>()).Status.ShouldBe(UserStatus.Active);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var action in new[] { AuditActions.UserDisabled, AuditActions.UserEnabled })
        {
            (await api.AuditEntriesAsync(action)).Where(entry => entry.TargetId == id.ToString()).ShouldHaveSingleItem().ActorId.ShouldBe(adminId.ToString());
        }
    }

    [Fact]
    public async Task OnlyASuperAdministrator_GrantsAdminRoles_OrChangesAnAdmin()
    {
        var id = await IdOfAsync(api, NewPerson("Petra Promoted"));
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var superAdmin = api.CreateClientFor(TestPersonas.SuperAdministrator, mfa: true);
        var rolesPath = $"{UsersPath}/{id}/roles";

        using var grantByAdmin = await admin.PutJsonAsync(rolesPath, new SetUserRolesRequest(["Operator", "SuperAdministrator"]));
        using var grantBySuperAdmin = await superAdmin.PutJsonAsync(rolesPath, new SetUserRolesRequest(["Administrator"]));
        using var removeByAdmin = await admin.PutJsonAsync(rolesPath, new SetUserRolesRequest([]));
        using var disableByAdmin = await admin.PostEmptyAsync($"{UsersPath}/{id}/disable");
        using var accessByAdmin = await admin.PutJsonAsync($"{UsersPath}/{id}/source-access", new SetUserSourceAccessRequest(true, null));
        using var disableBySuperAdmin = await superAdmin.PostEmptyAsync($"{UsersPath}/{id}/disable");

        await ShouldBeForbiddenAsync(grantByAdmin, PrivilegeRules.PrivilegedRole.Message);
        (await grantBySuperAdmin.ReadJsonAsync<UserDetails>()).Roles.ShouldBe(["Administrator"]);
        await ShouldBeForbiddenAsync(removeByAdmin, PrivilegeRules.PrivilegedTarget.Message);
        await ShouldBeForbiddenAsync(disableByAdmin, PrivilegeRules.PrivilegedTarget.Message);
        await ShouldBeForbiddenAsync(accessByAdmin, PrivilegeRules.PrivilegedTarget.Message);
        disableBySuperAdmin.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await api.AuditEntriesAsync(AuditActions.UserRolesChanged)).Count(entry => entry.TargetId == id.ToString())
            .ShouldBe(1, "a refused change is not recorded as a change");
    }

    [Fact]
    public async Task Nobody_ChangesThemselves()
    {
        foreach (var persona in new[] { TestPersonas.Administrator, TestPersonas.SuperAdministrator })
        {
            var path = $"{UsersPath}/{await IdOfAsync(api, persona)}";
            using var client = api.CreateClientFor(persona, mfa: true);

            using var roles = await client.PutJsonAsync($"{path}/roles", new SetUserRolesRequest(["Operator", "SuperAdministrator"]));
            using var access = await client.PutJsonAsync($"{path}/source-access", new SetUserSourceAccessRequest(true, null));
            using var disable = await client.PostEmptyAsync($"{path}/disable");

            foreach (var response in new[] { roles, access, disable })
            {
                await ShouldBeForbiddenAsync(response, PrivilegeRules.SelfChange.Message);
            }
        }
    }

    [Fact]
    public async Task InvalidChanges_AreExplained_PerField()
    {
        var path = $"{UsersPath}/{await IdOfAsync(api, NewPerson("Ivan Invalid"))}";
        var unknownSource = Guid.NewGuid();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);

        using var unknownRole = await admin.PutJsonAsync($"{path}/roles", new SetUserRolesRequest(["Operator", "Root"]));
        using var sourceDoesNotExist = await admin.PutJsonAsync($"{path}/source-access", new SetUserSourceAccessRequest(false, [unknownSource]));
        using var allAndSome = await admin.PutJsonAsync($"{path}/source-access", new SetUserSourceAccessRequest(true, [(await api.RegisterSourceAsync()).Id]));

        (await ErrorAsync(unknownRole, "roles")).ShouldBe("Each role must be one of Operator, Auditor, Administrator, SuperAdministrator.");
        (await ErrorAsync(sourceDoesNotExist, "sourceIds")).ShouldBe($"The source {unknownSource} doesn't exist.");
        await allAndSome.ShouldBeProblemAsync(400, "validation-failed");
    }

    [Fact]
    public async Task TheList_IsSearchedByNameAndEmail_AndFilteredByStatusAndRole()
    {
        var marker = Guid.NewGuid().ToString("N")[..10];
        var alma = NewPerson($"alma {marker}");
        var bert = NewPerson($"Bert {marker}");
        await GrantAsync(api, alma, [Role.Auditor], [(await api.RegisterSourceAsync()).Id]);
        await DisableAsync(api, bert);
        using var admin = api.CreateClientFor(TestPersonas.Administrator);

        var both = await ListAsync(admin, $"?query={marker.ToUpperInvariant()}");
        var byEmail = await ListAsync(admin, $"?query={alma.Email}");
        var disabled = await ListAsync(admin, $"?query={marker}&status=disabled");
        var auditors = await ListAsync(admin, $"?query={marker}&role=auditor");

        both.Items.Select(item => item.DisplayName).ShouldBe([alma.DisplayName, bert.DisplayName]);
        (both.Page, both.PageSize, both.TotalCount, both.TotalPages).ShouldBe((1, 50, 2, 1));
        var item = byEmail.Items.ShouldHaveSingleItem();
        (item.Email, item.Status, item.AllSources, item.SourceCount).ShouldBe((alma.Email, UserStatus.Active, false, 1));
        disabled.Items.ShouldHaveSingleItem().DisplayName.ShouldBe(bert.DisplayName);
        auditors.Items.ShouldHaveSingleItem().Roles.ShouldBe(["Auditor"]);
    }

    [Theory]
    [InlineData("?status=Gone", "status")]
    [InlineData("?role=Root", "role")]
    [InlineData("?page=0", "page")]
    [InlineData("?pageSize=201", "pageSize")]
    public async Task TheList_WithInvalidQueryValues_Returns400_NamingTheField(string query, string field)
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator);

        using var response = await admin.GetAsync(UsersPath + query, Cancel);

        (await ErrorAsync(response, field)).ShouldNotBeNullOrWhiteSpace();
    }

    private static string Event(string eventId) =>
        $$"""{ "eventId": "{{eventId}}", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-2):O}}", "severity": "Error" }""";

    private static async Task<PagedResponse<UserListItem>> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(UsersPath + query, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<PagedResponse<UserListItem>>();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage response, string field) =>
        (await response.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty(field)[0].GetString();

    private static async Task ShouldBeForbiddenAsync(HttpResponseMessage response, string detail) =>
        (await response.ShouldBeProblemAsync(403, "forbidden")).GetProperty("detail").GetString().ShouldBe(detail);
}
