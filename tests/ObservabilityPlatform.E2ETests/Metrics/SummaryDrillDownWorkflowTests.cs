using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Metrics;

/// <summary>
/// Workflow E against the production image and real Keycloak sign-ins (spec F6; AC-13 to AC-16): an operator reads the
/// summary of a source over an explicit period, then follows the leading failing endpoint to its events and its
/// incident, and every number matches.
/// </summary>
public sealed class SummaryDrillDownWorkflowTests(E2EEnvironment environment)
{
    private static readonly Uri IngestPath = new("/api/v1/ingest/events", UriKind.Relative);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkflowE_TheSummaryLeadsToTheEventsAndTheIncidentBehindIt()
    {
        var (sourceId, apiKey) = await environment.CreateSourceWithKeyAsync("metrics");
        await ReportAsync(apiKey);
        using var operatorClient = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Operator));

        var summary = await GetJsonAsync(operatorClient, $"/api/v1/metrics/summary?sourceId={sourceId}&refresh=true");

        var period = summary.GetProperty("period");
        (period.GetProperty("to").GetDateTimeOffset() - period.GetProperty("from").GetDateTimeOffset()).ShouldBe(TimeSpan.FromHours(24));
        summary.GetProperty("fromCache").GetBoolean().ShouldBeFalse();
        var counts = summary.GetProperty("eventsBySeverity");
        (counts.GetProperty("Information").GetInt64(), counts.GetProperty("Error").GetInt64(), counts.GetProperty("Critical").GetInt64()).ShouldBe((3, 3, 1));
        summary.GetProperty("requestDuration").GetProperty("sampleSize").GetInt64().ShouldBe(3);
        summary.GetProperty("requestDuration").GetProperty("p95Ms").GetDouble().ShouldBe(290, tolerance: 1e-9);
        var leading = summary.GetProperty("topFailingEndpoints")[0];
        var endpoint = leading.GetProperty("endpoint").GetString()!;
        (endpoint, leading.GetProperty("errorCount").GetInt64()).ShouldBe(("POST /api/payments/{id}", 3));

        var from = Uri.EscapeDataString(period.GetProperty("from").GetString()!);
        var to = Uri.EscapeDataString(period.GetProperty("to").GetString()!);
        var failures = await GetJsonAsync(
            operatorClient,
            $"/api/v1/events?sourceId={sourceId}&from={from}&to={to}&endpoint={Uri.EscapeDataString(endpoint)}&severity=Error&severity=Critical");
        var incidents = await GetJsonAsync(operatorClient, $"/api/v1/incidents?sourceId={sourceId}&endpoint={Uri.EscapeDataString(endpoint)}");

        failures.GetProperty("totalCount").GetInt64().ShouldBe(leading.GetProperty("errorCount").GetInt64());
        var incident = incidents.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        (incident.GetProperty("occurrenceCount").GetInt64(), incident.GetProperty("severity").GetString()).ShouldBe((3, "Critical"));
    }

    /// <summary>
    /// A minute ago: three successful order requests (100, 200 and 300 ms), two failed payments and a critical one with
    /// the same exception, and one failed order lookup.
    /// </summary>
    private async Task ReportAsync(string apiKey)
    {
        var at = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O", CultureInfo.InvariantCulture);
        static string Failure(string eventId, string at, string severity, string endpoint) => $$"""
            { "eventId": "{{eventId}}", "occurredAt": "{{at}}", "severity": "{{severity}}", "endpoint": "{{endpoint}}", "httpStatus": 502,
              "exception": { "type": "System.Net.Http.HttpRequestException", "message": "Connection refused",
                             "stackTrace": "   at Payments.Gateway.ChargeAsync(Charge charge) in /src/Payments/Gateway.cs:line 88" } }
            """;
        var batch = $$"""
            { "events": [
              { "eventId": "ok-1", "occurredAt": "{{at}}", "severity": "Information", "endpoint": "GET /api/orders/1", "durationMs": 100 },
              { "eventId": "ok-2", "occurredAt": "{{at}}", "severity": "Information", "endpoint": "GET /api/orders/2", "durationMs": 200 },
              { "eventId": "ok-3", "occurredAt": "{{at}}", "severity": "Information", "endpoint": "GET /api/orders/3", "durationMs": 300 },
              {{Failure("pay-1", at, "Error", "POST /api/payments/41")}},
              {{Failure("pay-2", at, "Error", "POST /api/payments/42")}},
              {{Failure("pay-3", at, "Critical", "POST /api/payments/43")}},
              { "eventId": "order-1", "occurredAt": "{{at}}", "severity": "Error", "endpoint": "GET /api/orders/9" }
            ] }
            """;
        using var source = environment.SourceClient(apiKey);
        using var response = await source.PostAsync(IngestPath, new StringContent(batch, Encoding.UTF8, "application/json"), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("accepted").GetInt32().ShouldBe(7);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }
}
