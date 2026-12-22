using System.Text;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>
/// The authorization matrix (TESTING.md section 5): every business endpoint × every kind of caller gets exactly the
/// access the permission catalog gives. <see cref="AccessPolicyTests"/> fails when an endpoint is missing here.
/// </summary>
public sealed class AuthorizationMatrixTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public static IReadOnlyList<MatrixEndpoint> Endpoints { get; } =
    [
        new("GET", "/api/v1/me", Permission: null, AllowedStatus: 200),
        new("GET", "/api/v1/me/sources", Permission: null, AllowedStatus: 200),
        new("GET", "/api/v1/admin/sources", SourcesRead, AllowedStatus: 200),
        new("POST", "/api/v1/admin/sources", SourcesManage, AllowedStatus: 400, JsonBody: "{}"),
        new("GET", "/api/v1/admin/sources/{id:guid}", SourcesRead, AllowedStatus: 404),
        new("POST", "/api/v1/admin/sources/{id:guid}/disable", SourcesManage, AllowedStatus: 404),
        new("POST", "/api/v1/admin/sources/{id:guid}/enable", SourcesManage, AllowedStatus: 404),
        new("POST", "/api/v1/admin/sources/{id:guid}/revoke", SourcesManage, AllowedStatus: 404),
        new("POST", "/api/v1/admin/sources/{id:guid}/keys", SourcesManage, AllowedStatus: 404),
        new("POST", "/api/v1/admin/sources/{sourceId:guid}/keys/{id:guid}/revoke", SourcesManage, AllowedStatus: 404),
        new("GET", "/api/v1/admin/users", UsersRead, AllowedStatus: 200),
        new("GET", "/api/v1/admin/users/{id:guid}", UsersRead, AllowedStatus: 404),
        new("PUT", "/api/v1/admin/users/{id:guid}/roles", UsersManage, AllowedStatus: 400, JsonBody: "{}"),
        new("PUT", "/api/v1/admin/users/{id:guid}/source-access", UsersManage, AllowedStatus: 400, JsonBody: "{}"),
        new("POST", "/api/v1/admin/users/{id:guid}/disable", UsersManage, AllowedStatus: 404),
        new("POST", "/api/v1/admin/users/{id:guid}/enable", UsersManage, AllowedStatus: 404),
        new("GET", "/api/v1/audit", AuditRead, AllowedStatus: 200),
        new("GET", "/api/v1/security/activity", SecurityEventsRead, AllowedStatus: 200),
        new("GET", "/api/v1/events", EventsRead, AllowedStatus: 200),
        new("GET", "/api/v1/events/{id:guid}", EventsRead, AllowedStatus: 404),
        new("GET", "/api/v1/incidents", IncidentsRead, AllowedStatus: 200),
        new("GET", "/api/v1/incidents/{id:guid}", IncidentsRead, AllowedStatus: 404),
        new("GET", "/api/v1/incidents/{id:guid}/events", IncidentsRead, AllowedStatus: 404),
        new("GET", "/api/v1/incidents/{id:guid}/history", IncidentsReadHistory, AllowedStatus: 404),
        new("POST", "/api/v1/incidents/{id:guid}/status-changes", IncidentsChangeStatus, AllowedStatus: 400, JsonBody: "{}"),
        new("GET", "/api/v1/metrics/summary", MetricsRead, AllowedStatus: 200),
        new("POST", "/api/v1/ingest/events", Permission: null, AllowedStatus: 400, JsonBody: "{}", ForSources: true),
    ];

    public static IReadOnlyList<MatrixCaller> Callers { get; } =
    [
        new("anonymous", Persona: null),
        new("newcomer without roles", TestPersonas.Newcomer, Mfa: true),
        new("operator", TestPersonas.Operator, Mfa: true),
        new("auditor", TestPersonas.Auditor, Mfa: true),
        new("administrator without MFA", TestPersonas.Administrator),
        new("administrator with MFA", TestPersonas.Administrator, Mfa: true),
        new("super administrator without MFA", TestPersonas.SuperAdministrator),
        new("super administrator with MFA", TestPersonas.SuperAdministrator, Mfa: true),
        new("disabled administrator with MFA", TestPersonas.DisabledAdministrator, Mfa: true, Disabled: true),
        new("source with a valid API key", Persona: null, Source: true),
    ];

    public static TheoryData<string, string> Cases()
    {
        var cases = new TheoryData<string, string>();
        foreach (var endpoint in Endpoints)
        {
            foreach (var caller in Callers)
            {
                cases.Add(endpoint.ToString(), caller.Name);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Caller_GetsExactlyTheAccessTheCatalogGives(string endpointName, string callerName)
    {
        var endpoint = Endpoints.Single(candidate => candidate.ToString() == endpointName);
        var caller = Callers.Single(candidate => candidate.Name == callerName);
        if (caller.Disabled)
        {
            await TestUsers.DisableAsync(api, caller.Persona!);
        }

        using var client = await CreateClientAsync(caller);
        using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), endpoint.ConcretePath());
        if (endpoint.JsonBody is not null)
        {
            request.Content = new StringContent(endpoint.JsonBody, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        if (ExpectedRefusal(endpoint, caller) is { } refusal)
        {
            await response.ShouldBeProblemAsync(refusal.Status, refusal.Code);
        }
        else
        {
            ((int)response.StatusCode).ShouldBe(endpoint.AllowedStatus);
        }
    }

    [Fact]
    public void TheMatrix_CoversEveryPersonaKindAndBothMfaStates()
    {
        Callers.ShouldContain(caller => caller.Persona == null);
        Callers.Where(caller => caller.Persona is not null && !caller.Disabled).Select(caller => caller.Persona!)
            .Distinct().Count().ShouldBe(5);
        Callers.ShouldContain(caller => caller.Disabled);
        Callers.Where(caller => caller.Persona?.Roles.Contains(Role.Administrator) == true).Select(caller => caller.Mfa)
            .Distinct().Count().ShouldBe(2);
        Callers.ShouldContain(caller => caller.Source);
    }

    private async Task<HttpClient> CreateClientAsync(MatrixCaller caller)
    {
        if (caller.Source)
        {
            var (_, key) = await api.CreateSourceWithKeyAsync();
            return api.CreateClientWithApiKey(key.ApiKey);
        }

        return caller.Persona is null ? api.CreateClient() : api.CreateClientFor(caller.Persona, caller.Mfa);
    }

    /// <summary>
    /// People and sources authenticate with different schemes that never stand in for each other (D-012): a source's
    /// key means nothing to a people endpoint, and a person's token (even an administrator's) nothing to ingestion.
    /// </summary>
    private static (int Status, string Code)? ExpectedRefusal(MatrixEndpoint endpoint, MatrixCaller caller)
    {
        if (endpoint.ForSources != caller.Source)
        {
            return (401, "unauthorized");
        }

        if (caller.Source)
        {
            return null;
        }

        if (caller.Persona is not { } persona)
        {
            return (401, "unauthorized");
        }

        if (caller.Disabled)
        {
            return (403, "account-disabled");
        }

        if (endpoint.Permission is null)
        {
            return null;
        }

        if (!PermissionCatalog.For(persona.Roles).Contains(endpoint.Permission))
        {
            return (403, "forbidden");
        }

        return PermissionCatalog.RequiresMfa(endpoint.Permission) && !caller.Mfa ? (403, "mfa-required") : null;
    }
}

/// <summary>
/// An endpoint, the permission it needs (none: any active signed-in person, or with <paramref name="ForSources"/> any
/// source with a valid API key), and its status for an allowed caller.
/// </summary>
public sealed record MatrixEndpoint(
    string Method, string Route, string? Permission, int AllowedStatus, string? JsonBody = null, bool ForSources = false)
{
    public string Policy => ForSources ? PlatformPolicies.SourceApiKey
        : Permission is null ? PlatformPolicies.SignedIn
        : PlatformPolicies.ForPermission(Permission);

    /// <summary>The route with fresh IDs: nothing exists under them, so allowed calls change nothing.</summary>
    public string ConcretePath() => Route
        .Replace("{id:guid}", Guid.NewGuid().ToString(), StringComparison.Ordinal)
        .Replace("{sourceId:guid}", Guid.NewGuid().ToString(), StringComparison.Ordinal);

    public override string ToString() => $"{Method} {Route}";
}

public sealed record MatrixCaller(string Name, TestPersona? Persona, bool Mfa = false, bool Disabled = false, bool Source = false)
{
    public override string ToString() => Name;
}
