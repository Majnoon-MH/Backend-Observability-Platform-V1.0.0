using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Ingestion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Ingestion;

/// <summary>
/// <c>POST /api/v1/ingest/events</c> through the whole pipeline (spec F1, S4, S6, Workflow A; AC-01 to AC-04, AC-20):
/// partial acceptance, duplicates, the source taken only from the key, batch and body limits, and redaction.
/// </summary>
public sealed class IngestionTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public const string EventsPath = "/api/v1/ingest/events";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string OccurredAt => DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O", CultureInfo.InvariantCulture);

    [Fact]
    public async Task AValidSubmission_IsStored_UnderTheKeysSource()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, Batch(
            Event("evt-1"),
            $$"""
            {
              "eventId": "evt-2", "occurredAt": "{{OccurredAt}}", "severity": "Error", "environment": "production",
              "endpoint": "POST /api/orders/42", "httpStatus": 500, "durationMs": 812.4, "message": "Order creation failed",
              "errorCategory": "Database", "correlationId": "c0a8012e-7f3b",
              "exception": { "type": "Npgsql.PostgresException", "message": "23505: duplicate key",
                             "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42" },
              "attributes": { "release": "2026.12.3", "retries": 2 }
            }
            """));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        body.GetProperty("received").GetInt32().ShouldBe(2);
        body.GetProperty("accepted").GetInt32().ShouldBe(2);
        body.GetProperty("duplicates").GetInt32().ShouldBe(0);
        body.GetProperty("rejected").GetInt32().ShouldBe(0);
        var first = body.GetProperty("results")[0];
        first.GetProperty("index").GetInt32().ShouldBe(0);
        first.GetProperty("eventId").GetString().ShouldBe("evt-1");
        first.GetProperty("status").GetString().ShouldBe("Accepted");
        first.TryGetProperty("errors", out _).ShouldBeFalse();
        first.TryGetProperty("warnings", out _).ShouldBeFalse();

        var stored = await StoredEventsAsync(source.Id);
        stored.Select(item => item.ClientEventId.Value).ShouldBe(["evt-1", "evt-2"], ignoreOrder: true);
        stored.ShouldAllBe(item => item.SourceId == source.Id);
        stored.ShouldAllBe(item => item.ReceivedAt > DateTimeOffset.UtcNow.AddMinutes(-5));
        var error = stored.Single(item => item.ClientEventId.Value == "evt-2");
        error.Endpoint!.Value.ShouldBe("POST /api/orders/{id}");
        error.Exception!.Location.ShouldBe("Orders.OrderService.CreateAsync");
        error.Fingerprint.ShouldNotBeNull();
        error.IncidentId.ShouldNotBeNull("a new exception event joins its incident (D-054)");
        stored.Single(item => item.ClientEventId.Value == "evt-1").IncidentId.ShouldBeNull();
        error.Attributes.ShouldBe(new Dictionary<string, string> { ["release"] = "2026.12.3", ["retries"] = "2" });
    }

    [Fact]
    public async Task AMixedSubmission_AcceptsTheValidEvents_AndExplainsTheRejectedOnes()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, Batch(
            Event("evt-1"),
            """{ "eventId": "evt-bad", "severity": "Loud", "httpStatus": 700 }""",
            Event("evt-2", """ "message": "retry with password=hunter2" """),
            Event("evt-1"),
            "42"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.ReadJsonAsync<IngestEventsResponse>();
        (result.Received, result.Accepted, result.Duplicates, result.Rejected).ShouldBe((5, 3, 1, 2));
        result.Results.Select(item => item.Status).ShouldBe(
        [
            IngestEventStatus.Accepted, IngestEventStatus.Rejected, IngestEventStatus.Accepted, IngestEventStatus.Duplicate,
            IngestEventStatus.Rejected,
        ]);
        result.Results[1].EventId.ShouldBe("evt-bad");
        result.Results[1].Errors!.Select(issue => (issue.Field, issue.Code)).ShouldBe(
        [
            ("occurredAt", IngestIssueCodes.Required),
            ("severity", IngestIssueCodes.InvalidValue),
            ("httpStatus", IngestIssueCodes.InvalidValue),
        ], ignoreOrder: true);
        result.Results[2].Warnings.ShouldHaveSingleItem().ShouldBe(new IngestIssue(
            "message", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."));
        result.Results[4].EventId.ShouldBeNull();
        result.Results[4].Errors.ShouldHaveSingleItem().Code.ShouldBe(IngestIssueCodes.InvalidType);

        (await StoredEventsAsync(source.Id)).Select(item => item.ClientEventId.Value).ShouldBe(["evt-1", "evt-2"], ignoreOrder: true);
    }

    [Fact]
    public async Task ResendingASubmission_StoresNothingTwice()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        var batch = Batch(Event("evt-a"), Event("evt-b"));

        using var first = await PostAsync(client, batch);
        var storedFirst = await StoredEventsAsync(source.Id);
        using var second = await PostAsync(client, batch);

        var retried = await second.ReadJsonAsync<IngestEventsResponse>();
        (retried.Accepted, retried.Duplicates, retried.Rejected).ShouldBe((2, 2, 0));
        retried.Results.ShouldAllBe(item => item.Status == IngestEventStatus.Duplicate);
        var storedAfter = await StoredEventsAsync(source.Id);
        storedAfter.Select(item => item.Id).ShouldBe(storedFirst.Select(item => item.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task ThePayloadCannotChooseItsSource()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        var other = await api.RegisterSourceAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, Batch(
            Event("evt-1", $$""" "source": "{{other.Name}}", "sourceId": "{{other.Id}}" """)));

        var result = await response.ReadJsonAsync<IngestEventsResponse>();
        result.Results.ShouldHaveSingleItem().Warnings!.Select(issue => (issue.Field, issue.Code)).ShouldBe(
            [("source", IngestIssueCodes.Ignored), ("sourceId", IngestIssueCodes.Ignored)], ignoreOrder: true);
        (await StoredEventsAsync(source.Id)).ShouldHaveSingleItem();
        (await StoredEventsAsync(other.Id)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[]", "The request body must be a JSON object with an events array.")]
    [InlineData("{}", "events is required.")]
    [InlineData("""{ "events": {} }""", "events must be an array of events.")]
    [InlineData("""{ "events": [] }""", "events must contain at least one event.")]
    public async Task ASubmissionThatCannotBeRead_IsRefusedAsAWhole(string body, string message)
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, body);

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").GetProperty("events")[0].GetString().ShouldBe(message);
    }

    [Fact]
    public async Task ASubmission_HoldsAtMost500Events()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var full = await PostAsync(client, Batch(Enumerable.Range(0, 500).Select(index => Event($"evt-{index}"))));
        using var tooMany = await PostAsync(client, Batch(Enumerable.Range(0, 501).Select(index => Event($"more-{index}"))));

        (await full.ReadJsonAsync<IngestEventsResponse>()).Accepted.ShouldBe(500);
        var problem = await tooMany.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").GetProperty("events")[0].GetString().ShouldBe("events must not contain more than 500 events.");
        (await StoredEventsAsync(source.Id)).Count.ShouldBe(500);
    }

    [Theory]
    [InlineData("""{ "events": [ """)]
    [InlineData("""{ "events": [ { "eventId": "a", } ] }""")]
    [InlineData("""{ "events": [[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]] }""")]
    public async Task MalformedOrTooDeeplyNestedJson_IsRefusedWith400(string body)
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, body);

        var problem = await response.ShouldBeProblemAsync(400, "bad-request");
        problem.GetProperty("title").GetString().ShouldBe("Malformed JSON");
    }

    [Fact]
    public async Task ABodyThatIsNotJson_IsRefusedWith415()
    {
        var (_, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await client.PostAsync(EventsPath, new StringContent(Batch(Event("evt-1")), Encoding.UTF8, "text/plain"), Cancel);

        await response.ShouldBeProblemAsync(415, "unsupported-media-type");
    }

    [Fact]
    public async Task ABodyOver5MiB_IsRefusedWith413_WhetherItsLengthIsDeclaredOrNot()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        using var anonymous = api.CreateClient();
        var oversized = Encoding.UTF8.GetBytes(Batch(Event("evt-1", $""" "message": "{new string('m', 5 * 1_024 * 1_024)}" """)));

        using var declared = await client.PostAsync(EventsPath, Json(new ByteArrayContent(oversized)), Cancel);
        using var undeclared = await client.PostAsync(EventsPath, Json(new UndeclaredLengthContent(oversized)), Cancel);
        using var beforeAuthentication = await anonymous.PostAsync(EventsPath, Json(new ByteArrayContent(oversized)), Cancel);

        var problem = await declared.ShouldBeProblemAsync(413, "payload-too-large");
        problem.GetProperty("detail").GetString().ShouldBe("The request body must not be larger than 5242880 bytes.");
        await undeclared.ShouldBeProblemAsync(413, "payload-too-large");
        await beforeAuthentication.ShouldBeProblemAsync(413, "payload-too-large");
        (await StoredEventsAsync(source.Id)).ShouldBeEmpty();
    }

    /// <summary>
    /// A declared length over the default limit is refused before the endpoint runs. (The in-process test server has no
    /// server-side limit for bodies without a length; the E2E tests check that Kestrel refuses those.)
    /// </summary>
    [Fact]
    public async Task OtherEndpoints_KeepThe64KiBLimit()
    {
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        var body = JsonSerializer.Serialize(new RegisterSourceRequest(SourceSetup.UniqueName(), new string('d', 64 * 1_024)), HttpJson.Options);

        using var response = await admin.PostAsync(SourceSetup.SourcesPath, new StringContent(body, Encoding.UTF8, "application/json"), Cancel);

        var problem = await response.ShouldBeProblemAsync(413, "payload-too-large");
        problem.GetProperty("detail").GetString().ShouldBe("The request body must not be larger than 65536 bytes.");
    }

    [Fact]
    public async Task SecretsAndPersonalData_AreRedactedBeforeStoring_AndNeverEchoedOrLogged()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);
        string[] canaries =
        [
            "CanaryPw-7f3a91", "canary.person", "CanaryBearer0123456789abcdef", "4111111111111111", "CanaryAttr-55d1",
            "CanaryKeySecret0123456789abcdefghij", "CanaryUrlPw-31", "CanaryCorr-88aa", "CanarySig-2f9e",
        ];

        using var response = await PostAsync(client, Batch($$"""
            {
              "eventId": "evt-secrets", "occurredAt": "{{OccurredAt}}", "severity": "Error",
              "endpoint": "amqp://svc:CanaryUrlPw-31@broker.internal/orders",
              "message": "Login failed for canary.person@example.com with password=CanaryPw-7f3a91, token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJjYW5hcnkifQ.CanarySig-2f9e",
              "correlationId": "token=CanaryCorr-88aa",
              "exception": {
                "type": "Payments.CardDeclinedException",
                "message": "Authorization: Bearer CanaryBearer0123456789abcdef was refused",
                "stackTrace": "   at Payments.Charge(card 4111111111111111)"
              },
              "attributes": { "db_password": "CanaryAttr-55d1", "note": "key obs_AbCdEfGh12345678_CanaryKeySecret0123456789abcdefghij" }
            }
            """));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Cancel);
        var result = JsonSerializer.Deserialize<IngestEventsResponse>(text, HttpJson.Options)!;
        result.Accepted.ShouldBe(1);
        result.Results.Single().Warnings!.Select(issue => issue.Field).ShouldBe(
            ["endpoint", "message", "correlationId", "exception.message", "exception.stackTrace", "attributes.db_password", "attributes.note"],
            ignoreOrder: true);
        var stored = (await StoredEventsAsync(source.Id)).ShouldHaveSingleItem();
        stored.Message.ShouldBe("Login failed for ***@example.com with password=[REDACTED:secret], token [REDACTED:jwt]");
        stored.RedactionCount.ShouldBe(9);
        foreach (var canary in canaries.Append(key.ApiKey))
        {
            (await api.RowsContainingAsync(canary)).ShouldBe(0, canary);
            text.ShouldNotContain(canary, Case.Sensitive);
            api.Factory.Logs.Lines.ShouldNotContain(line => line.Contains(canary, StringComparison.Ordinal), canary);
        }
    }

    [Fact]
    public async Task EachSubmission_IsLogged_WithItsCountsOnly()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        using var client = api.CreateClientWithApiKey(key.ApiKey);

        using var response = await PostAsync(client, Batch(Event("evt-logged-7c1"), "1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var line = api.Factory.Logs.Lines
            .Where(candidate => candidate.Contains("[1010]", StringComparison.Ordinal) && candidate.Contains(source.Id.ToString(), StringComparison.Ordinal))
            .ShouldHaveSingleItem();
        line.ShouldContain("submitted 2 events: 1 accepted (0 of them duplicates), 1 rejected.");
        api.Factory.Logs.Lines.ShouldNotContain(candidate => candidate.Contains("evt-logged-7c1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnyoneWithoutAValidKey_IsRefusedWith401()
    {
        var (revokedSource, revokedKey) = await api.CreateSourceWithKeyAsync();
        await api.ChangeSourceStatusAsync(revokedSource.Id, "revoke");
        var (disabledSource, disabledKey) = await api.CreateSourceWithKeyAsync();
        await api.ChangeSourceStatusAsync(disabledSource.Id, "disable");
        HttpClient[] clients =
        [
            api.CreateClient(),
            api.CreateClientFor(TestPersonas.SuperAdministrator, mfa: true),
            api.CreateClientWithApiKey(revokedKey.ApiKey),
            api.CreateClientWithApiKey(disabledKey.ApiKey),
        ];

        foreach (var client in clients)
        {
            using (client)
            {
                using var response = await PostAsync(client, Batch(Event("evt-1")));
                await response.ShouldBeProblemAsync(401, "unauthorized");
                response.Headers.WwwAuthenticate.ToString().ShouldBe("ApiKey");
            }
        }

        (await StoredEventsAsync(revokedSource.Id)).ShouldBeEmpty();
        (await StoredEventsAsync(disabledSource.Id)).ShouldBeEmpty();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string json) =>
        client.PostAsync(EventsPath, new StringContent(json, Encoding.UTF8, "application/json"), Cancel);

    private static HttpContent Json(HttpContent content)
    {
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    private static string Event(string eventId, string? extraFields = null) =>
        $$"""{ "eventId": "{{eventId}}", "occurredAt": "{{OccurredAt}}", "severity": "Error"{{(extraFields is null ? "" : "," + extraFields)}} }""";

    private static string Batch(params IEnumerable<string> events) => "{ \"events\": [" + string.Join(",", events) + "] }";

    private async Task<List<Event>> StoredEventsAsync(Guid sourceId)
    {
        await using var context = api.Database.CreateOwnerDbContext();
        return await context.Events.AsNoTracking().Where(item => item.SourceId == sourceId).ToListAsync(Cancel);
    }

    /// <summary>A body sent without a <c>Content-Length</c>, like a chunked upload.</summary>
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
