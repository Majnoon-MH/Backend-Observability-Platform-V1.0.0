using System.Net;
using System.Text;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Audit;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.SourceSetup;

namespace ObservabilityPlatform.FunctionalTests.Audit;

/// <summary>
/// The audit log and the security view through the whole pipeline (spec F8, S9, S10, AC-20, AC-21, D-061). For every
/// audited action the test performs the real operation and then finds it in <c>GET /audit</c>, so an action nobody
/// records, or one that can't be found, fails here.
/// </summary>
public sealed class AuditTests(AuditTests.AuditFixture api) : IClassFixture<AuditTests.AuditFixture>
{
    private const string AuditPath = "/api/v1/audit";
    private const string ActivityPath = "/api/v1/security/activity";
    private const string RootSubject = "audit-root-1";

    /// <summary>Performs each action for real; the result is the search that must find it.</summary>
    private static readonly Dictionary<string, Func<ApiFixture, Task<string>>> Performers = new(StringComparer.Ordinal)
    {
        [AuditActions.IncidentStatusChanged] = async api => Target(AuditTargets.Incident, await ReviewAnIncidentAsync(api)),
        [AuditActions.SourceRegistered] = async api => Target(AuditTargets.Source, (await api.RegisterSourceAsync()).Id),
        [AuditActions.SourceDisabled] = async api => Target(AuditTargets.Source, await ChangeSourceAsync(api, "disable")),
        [AuditActions.SourceEnabled] = async api => Target(AuditTargets.Source, await ChangeSourceAsync(api, "disable", "enable")),
        [AuditActions.SourceRevoked] = async api => Target(AuditTargets.Source, await ChangeSourceAsync(api, "revoke")),
        [AuditActions.SourceKeyCreated] = async api => Target(AuditTargets.SourceKey, (await api.CreateSourceWithKeyAsync()).Key.Id),
        [AuditActions.SourceKeyRevoked] = async api => Target(AuditTargets.SourceKey, await RevokeAKeyAsync(api)),
        [AuditActions.UserProvisioned] = async api => Target(AuditTargets.User, await TestUsers.IdOfAsync(api, TestUsers.NewPerson("Paula Provisioned"))),
        [AuditActions.UserRolesChanged] = async api => Target(AuditTargets.User, await ChangeAPersonAsync(api, (admin, path) =>
            admin.PutJsonAsync($"{path}/roles", new SetUserRolesRequest(["Auditor"])))),
        [AuditActions.UserSourceAccessChanged] = async api => Target(AuditTargets.User, await ChangeAPersonAsync(api, (admin, path) =>
            admin.PutJsonAsync($"{path}/source-access", new SetUserSourceAccessRequest(true, null)))),
        [AuditActions.UserDisabled] = async api => Target(AuditTargets.User, await ChangeAPersonAsync(api, (admin, path) =>
            admin.PostEmptyAsync($"{path}/disable"))),
        [AuditActions.UserEnabled] = async api => Target(AuditTargets.User, await ChangeAPersonAsync(
            api, (admin, path) => admin.PostEmptyAsync($"{path}/disable"), (admin, path) => admin.PostEmptyAsync($"{path}/enable"))),
        [AuditActions.BootstrapSuperAdministratorApplied] = async api => Target(AuditTargets.User, await TestUsers.IdOfAsync(
            api, new TestPersona(RootSubject, "Root", [Role.SuperAdministrator], AllSources: true))),
        [AuditActions.RetentionCleanup] = async api =>
        {
            await RetentionCleanupScript.RunAsync(api.Database.OwnerConnectionString, commit: true, "Dana Data", [], Cancel);
            return "category=Administration";
        },
        [AuditActions.AuthenticationFailed] = async api => "actorId=" + (await PresentAWrongSecretAsync(api)).KeyId,
        [AuditActions.AccessDenied] = async api => "actorId=" + await RefuseAPersonAsync(api, TestUsers.NewPerson("Nils Nothing"), HttpMethod.Get),
        [AuditActions.MfaRequired] = async api => "actorId=" + await RefuseAPersonAsync(api, TestPersonas.Administrator, HttpMethod.Post),
        [AuditActions.RateLimited] = async api => "actorId=" + await ExceedTheRateLimitAsync(api),
    };

    public static TheoryData<string> Actions => [.. AuditActions.All];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task EveryAuditedAction_IsRecordedWhenItHappens_AndFoundInTheAuditLog(string action)
    {
        Performers.ShouldContainKey(action, "a new audited action needs a proof here");
        var search = await Performers[action](api);
        await api.FlushSecurityRecordsAsync();
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        var found = await GetAsync<AuditSearchResponse>(auditor, $"{AuditPath}?action={action}&{search}");

        found.Items.ShouldNotBeEmpty();
        found.Items.ShouldAllBe(item => item.Action == action && item.Category == AuditActions.CategoryOf(action).ToString());
        var outcome = action == AuditActions.AuthenticationFailed ? "Failure"
            : AuditActions.CategoryOf(action) == AuditCategory.Security ? "Denied"
            : "Success";
        found.Items.ShouldAllBe(item => item.Outcome == outcome);
        (found.Period.To - found.Period.From).ShouldBe(TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task AnEntry_SaysWhoDidWhat_WithBeforeAndAfter_AndTheRequest()
    {
        var source = await api.RegisterSourceAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var disabled = await admin.PostEmptyAsync($"{SourcesPath}/{source.Id}/disable");
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        var found = await GetAsync<AuditSearchResponse>(auditor, $"{AuditPath}?category=administration&{Target(AuditTargets.Source, source.Id)}");

        found.Items.Select(item => item.Action).ShouldBe([AuditActions.SourceDisabled, AuditActions.SourceRegistered], "newest first");
        var entry = found.Items[0];
        entry.Actor.ShouldBe(new AuditActorItem("User", (await TestUsers.IdOfAsync(api, TestPersonas.Administrator)).ToString(), TestPersonas.Administrator.DisplayName));
        entry.Target.ShouldBe(new AuditTargetItem(AuditTargets.Source, source.Id.ToString()));
        entry.Before!.Value.GetProperty("status").GetString().ShouldBe("Active");
        entry.After!.Value.GetProperty("status").GetString().ShouldBe("Disabled");
        entry.CorrelationId.ShouldBe(disabled.Headers.GetValues("X-Correlation-ID").Single());
        (entry.Outcome, entry.OccurrenceCount).ShouldBe(("Success", 1));
    }

    [Fact]
    public async Task SecurityActivity_CountsRequests_AndNamesTheBusiestCallers()
    {
        var person = TestUsers.NewPerson("Rob Refused");
        var id = (await TestUsers.IdOfAsync(api, person)).ToString();
        using (var client = api.CreateClientFor(person))
        {
            for (var attempt = 0; attempt < 6; attempt++)
            {
                using var refused = await client.GetAsync(AuditPath, Cancel);
                await refused.ShouldBeProblemAsync(403, "forbidden");
            }
        }

        await api.FlushSecurityRecordsAsync();
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        var activity = await GetAsync<SecurityActivityResponse>(auditor, $"{ActivityPath}?action={AuditActions.AccessDenied}&pageSize=200");

        activity.Totals.Keys.ShouldBe(
            [AuditActions.AuthenticationFailed, AuditActions.AccessDenied, AuditActions.MfaRequired, AuditActions.RateLimited], ignoreOrder: true);
        activity.Totals[AuditActions.AccessDenied].ShouldBeGreaterThanOrEqualTo(6);
        activity.Totals[AuditActions.MfaRequired].ShouldBe(0, "only the requested action is counted");
        activity.TopActors.ShouldContain(new SecurityActorCount("User", id, person.DisplayName, 6));
        var entries = activity.Items.Where(item => item.Actor.Id == id).ToList();
        entries.Sum(entry => entry.OccurrenceCount).ShouldBe(6);
        entries.ShouldAllBe(entry => entry.Target == new AuditTargetItem(AuditTargets.Endpoint, "GET /api/v1/audit") && entry.Note == "missing permission audit.read");
    }

    [Fact]
    public async Task NeitherView_EverShowsAKeyASecretOrAToken()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        var wrong = await PresentAWrongSecretAsync(api);
        var forged = TestTokenIssuer.CreateToken(new TestToken { Subject = "forger-1", Name = "Forger", SigningKey = TestTokenIssuer.UntrustedKey });
        using (var forger = api.Factory.CreateClientWithToken(forged))
        {
            using var refused = await forger.GetAsync(AuditPath, Cancel);
            await refused.ShouldBeProblemAsync(401, "unauthorized");
        }

        await api.FlushSecurityRecordsAsync();
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        foreach (var path in new[] { $"{AuditPath}?pageSize=200", $"{ActivityPath}?pageSize=200" })
        {
            using var response = await auditor.GetAsync(path, Cancel);
            var body = await response.Content.ReadAsStringAsync(Cancel);
            body.ShouldContain(wrong.KeyId, Case.Sensitive, "the key ID identifies the key without being secret");
            foreach (var secret in new[] { key.ApiKey, SecretOf(key.ApiKey), wrong.Secret, forged, forged.Split('.')[2] })
            {
                body.ShouldNotContain(secret, Case.Sensitive);
            }
        }
    }

    [Theory]
    [InlineData(AuditPath, "category=Billing", "category")]
    [InlineData(AuditPath, "action=source.painted", "action")]
    [InlineData(AuditPath, "targetId=7", "targetType")]
    [InlineData(AuditPath, "from=yesterday", "from")]
    [InlineData(AuditPath, "page=0", "page")]
    [InlineData(ActivityPath, "action=source.registered", "action")]
    [InlineData(ActivityPath, "from=2026-01-01T00:00:00Z&to=2026-03-01T00:00:00Z", "to")]
    public async Task InvalidSearches_AreExplained_PerParameter(string path, string query, string parameter)
    {
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        using var response = await auditor.GetAsync($"{path}?{query}", Cancel);

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").TryGetProperty(parameter, out _).ShouldBeTrue(problem.ToString());
    }

    /// <summary>Nothing in the API changes or deletes audit records (spec S9): only <c>GET</c> exists.</summary>
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task TheAuditLog_IsReadOnly_EvenForAnAdministrator(string method)
    {
        using var client = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var request = new HttpRequestMessage(new HttpMethod(method), AuditPath);

        using var response = await client.SendAsync(request, Cancel);

        await response.ShouldBeProblemAsync(405, "method-not-allowed");
    }

    private static string Target(string type, Guid id) => $"targetType={type}&targetId={id}";

    private static string SecretOf(string apiKey) => apiKey[(apiKey.LastIndexOf('_') + 1)..];

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<T>();
    }

    private static async Task<Guid> ChangeSourceAsync(ApiFixture api, params string[] actions)
    {
        var source = await api.RegisterSourceAsync();
        foreach (var action in actions)
        {
            await api.ChangeSourceStatusAsync(source.Id, action);
        }

        return source.Id;
    }

    private static async Task<Guid> RevokeAKeyAsync(ApiFixture api)
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{source.Id}/keys/{key.Id}/revoke");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return key.Id;
    }

    private static async Task<Guid> ReviewAnIncidentAsync(ApiFixture api)
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(key.ApiKey, Failure());
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var incidents = await GetAsync<PagedResponse<IncidentListItem>>(client, $"/api/v1/incidents?sourceId={source.Id}");
        var id = incidents.Items.ShouldHaveSingleItem().Id;
        using var response = await client.PostJsonAsync(
            $"/api/v1/incidents/{id}/status-changes", new { status = "Reviewed", note = "Known issue", expectedVersion = 1 });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return id;
    }

    private static async Task<Guid> ChangeAPersonAsync(ApiFixture api, params Func<HttpClient, string, Task<HttpResponseMessage>>[] changes)
    {
        var id = await TestUsers.IdOfAsync(api, TestUsers.NewPerson("Carl Changed"));
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        foreach (var change in changes)
        {
            using var response = await change(admin, $"{TestUsers.UsersPath}/{id}");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        return id;
    }

    private static async Task<(string KeyId, string Secret)> PresentAWrongSecretAsync(ApiFixture api)
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        var secret = SecretOf(ApiKeyFormat.Generate().FullKey);
        using var client = api.CreateClientWithApiKey($"obs_{key.KeyId}_{secret}");
        using var response = await SendEventAsync(client);
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        return (key.KeyId, secret);
    }

    /// <summary>Sends <paramref name="persona"/>, without a second factor, to the source administration.</summary>
    private static async Task<Guid> RefuseAPersonAsync(ApiFixture api, TestPersona persona, HttpMethod method)
    {
        var id = await TestUsers.IdOfAsync(api, persona);
        using var client = api.CreateClientFor(persona);
        using var request = new HttpRequestMessage(method, SourcesPath);
        using var response = await client.SendAsync(request, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        return id;
    }

    private static async Task<Guid> ExceedTheRateLimitAsync(ApiFixture api)
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt <= AuditFixture.IngestionRequests; attempt++)
        {
            using var response = await SendEventAsync(client);
            statuses.Add(response.StatusCode);
        }

        statuses[^1].ShouldBe(HttpStatusCode.TooManyRequests);
        return source.Id;
    }

    private static Task<HttpResponseMessage> SendEventAsync(HttpClient client) =>
        client.PostAsync(EventSetup.IngestPath, new StringContent($$"""{ "events": [ {{Failure()}} ] }""", Encoding.UTF8, "application/json"), Cancel);

    private static string Failure() =>
        $$"""
        { "eventId": "{{Guid.NewGuid()}}", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-1):O}}", "severity": "Error", "endpoint": "POST /api/orders",
          "exception": { "type": "System.TimeoutException", "stackTrace": "   at Orders.Service.SaveAsync() in /src/Service.cs:line 9" } }
        """;

    /// <summary>The API with a small ingestion bucket per source and a configured first SuperAdministrator.</summary>
    public sealed class AuditFixture(PostgresServerFixture server) : ApiFixture(server)
    {
        public const int IngestionRequests = 3;

        protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
        {
            ["RateLimits:Ingestion:TokenLimit"] = "3",
            ["RateLimits:Ingestion:TokensPerPeriod"] = "1",
            ["RateLimits:Ingestion:ReplenishmentPeriod"] = "01:00:00",
            ["Bootstrap:SuperAdministratorSubject"] = RootSubject,
        };
    }
}
