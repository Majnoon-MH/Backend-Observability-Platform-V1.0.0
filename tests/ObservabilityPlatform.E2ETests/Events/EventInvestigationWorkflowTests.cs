using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Events;

/// <summary>
/// Workflow B's investigation against the production image and real Keycloak sign-ins (spec F2, F3; AC-04, AC-07,
/// AC-08): an operator finds the failure a source reported with filters and opens it with the exception; an auditor
/// sees the same event without the exception's message and stack trace; an administrator can't read events.
/// </summary>
public sealed class EventInvestigationWorkflowTests(E2EEnvironment environment)
{
    private const string EventsPath = "/api/v1/events";
    private static readonly Uri IngestPath = new("/api/v1/ingest/events", UriKind.Relative);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkflowB_AnOperatorFindsAReportedFailure_AndOpensItWithTheException()
    {
        var (sourceId, apiKey) = await environment.CreateSourceWithKeyAsync("events");
        await ReportAsync(apiKey);
        using var operatorClient = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Operator));

        var choices = await GetJsonAsync(operatorClient, "/api/v1/me/sources?pageSize=200");
        var everything = await GetJsonAsync(operatorClient, $"{EventsPath}?sourceId={sourceId}");
        var failures = await GetJsonAsync(
            operatorClient, $"{EventsPath}?sourceId={sourceId}&severity=Error&endpoint={Uri.EscapeDataString("post /api/orders/42")}");

        choices.GetProperty("items").EnumerateArray().Select(source => source.GetProperty("id").GetGuid()).ShouldContain(sourceId);
        everything.GetProperty("totalCount").GetInt64().ShouldBe(2);
        everything.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("eventId").GetString()).ShouldBe(["e2e-failure", "e2e-ok"]);
        var failure = failures.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        failure.GetProperty("endpoint").GetString().ShouldBe("POST /api/orders/{id}");
        failure.GetProperty("exceptionType").GetString().ShouldBe("Npgsql.PostgresException");
        failure.GetProperty("sourceId").GetGuid().ShouldBe(sourceId);

        var details = await GetJsonAsync(operatorClient, $"{EventsPath}/{failure.GetProperty("id").GetGuid()}");

        var exception = details.GetProperty("exception");
        exception.GetProperty("message").GetString().ShouldBe("23505: duplicate key value violates unique constraint");
        exception.GetProperty("stackTrace").GetString().ShouldNotBeNull().ShouldContain("OrderService.cs:line 42");
        exception.GetProperty("location").GetString().ShouldBe("Orders.OrderService.CreateAsync");
        details.GetProperty("exceptionDetailsHidden").GetBoolean().ShouldBeFalse();
        details.GetProperty("attributes").GetProperty("release").GetString().ShouldBe("2026.12.3");
    }

    [Fact]
    public async Task AnAuditor_SeesTheFailureWithoutTheExceptionsMessageAndStackTrace_AndAnAdministratorCantReadEvents()
    {
        var (sourceId, apiKey) = await environment.CreateSourceWithKeyAsync("audited");
        await ReportAsync(apiKey);
        using var auditor = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Auditor));
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));

        var failure = (await GetJsonAsync(auditor, $"{EventsPath}?sourceId={sourceId}&severity=Error")).GetProperty("items")
            .EnumerateArray().ShouldHaveSingleItem();
        using var response = await auditor.GetAsync(new Uri($"{EventsPath}/{failure.GetProperty("id").GetGuid()}", UriKind.Relative), Cancel);
        using var refused = await administrator.GetAsync(new Uri(EventsPath, UriKind.Relative), Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Cancel);
        body.ShouldNotContain("23505");
        body.ShouldNotContain("OrderService.cs");
        using var details = JsonDocument.Parse(body);
        var exception = details.RootElement.GetProperty("exception");
        exception.GetProperty("type").GetString().ShouldBe("Npgsql.PostgresException");
        exception.GetProperty("message").ValueKind.ShouldBe(JsonValueKind.Null);
        exception.GetProperty("stackTrace").ValueKind.ShouldBe(JsonValueKind.Null);
        details.RootElement.GetProperty("exceptionDetailsHidden").GetBoolean().ShouldBeTrue();
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    /// <summary>The source reports a failed order (with its exception) a minute ago, after a successful call.</summary>
    private async Task ReportAsync(string apiKey)
    {
        var failedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O", CultureInfo.InvariantCulture);
        var okAt = DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O", CultureInfo.InvariantCulture);
        var batch = $$"""
            { "events": [
              { "eventId": "e2e-ok", "occurredAt": "{{okAt}}", "severity": "Information", "endpoint": "GET /api/orders/42", "httpStatus": 200 },
              { "eventId": "e2e-failure", "occurredAt": "{{failedAt}}", "severity": "Error", "environment": "production",
                "endpoint": "POST /api/orders/42", "httpStatus": 500, "durationMs": 812.4, "message": "Order creation failed",
                "errorCategory": "Database", "correlationId": "e2e-corr-1",
                "exception": { "type": "Npgsql.PostgresException", "message": "23505: duplicate key value violates unique constraint",
                               "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42" },
                "attributes": { "release": "2026.12.3" } }
            ] }
            """;
        using var source = environment.SourceClient(apiKey);
        using var response = await source.PostAsync(IngestPath, new StringContent(batch, Encoding.UTF8, "application/json"), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("accepted").GetInt32().ShouldBe(2);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
    }
}
