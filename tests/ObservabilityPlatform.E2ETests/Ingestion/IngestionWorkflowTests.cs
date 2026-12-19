using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ObservabilityPlatform.E2ETests.Support;

namespace ObservabilityPlatform.E2ETests.Ingestion;

/// <summary>
/// Workflow A against the production image (spec F1, S5, S6; AC-01 to AC-03): an administrator approves a source and
/// gives it a key, the source reports events, a retry is not stored twice, and Kestrel enforces the body limits even
/// when the sender declares no length.
/// </summary>
public sealed class IngestionWorkflowTests(E2EEnvironment environment)
{
    private static readonly Uri EventsPath = new("/api/v1/ingest/events", UriKind.Relative);
    private static readonly Uri SourcesPath = new("/api/v1/admin/sources", UriKind.Relative);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkflowA_AnApprovedSourceReportsEvents_AndARetryIsNotStoredTwice()
    {
        using var source = SourceClient(await CreateSourceKeyAsync());
        var batch = Batch(
            Event("e2e-1", """ "exception": { "type": "Npgsql.PostgresException", "stackTrace": "   at Orders.OrderService.CreateAsync()" } """),
            Event("e2e-2", """ "message": "retry with password=hunter2" """),
            """{ "eventId": "e2e-3", "severity": "Loud" }""");

        using var first = await PostAsync(source, batch);
        using var retry = await PostAsync(source, batch);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await first.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        (stored.GetProperty("accepted").GetInt32(), stored.GetProperty("duplicates").GetInt32(), stored.GetProperty("rejected").GetInt32())
            .ShouldBe((2, 0, 1));
        var results = stored.GetProperty("results");
        results[0].GetProperty("status").GetString().ShouldBe("Accepted");
        results[1].GetProperty("warnings")[0].GetProperty("code").GetString().ShouldBe("redacted");
        results[2].GetProperty("status").GetString().ShouldBe("Rejected");

        var repeated = await retry.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        (repeated.GetProperty("accepted").GetInt32(), repeated.GetProperty("duplicates").GetInt32(), repeated.GetProperty("rejected").GetInt32())
            .ShouldBe((2, 2, 1));
    }

    [Fact]
    public async Task APersonsToken_IsNotAnApiKey()
    {
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));

        using var response = await PostAsync(administrator, Batch(Event("e2e-person")));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey");
    }

    [Fact]
    public async Task Kestrel_RefusesABodyOverTheIngestionLimit_EvenWithoutADeclaredLength()
    {
        using var source = SourceClient(await CreateSourceKeyAsync());
        var oversized = Batch(Event("e2e-big", $""" "message": "{new string('m', (5 * 1_024 * 1_024) + 1_024)}" """));

        using var response = await source.PostAsync(EventsPath, UndeclaredLength(oversized), Cancel);

        await ShouldBeProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "payload-too-large");
    }

    [Fact]
    public async Task Kestrel_RefusesABodyOverTheDefaultLimit_EvenWithoutADeclaredLength()
    {
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));
        var oversized = JsonSerializer.Serialize(new { name = $"E2E {Guid.NewGuid():N}", description = new string('d', 70 * 1_024) });

        using var response = await administrator.PostAsync(SourcesPath, UndeclaredLength(oversized), Cancel);

        await ShouldBeProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "payload-too-large");
    }

    private async Task<string> CreateSourceKeyAsync()
    {
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));
        using var registered = await administrator.PostAsJsonAsync(
            SourcesPath, new { name = $"E2E ingest {Guid.NewGuid():N}", description = "Reports events in the E2E tests." }, Cancel);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var sourceId = (await registered.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetString();
        using var created = await administrator.PostAsJsonAsync(new Uri($"{SourcesPath}/{sourceId}/keys", UriKind.Relative), new { label = "e2e" }, Cancel);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("apiKey").GetString()!;
    }

    private HttpClient SourceClient(string apiKey)
    {
        var client = environment.ApiClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "ApiKey " + apiKey).ShouldBeTrue();
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string json) =>
        client.PostAsync(EventsPath, new StringContent(json, Encoding.UTF8, "application/json"), Cancel);

    private static string Event(string eventId, string? extraFields = null) =>
        $$"""
        { "eventId": "{{eventId}}", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O", CultureInfo.InvariantCulture)}}", "severity": "Error"{{(extraFields is null ? "" : "," + extraFields)}} }
        """;

    private static string Batch(params IEnumerable<string> events) => "{ \"events\": [" + string.Join(",", events) + "] }";

    private static UndeclaredLengthContent UndeclaredLength(string json)
    {
        var content = new UndeclaredLengthContent(Encoding.UTF8.GetBytes(json));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        problem.GetProperty("code").GetString().ShouldBe(code);
    }

    /// <summary>A body sent chunked, without a <c>Content-Length</c>, so only the server's own limit can stop it.</summary>
    private sealed class UndeclaredLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
