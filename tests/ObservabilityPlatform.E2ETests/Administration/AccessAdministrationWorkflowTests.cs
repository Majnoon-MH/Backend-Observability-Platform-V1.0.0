using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Administration;

/// <summary>
/// Workflow D against the production image and real Keycloak sign-ins (spec F8, S10; AC-18, AC-21): an administrator
/// gives a newcomer access to one source, then takes it away and revokes the source. From the next request on, the
/// person's still valid token and the source's key are refused, and an auditor can read who changed what.
/// </summary>
public sealed class AccessAdministrationWorkflowTests(E2EEnvironment environment)
{
    private const string UsersPath = "/api/v1/admin/users";
    private const string IngestPath = "/api/v1/ingest/events";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkflowD_AccessIsGiven_ThenTakenAway_AndFurtherActionsAreDenied()
    {
        var (sourceId, apiKey) = await environment.CreateSourceWithKeyAsync("access");
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));
        using var newcomer = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Newcomer));
        using var source = environment.SourceClient(apiKey);
        var personPath = await FindTheNewcomerAsync(administrator, newcomer);
        var events = $"/api/v1/events?sourceId={sourceId}";
        (await SendEventAsync(source)).ShouldBe(HttpStatusCode.OK);

        await PutAsync(administrator, $"{personPath}/roles", new { roles = new[] { "Operator" } });
        await PutAsync(administrator, $"{personPath}/source-access", new { allSources = false, sourceIds = new[] { sourceId } });
        (await GetJsonAsync(newcomer, events)).GetProperty("items").GetArrayLength().ShouldBe(1);

        try
        {
            await PostAsync(administrator, $"{personPath}/disable");
            await PostAsync(administrator, $"/api/v1/admin/sources/{sourceId}/revoke");

            using var refusedPerson = await newcomer.GetAsync(new Uri(events, UriKind.Relative), Cancel);
            refusedPerson.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await refusedPerson.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("code").GetString().ShouldBe("account-disabled");
            (await SendEventAsync(source)).ShouldBe(HttpStatusCode.Unauthorized);
        }
        finally
        {
            // Leaves a long-lived stack (Compose) as it was found.
            await PostAsync(administrator, $"{personPath}/enable");
            await PutAsync(administrator, $"{personPath}/roles", new { roles = Array.Empty<string>() });
            await PutAsync(administrator, $"{personPath}/source-access", new { allSources = false, sourceIds = Array.Empty<Guid>() });
        }

        await ShouldBeAuditedAsync(administrator, personPath[(UsersPath.Length + 1)..], sourceId);
    }

    /// <summary>What an auditor reads afterwards, newest first, with the administrator's name on every change.</summary>
    private async Task ShouldBeAuditedAsync(HttpClient administrator, string personId, Guid sourceId)
    {
        using var auditor = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Auditor));
        var administratorId = (await GetJsonAsync(administrator, "/api/v1/me")).GetProperty("id").GetString();

        var person = (await GetJsonAsync(auditor, $"/api/v1/audit?targetType=user&targetId={personId}&pageSize=6")).GetProperty("items").EnumerateArray().ToList();
        var source = (await GetJsonAsync(auditor, $"/api/v1/audit?targetType=source&targetId={sourceId}")).GetProperty("items").EnumerateArray().ToList();

        person.Select(entry => entry.GetProperty("action").GetString()).ShouldBe(
            ["user.source_access_changed", "user.roles_changed", "user.enabled", "user.disabled", "user.source_access_changed", "user.roles_changed"]);
        source.Select(entry => entry.GetProperty("action").GetString()).ShouldBe(["source.revoked", "source.registered"]);
        person.Concat(source).ShouldAllBe(entry => entry.GetProperty("actor").GetProperty("id").GetString() == administratorId);
        person[^1].GetProperty("after").GetProperty("roles")[0].GetString().ShouldBe("Operator");
    }

    /// <summary>The newcomer's administration path, after making sure that they are known and active.</summary>
    private static async Task<string> FindTheNewcomerAsync(HttpClient administrator, HttpClient newcomer)
    {
        using var signIn = await newcomer.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Cancel);
        var found = (await GetJsonAsync(administrator, $"{UsersPath}?query={DevUser.Newcomer.Username}")).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        var path = $"{UsersPath}/{found.GetProperty("id").GetString()}";
        if (found.GetProperty("status").GetString() == "Disabled")
        {
            await PostAsync(administrator, $"{path}/enable");
        }

        return path;
    }

    private static async Task<HttpStatusCode> SendEventAsync(HttpClient source)
    {
        var body = $$"""{ "events": [ { "eventId": "{{Guid.NewGuid()}}", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-1):O}}", "severity": "Warning" } ] }""";
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await source.PostAsync(new Uri(IngestPath, UriKind.Relative), content, Cancel);
        return response.StatusCode;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    private static async Task PutAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PutAsJsonAsync(new Uri(path, UriKind.Relative), body, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task PostAsync(HttpClient client, string path)
    {
        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), content: null, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
