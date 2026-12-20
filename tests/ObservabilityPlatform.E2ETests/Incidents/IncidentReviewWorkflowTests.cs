using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Incidents;

/// <summary>
/// Workflow C against the production image and real Keycloak sign-ins (spec F4, F5; AC-09 to AC-12): a repeated
/// failure becomes one incident, an operator reviews it with a note, a stale second review is refused, the history
/// keeps who did what, an auditor can read it but not change it, and a new occurrence counts since the review.
/// </summary>
public sealed class IncidentReviewWorkflowTests(E2EEnvironment environment)
{
    private const string IncidentsPath = "/api/v1/incidents";
    private static readonly Uri IngestPath = new("/api/v1/ingest/events", UriKind.Relative);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkflowC_AnOperatorReviewsARepeatedFailure_AndTheHistoryKeepsIt()
    {
        var (sourceId, apiKey) = await environment.CreateSourceWithKeyAsync("incidents");
        await ReportAsync(apiKey, ("e2e-inc-1", -3), ("e2e-inc-2", -2), ("e2e-inc-3", -1));
        using var operatorClient = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Operator));
        using var auditor = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Auditor));

        var incident = (await GetJsonAsync(operatorClient, $"{IncidentsPath}?sourceId={sourceId}")).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        incident.GetProperty("occurrenceCount").GetInt64().ShouldBe(3);
        incident.GetProperty("status").GetString().ShouldBe("New");
        incident.GetProperty("endpoint").GetString().ShouldBe("POST /api/orders/{id}");
        var id = incident.GetProperty("id").GetGuid();

        using var review = await PostAsync(operatorClient, id, """{ "status": "Reviewed", "note": "Known issue, fix scheduled", "expectedVersion": 1 }""");
        using var stale = await PostAsync(operatorClient, id, """{ "status": "Muted", "expectedVersion": 1 }""");
        using var refused = await PostAsync(auditor, id, """{ "status": "Muted", "expectedVersion": 2 }""");

        review.StatusCode.ShouldBe(HttpStatusCode.OK);
        var reviewed = await review.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        (reviewed.GetProperty("status").GetString(), reviewed.GetProperty("statusVersion").GetInt32()).ShouldBe(("Reviewed", 2));
        await ShouldBeProblemAsync(stale, HttpStatusCode.Conflict, "concurrency-conflict");
        await ShouldBeProblemAsync(refused, HttpStatusCode.Forbidden, "forbidden");

        var operatorName = (await GetJsonAsync(operatorClient, "/api/v1/me")).GetProperty("displayName").GetString();
        var entry = (await GetJsonAsync(auditor, $"{IncidentsPath}/{id}/history")).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        (entry.GetProperty("fromStatus").GetString(), entry.GetProperty("toStatus").GetString(), entry.GetProperty("note").GetString())
            .ShouldBe(("New", "Reviewed", "Known issue, fix scheduled"));
        entry.GetProperty("changedBy").GetProperty("displayName").GetString().ShouldBe(operatorName);

        var reviewedAt = reviewed.GetProperty("statusChangedAt").GetDateTimeOffset();
        await ReportAsync(apiKey, ("e2e-inc-4", (reviewedAt.AddSeconds(2) - DateTimeOffset.UtcNow).TotalMinutes));
        var later = await GetJsonAsync(operatorClient, $"{IncidentsPath}/{id}");
        (later.GetProperty("status").GetString(), later.GetProperty("occurrenceCount").GetInt64(), later.GetProperty("occurrencesSinceReview").GetInt64())
            .ShouldBe(("Reviewed", 4, 1));
    }

    /// <summary>The source reports the same failed order once per event ID, the given number of minutes from now.</summary>
    private async Task ReportAsync(string apiKey, params (string EventId, double MinutesFromNow)[] occurrences)
    {
        var events = occurrences.Select(occurrence => $$"""
            { "eventId": "{{occurrence.EventId}}",
              "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(occurrence.MinutesFromNow).ToString("O", CultureInfo.InvariantCulture)}}",
              "severity": "Error", "environment": "production", "endpoint": "POST /api/orders/{{occurrence.EventId.Length}}", "httpStatus": 500,
              "exception": { "type": "Npgsql.PostgresException", "message": "23505: duplicate key",
                             "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line {{occurrence.EventId.GetHashCode(StringComparison.Ordinal) & 0xFF}}" } }
            """);
        using var source = environment.SourceClient(apiKey);
        using var response = await source.PostAsync(
            IngestPath, new StringContent("{ \"events\": [" + string.Join(",", events) + "] }", Encoding.UTF8, "application/json"), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("accepted").GetInt32().ShouldBe(occurrences.Length);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid incidentId, string json) =>
        client.PostAsync(
            new Uri($"{IncidentsPath}/{incidentId}/status-changes", UriKind.Relative), new StringContent(json, Encoding.UTF8, "application/json"), Cancel);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("code").GetString().ShouldBe(code);
    }
}
