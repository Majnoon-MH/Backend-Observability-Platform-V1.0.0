using System.Globalization;
using System.Net;
using System.Text.Json;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;
using static ObservabilityPlatform.FunctionalTests.Support.EventSetup;

namespace ObservabilityPlatform.FunctionalTests.Events;

/// <summary>
/// <c>GET /api/v1/events</c> and <c>GET /api/v1/events/{id}</c> through the whole pipeline (spec F2, F3, S2; AC-04,
/// AC-07, AC-08): every filter alone and combined, sorting and paging, explained refusals, exception details only with
/// the permission, and nothing outside the person's sources (IDOR).
/// </summary>
public sealed class EventSearchTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    /// <summary>Fifty minutes ago, on a whole second: inside the default 24 hours and ingestion's 7 days.</summary>
    private static readonly DateTimeOffset Start =
        new DateTimeOffset(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero).AddMinutes(-50);

    private static readonly TestPersona ScopedOperator = new("scoped-operator-1", "Sid Scoped", [], AllSources: false);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnOperator_SeesASourcesEvents_NewestFirst_WithEveryListedField()
    {
        var source = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync(SearchPath(("sourceId", source.Id.ToString())), Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.ReadJsonAsync<EventSearchResponse>();
        result.Items.Select(item => item.EventId).ShouldBe(["e6", "e5", "e4", "e3", "e2", "e1"]);
        (result.Page, result.PageSize, result.TotalCount, result.TotalPages, result.TotalCountCapped).ShouldBe((1, 50, 6, 1, false));
        (result.Period.To - result.Period.From).ShouldBe(TimeSpan.FromHours(24));
        result.Period.To.ShouldBeInRange(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);

        var error = result.Items.Single(item => item.EventId == "e3");
        error.ReceivedAt.ShouldBeInRange(Start, DateTimeOffset.UtcNow);
        error.IncidentId.ShouldNotBeNull("an exception event belongs to its incident (D-054)");
        (error with { Id = Guid.Empty, ReceivedAt = default, IncidentId = null }).ShouldBe(new EventListItem(
            Guid.Empty, "e3", source.Id, source.Name, Start.AddSeconds(3), default, Severity.Error, "production", "POST /api/orders", 500,
            812.4, "Order creation failed", ErrorCategory.Database, "corr-b", IncidentId: null, HasException: true,
            "Npgsql.PostgresException", RedactionCount: 0));

        var bare = result.Items.Single(item => item.EventId == "e5");
        (bare.Environment, bare.Endpoint, bare.HttpStatus, bare.DurationMs, bare.CorrelationId, bare.HasException, bare.ExceptionType)
            .ShouldBe((null, null, null, null, null, false, null));
        result.Items.Select(item => item.Id).ShouldBeUnique();
    }

    [Fact]
    public async Task EachFilter_NarrowsTheSearch_ValuesOfOneFilterAddUp_AndDifferentFiltersMustAllMatch()
    {
        var source = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var only = ("sourceId", source.Id.ToString());

        (await EventIdsAsync(client, only, ("severity", "Error"), ("severity", "Critical"))).ShouldBe(["e5", "e4", "e3"]);
        (await EventIdsAsync(client, only, ("severity", "error"))).ShouldBe(["e5", "e3"]);
        (await EventIdsAsync(client, only, ("errorCategory", "Database"), ("errorCategory", "timeout"))).ShouldBe(["e5", "e3"]);
        (await EventIdsAsync(client, only, ("endpoint", "get /api/orders/123?page=2"))).ShouldBe(["e6", "e2", "e1"]);
        (await EventIdsAsync(client, only, ("endpoint", "GET /api/orders/{id}"))).ShouldBe(["e6", "e2", "e1"]);
        (await EventIdsAsync(client, only, ("correlationId", "corr-b"))).ShouldBe(["e6", "e3"]);
        (await EventIdsAsync(client, only, ("correlationId", "CORR-B"))).ShouldBeEmpty();
        (await EventIdsAsync(client, only, ("severity", "Error"), ("errorCategory", "Database"))).ShouldBe(["e3"]);
        (await EventIdsAsync(client, only, ("endpoint", "GET /api/orders/1"), ("severity", "Warning"))).ShouldBe(["e2"]);
        (await EventIdsAsync(client, only, ("from", Time(2.5)), ("to", Time(5)))).ShouldBe(["e4", "e3"]);
        (await EventIdsAsync(client, only, ("severity", "Critical"), ("correlationId", "corr-a"))).ShouldBeEmpty();
    }

    [Fact]
    public async Task LongestFirst_PutsEventsWithoutADurationLast_AndPagesSliceTheSameOrder()
    {
        var source = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var only = ("sourceId", source.Id.ToString());

        (await EventIdsAsync(client, only, ("sort", "Longest"))).ShouldBe(["e4", "e3", "e2", "e1", "e6", "e5"]);

        using var response = await client.GetAsync(SearchPath(only, ("sort", "longest"), ("pageSize", "2"), ("page", "2")), Cancel);
        var page = await response.ReadJsonAsync<EventSearchResponse>();
        page.Items.Select(item => item.EventId).ShouldBe(["e2", "e1"]);
        (page.Page, page.PageSize, page.TotalCount, page.TotalPages).ShouldBe((2, 2, 6, 3));

        using var beyond = await client.GetAsync(SearchPath(only, ("pageSize", "2"), ("page", "4")), Cancel);
        var empty = await beyond.ReadJsonAsync<EventSearchResponse>();
        (empty.Items.Count, empty.TotalCount, empty.TotalPages).ShouldBe((0, 6, 3));
    }

    [Fact]
    public async Task AnExplicitPeriod_IsEchoedInUtc()
    {
        using var client = api.CreateClientFor(TestPersonas.Auditor);
        var from = new DateTimeOffset(2026, 12, 18, 23, 30, 0, TimeSpan.FromHours(-2));

        using var response = await client.GetAsync(
            SearchPath(("from", from.ToString("O", CultureInfo.InvariantCulture)), ("to", "2026-12-19T12:00Z")), Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Cancel);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("period").GetProperty("from").GetString().ShouldBe("2026-12-19T01:30:00+00:00");
        json.RootElement.GetProperty("period").GetProperty("to").GetString().ShouldBe("2026-12-19T12:00:00+00:00");
    }

    [Fact]
    public async Task InvalidValues_AreExplained_EachUnderItsParameter_AndNothingIsSearched()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync(SearchPath(
            ("from", "yesterday"), ("to", "2026-12-19T10:00:00"), ("severity", "Loud"), ("errorCategory", "Nope"), ("sourceId", "orders-api"),
            ("correlationId", "two words"), ("sort", "slowest"), ("page", "0"), ("pageSize", "500")), Cancel);

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(field => field.Name).ShouldBe(
            ["from", "to", "severity", "errorCategory", "sourceId", "correlationId", "sort", "page", "pageSize"], ignoreOrder: true);
        errors.GetProperty("from")[0].GetString().ShouldBe(
            "from must be a date and time with a time zone, such as 2026-12-19T10:00:00Z (send + as %2B).");
        errors.GetProperty("sort")[0].GetString().ShouldBe("sort must be Newest or Longest.");
    }

    [Fact]
    public async Task AnUnescapedPlus_IsExplained_AndOtherSearchesAreRefusedWithTheirReason()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var plus = await client.GetAsync(EventsPath + "?from=2026-12-19T10:00:00+01:00", Cancel);
        using var tooLong = await client.GetAsync(SearchPath(("from", "2026-11-01T00:00:00Z"), ("to", "2026-12-01T00:00:01Z")), Cancel);
        using var tooDeep = await client.GetAsync(SearchPath(("page", "51"), ("pageSize", "200")), Cancel);
        using var notANumber = await client.GetAsync(SearchPath(("page", "two")), Cancel);

        (await plus.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("from")[0].GetString()!
            .ShouldContain("send + as %2B");
        (await tooLong.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("to")[0].GetString()
            .ShouldBe("The period cannot exceed 30 days.");
        (await tooDeep.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("page")[0].GetString()
            .ShouldBe("Results are available up to item 10,000; narrow the filters to see older items.");
        await notANumber.ShouldBeProblemAsync(400, "bad-request");
    }

    [Fact]
    public async Task Details_ShowTheWholeEvent_WithTheExceptionsMessageAndStackTrace_ToAnOperator()
    {
        var source = await ArrangeAsync();
        var id = await IdOfAsync(source.Id, "e3");
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync($"{EventsPath}/{id}", Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await response.ReadJsonAsync<EventDetails>();
        (details.Id, details.EventId, details.SourceId, details.SourceName).ShouldBe((id, "e3", source.Id, source.Name));
        (details.Severity, details.Endpoint, details.HttpStatus, details.ErrorCategory).ShouldBe(
            (Severity.Error, "POST /api/orders", 500, ErrorCategory.Database));
        details.Exception.ShouldBe(new EventExceptionInfo(
            "Npgsql.PostgresException", "Orders.OrderService.CreateAsync", "23505: duplicate key value violates unique constraint",
            "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42"));
        details.ExceptionDetailsHidden.ShouldBeFalse();
        details.Attributes.ShouldBe(new Dictionary<string, string> { ["release"] = "2026.12.3", ["retries"] = "2" });
    }

    [Fact]
    public async Task AnAuditor_SeesTheEvent_WithoutTheExceptionsMessageAndStackTrace_AndIsToldSo()
    {
        var source = await ArrangeAsync();
        var id = await IdOfAsync(source.Id, "e3");
        using var client = api.CreateClientFor(TestPersonas.Auditor);

        using var response = await client.GetAsync($"{EventsPath}/{id}", Cancel);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Cancel);
        body.ShouldNotContain("23505");
        body.ShouldNotContain("OrderService.cs");
        var details = JsonSerializer.Deserialize<EventDetails>(body, HttpJson.Options)!;
        details.Exception.ShouldBe(new EventExceptionInfo("Npgsql.PostgresException", "Orders.OrderService.CreateAsync", null, null));
        details.ExceptionDetailsHidden.ShouldBeTrue();
        details.Message.ShouldBe("Order creation failed");
        details.Attributes.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ARedactedSecret_NeverComesBack_AndTheRedactionIsCounted()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(key.ApiKey, Event("leak", 1, "Error", """ "message": "login failed with password=hunter2", "attributes": { "token": "hunter2" } """));
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var search = await client.GetAsync(SearchPath(("sourceId", source.Id.ToString())), Cancel);
        var searchBody = await search.Content.ReadAsStringAsync(Cancel);
        var item = JsonSerializer.Deserialize<EventSearchResponse>(searchBody, HttpJson.Options)!.Items.ShouldHaveSingleItem();
        using var details = await client.GetAsync($"{EventsPath}/{item.Id}", Cancel);

        searchBody.ShouldNotContain("hunter2");
        (await details.Content.ReadAsStringAsync(Cancel)).ShouldNotContain("hunter2");
        item.RedactionCount.ShouldBeGreaterThanOrEqualTo(1);
        item.Message.ShouldBe("login failed with password=[REDACTED:secret]");
    }

    [Fact]
    public async Task APersonLimitedToSomeSources_SeesOnlyThose_AndCantTellOtherEventsOrSourcesExist()
    {
        var mine = await ArrangeAsync();
        var theirs = await ArrangeAsync();
        var theirEvent = await IdOfAsync(theirs.Id, "e3");
        await TestUsers.GrantAsync(api, ScopedOperator, [Role.Operator], [mine.Id]);
        using var client = api.CreateClientFor(ScopedOperator);

        var everythingVisible = await SearchAsync(client);
        using var otherSource = await client.GetAsync(SearchPath(("sourceId", theirs.Id.ToString())), Cancel);
        var unknownSourceId = Guid.NewGuid();
        using var unknownSource = await client.GetAsync(SearchPath(("sourceId", unknownSourceId.ToString())), Cancel);
        using var otherEvent = await client.GetAsync($"{EventsPath}/{theirEvent}", Cancel);
        using var unknownEvent = await client.GetAsync($"{EventsPath}/{Guid.NewGuid()}", Cancel);
        using var ownEvent = await client.GetAsync($"{EventsPath}/{await IdOfAsync(mine.Id, "e3")}", Cancel);

        everythingVisible.Items.ShouldAllBe(item => item.SourceId == mine.Id);
        everythingVisible.TotalCount.ShouldBe(6);

        var refusedOther = (await otherSource.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("sourceId")[0].GetString();
        var refusedUnknown = (await unknownSource.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("sourceId")[0].GetString();
        refusedOther.ShouldBe($"The source {theirs.Id} doesn't exist or isn't one you can see.");
        refusedUnknown.ShouldBe($"The source {unknownSourceId} doesn't exist or isn't one you can see.");

        var hidden = await otherEvent.ShouldBeProblemAsync(404, "not-found");
        var missing = await unknownEvent.ShouldBeProblemAsync(404, "not-found");
        StoredRecords.WithoutRequestIds(hidden).ShouldBe(StoredRecords.WithoutRequestIds(missing));
        ownEvent.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnOperatorForAllSources_CanChooseAnySource_ButNotOneThatDoesntExist()
    {
        var first = await ArrangeAsync();
        var second = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);

        var both = await SearchAsync(client, ("sourceId", first.Id.ToString()), ("sourceId", second.Id.ToString()), ("severity", "Critical"));
        var unknown = Guid.NewGuid();
        using var refused = await client.GetAsync(SearchPath(("sourceId", first.Id.ToString()), ("sourceId", unknown.ToString())), Cancel);

        both.Items.Select(item => item.SourceId).ShouldBe([second.Id, first.Id], ignoreOrder: true);
        (await refused.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("sourceId")[0].GetString()
            .ShouldBe($"The source {unknown} doesn't exist or isn't one you can see.");
    }

    [Fact]
    public async Task SearchesAndDetails_LogNoDatabaseWarnings()
    {
        var source = await ArrangeAsync();
        var id = await IdOfAsync(source.Id, "e3");
        using var client = api.CreateClientFor(TestPersonas.Operator);
        string[] paths =
        [
            SearchPath(("sourceId", source.Id.ToString()), ("severity", "Error"), ("endpoint", "POST /api/orders")),
            SearchPath(("sort", "Longest"), ("correlationId", "corr-b")),
            $"{EventsPath}/{id}",
            "/api/v1/me/sources",
        ];

        foreach (var path in paths)
        {
            using var response = await client.GetAsync(path, Cancel);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        api.Factory.Logs.Lines.ShouldNotContain(line => line.StartsWith("Warning Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    /// <summary>
    /// A fresh source with six events, one second apart: e1 to e6. Each test reads only its own source, because the
    /// class's tests share one database.
    /// </summary>
    private async Task<SourceDetails> ArrangeAsync()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(
            key.ApiKey,
            Event("e1", 1, "Information", """ "environment": "production", "endpoint": "GET /api/orders/7", "httpStatus": 200, "durationMs": 12.5, "correlationId": "corr-a" """),
            Event("e2", 2, "Warning", """ "environment": "production", "endpoint": "GET /api/orders/8", "httpStatus": 429, "durationMs": 40, "errorCategory": "RateLimited", "correlationId": "corr-a" """),
            Event("e3", 3, "Error", """
                "environment": "production", "endpoint": "POST /api/orders", "httpStatus": 500, "durationMs": 812.4,
                "message": "Order creation failed", "errorCategory": "Database", "correlationId": "corr-b",
                "exception": { "type": "Npgsql.PostgresException", "message": "23505: duplicate key value violates unique constraint",
                               "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42" },
                "attributes": { "release": "2026.12.3", "retries": 2 }
                """),
            Event("e4", 4, "Critical", """
                "environment": "staging", "endpoint": "POST /api/payments", "httpStatus": 503, "durationMs": 3000,
                "errorCategory": "ExternalService", "correlationId": "corr-c",
                "exception": { "type": "System.Net.Http.HttpRequestException", "message": "Connection refused",
                               "stackTrace": "   at Payments.Gateway.ChargeAsync(Charge charge) in /src/Payments/Gateway.cs:line 88" }
                """),
            Event("e5", 5, "Error", """ "errorCategory": "Timeout" """),
            Event("e6", 6, "Information", """ "environment": "production", "endpoint": "GET /api/orders/9", "httpStatus": 200, "correlationId": "corr-b" """));
        return source;
    }

    private static string Event(string eventId, double second, string severity, string? fields = null) =>
        $$"""{ "eventId": "{{eventId}}", "occurredAt": "{{Time(second)}}", "severity": "{{severity}}"{{(fields is null ? "" : ", " + fields)}} }""";

    private static string Time(double second) => Start.AddSeconds(second).ToString("O", CultureInfo.InvariantCulture);

    private static async Task<EventSearchResponse> SearchAsync(HttpClient client, params (string Name, string Value)[] parameters)
    {
        using var response = await client.GetAsync(SearchPath(parameters), Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<EventSearchResponse>();
    }

    private static async Task<List<string>> EventIdsAsync(HttpClient client, params (string Name, string Value)[] parameters) =>
        [.. (await SearchAsync(client, parameters)).Items.Select(item => item.EventId)];

    /// <summary>The stored ID of a source's event, found the way an operator would.</summary>
    private async Task<Guid> IdOfAsync(Guid sourceId, string eventId)
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var result = await SearchAsync(client, ("sourceId", sourceId.ToString()));
        return result.Items.Single(item => item.EventId == eventId).Id;
    }
}
