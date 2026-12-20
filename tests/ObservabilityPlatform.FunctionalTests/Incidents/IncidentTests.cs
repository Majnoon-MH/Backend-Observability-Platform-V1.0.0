using System.Globalization;
using System.Net;
using System.Text;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Incidents;

/// <summary>
/// Incidents through the whole pipeline (spec F4, F5, Workflows B and C; AC-09 to AC-12, AC-21): repeated failures
/// form one incident, people review it with optimistic concurrency and the transition table, every change is kept in
/// the history and the audit log, and nothing outside a person's sources can be seen or changed.
/// </summary>
public sealed class IncidentTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public const string IncidentsPath = "/api/v1/incidents";

    private static readonly DateTimeOffset Start =
        new DateTimeOffset(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero).AddMinutes(-40);

    private static readonly TestPersona ScopedOperator = new("incident-operator-1", "Ines Incident", [], AllSources: false);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RepeatedFailures_FormOneIncident_ShowingWhatHappenedAndWhen()
    {
        var (source, _) = await ArrangeAsync();
        using var client = api.CreateClientFor(TestPersonas.Operator);

        var list = await GetAsync<PagedResponse<IncidentListItem>>(client, $"{IncidentsPath}?sourceId={source.Id}");

        list.Items.Count.ShouldBe(2);
        list.Items[0].ExceptionType.ShouldBe("System.TimeoutException", "the other failure was seen last");
        var repeated = list.Items.Single(item => item.OccurrenceCount == 3);
        (repeated.Title, repeated.ExceptionType, repeated.Location, repeated.Endpoint, repeated.Environment).ShouldBe(
            ("PostgresException at Orders.OrderService.CreateAsync (POST /api/orders/{id})", "Npgsql.PostgresException",
                "Orders.OrderService.CreateAsync", "POST /api/orders/{id}", "production"));
        (repeated.OccurrenceCount, repeated.Severity, repeated.Status, repeated.StatusVersion).ShouldBe((3, Severity.Critical, IncidentStatus.New, 1));
        (repeated.FirstSeenAt, repeated.LastSeenAt).ShouldBe((Start.AddSeconds(1), Start.AddSeconds(3)));
        (repeated.SourceId, repeated.SourceName).ShouldBe((source.Id, source.Name));

        var details = await GetAsync<IncidentDetails>(client, $"{IncidentsPath}/{repeated.Id}");
        details.AllowedNextStatuses.ShouldBe([IncidentStatus.Reviewed, IncidentStatus.Muted]);
        (details.StatusChangedAt, details.StatusChangedBy, details.LastReviewedAt).ShouldBe((null, null, null));

        var events = await GetAsync<EventPage>(client, $"{IncidentsPath}/{repeated.Id}/events");
        events.Items.Select(item => item.EventId).ShouldBe(["i3", "i2", "i1"]);
        events.Items.ShouldAllBe(item => item.IncidentId == repeated.Id);
        (events.TotalCount, events.TotalCountCapped).ShouldBe((3, false));

        var linked = await GetAsync<EventSearchResponse>(client, EventSetup.SearchPath(("sourceId", source.Id.ToString()), ("correlationId", "inc-1")));
        linked.Items.ShouldHaveSingleItem().IncidentId.ShouldBe(repeated.Id);
    }

    [Fact]
    public async Task AReview_IsKeptInTheHistoryAndTheAudit_AndLaterOccurrencesCountSinceTheReview()
    {
        var (source, key) = await ArrangeAsync();
        var incident = await RepeatedIncidentAsync(source.Id);
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await PostAsync(client, incident.Id, """{ "status": "Reviewed", "note": "  Known issue, fix scheduled  ", "expectedVersion": 1 }""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var reviewed = await response.ReadJsonAsync<IncidentDetails>();
        (reviewed.Status, reviewed.StatusVersion, reviewed.OccurrencesSinceReview).ShouldBe((IncidentStatus.Reviewed, 2, 0));
        reviewed.StatusChangedBy!.DisplayName.ShouldBe(TestPersonas.Operator.DisplayName);
        reviewed.LastReviewedAt.ShouldBe(reviewed.StatusChangedAt);
        reviewed.AllowedNextStatuses.ShouldBe([IncidentStatus.Muted, IncidentStatus.Reopened]);

        var history = await GetAsync<PagedResponse<IncidentHistoryItem>>(client, $"{IncidentsPath}/{incident.Id}/history");
        var entry = history.Items.ShouldHaveSingleItem();
        (entry.FromStatus, entry.ToStatus, entry.Note, entry.ChangedBy).ShouldBe(
            (IncidentStatus.New, IncidentStatus.Reviewed, "Known issue, fix scheduled", reviewed.StatusChangedBy));
        entry.ChangedAt.ShouldBe(reviewed.StatusChangedAt!.Value);

        var audit = (await api.AuditEntriesAsync(AuditActions.IncidentStatusChanged))
            .Where(candidate => candidate.TargetId == incident.Id.ToString()).ShouldHaveSingleItem();
        (audit.TargetType, audit.ActorDisplay, audit.Note).ShouldBe((AuditTargets.Incident, TestPersonas.Operator.DisplayName, "Known issue, fix scheduled"));
        StoredRecords.Json(audit.Before).GetProperty("status").GetString().ShouldBe("New");
        StoredRecords.Json(audit.After).GetProperty("statusVersion").GetInt32().ShouldBe(2);

        await api.IngestAsync(key.ApiKey, Failure("i4", reviewed.StatusChangedAt.Value.AddSeconds(2), "Error", "POST /api/orders/7"));
        var later = await GetAsync<IncidentDetails>(client, $"{IncidentsPath}/{incident.Id}");
        (later.Status, later.StatusVersion, later.OccurrenceCount, later.OccurrencesSinceReview).ShouldBe((IncidentStatus.Reviewed, 2, 4, 1));
    }

    [Fact]
    public async Task StatusChanges_FollowTheTransitionTable()
    {
        var (source, _) = await ArrangeAsync();
        var incident = await RepeatedIncidentAsync(source.Id);
        using var client = api.CreateClientFor(TestPersonas.Operator);

        (await ChangeAsync(client, incident.Id, "Muted", 1)).Status.ShouldBe(IncidentStatus.Muted);
        (await ChangeAsync(client, incident.Id, "reopened", 2)).Status.ShouldBe(IncidentStatus.Reopened);
        (await ChangeAsync(client, incident.Id, "Reviewed", 3)).Status.ShouldBe(IncidentStatus.Reviewed);
        using var backToNew = await PostAsync(client, incident.Id, """{ "status": "New", "expectedVersion": 4 }""");
        using var same = await PostAsync(client, incident.Id, """{ "status": "Reviewed", "expectedVersion": 4 }""");

        (await backToNew.ShouldBeProblemAsync(409, "invalid-status-transition")).GetProperty("detail").GetString()
            .ShouldBe("An incident can't move from Reviewed to New.");
        (await same.ShouldBeProblemAsync(409, "invalid-status-transition")).GetProperty("detail").GetString()
            .ShouldBe("The incident is already Reviewed.");
        var history = await GetAsync<PagedResponse<IncidentHistoryItem>>(client, $"{IncidentsPath}/{incident.Id}/history");
        history.Items.Select(item => item.ToStatus).ShouldBe([IncidentStatus.Reviewed, IncidentStatus.Reopened, IncidentStatus.Muted]);
    }

    [Fact]
    public async Task TwoPeopleWithTheSameVersion_TheSecondGetsAConcurrencyConflict()
    {
        var (source, _) = await ArrangeAsync();
        var incident = await RepeatedIncidentAsync(source.Id);
        using var first = api.CreateClientFor(TestPersonas.Operator);
        using var second = api.CreateClientFor(TestPersonas.SuperAdministrator);

        using var won = await PostAsync(first, incident.Id, """{ "status": "Reviewed", "expectedVersion": 1 }""");
        using var lost = await PostAsync(second, incident.Id, """{ "status": "Muted", "expectedVersion": 1 }""");

        won.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await lost.ShouldBeProblemAsync(409, "concurrency-conflict")).GetProperty("detail").GetString()
            .ShouldBe("Someone else changed this incident's status. Reload it and try again.");
        (await GetAsync<IncidentDetails>(first, $"{IncidentsPath}/{incident.Id}")).Status.ShouldBe(IncidentStatus.Reviewed);
    }

    [Fact]
    public async Task InvalidRequests_AreExplained_AndChangeNothing()
    {
        var (source, _) = await ArrangeAsync();
        var incident = await RepeatedIncidentAsync(source.Id);
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var empty = await PostAsync(client, incident.Id, "{}");
        using var longNote = await PostAsync(client, incident.Id, $$"""{ "status": "Muted", "note": "{{new string('n', 1_001)}}", "expectedVersion": 1 }""");
        using var notJson = await PostAsync(client, incident.Id, "{ status: Muted");
        using var search = await client.GetAsync($"{IncidentsPath}?status=Fixed&severity=Loud&sort=Newest&from=yesterday", Cancel);

        (await empty.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").EnumerateObject().Select(field => field.Name)
            .ShouldBe(["status", "expectedVersion"], ignoreOrder: true);
        (await longNote.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("note")[0].GetString()
            .ShouldBe("The note must not be longer than 1000 characters.");
        await notJson.ShouldBeProblemAsync(400, "bad-request");
        (await search.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").EnumerateObject().Select(field => field.Name)
            .ShouldBe(["status", "severity", "sort", "from"], ignoreOrder: true);
        (await GetAsync<IncidentDetails>(client, $"{IncidentsPath}/{incident.Id}")).StatusVersion.ShouldBe(1);
    }

    [Fact]
    public async Task AnAuditor_ReadsIncidentsAndTheirHistory_ButCantChangeAStatus()
    {
        var (source, _) = await ArrangeAsync();
        var incident = await RepeatedIncidentAsync(source.Id);
        using var auditor = api.CreateClientFor(TestPersonas.Auditor);

        using var history = await auditor.GetAsync($"{IncidentsPath}/{incident.Id}/history", Cancel);
        using var change = await PostAsync(auditor, incident.Id, """{ "status": "Reviewed", "expectedVersion": 1 }""");

        history.StatusCode.ShouldBe(HttpStatusCode.OK);
        await change.ShouldBeProblemAsync(403, "forbidden");
    }

    [Fact]
    public async Task APersonLimitedToSomeSources_CanNeitherSeeNorChangeOtherIncidents()
    {
        var (mine, _) = await ArrangeAsync();
        var (theirs, _) = await ArrangeAsync();
        var ownIncident = await RepeatedIncidentAsync(mine.Id);
        var otherIncident = await RepeatedIncidentAsync(theirs.Id);
        await TestUsers.GrantAsync(api, ScopedOperator, [Role.Operator], [mine.Id]);
        using var client = api.CreateClientFor(ScopedOperator);
        var unknown = Guid.NewGuid();

        var visible = await GetAsync<PagedResponse<IncidentListItem>>(client, IncidentsPath);
        using var otherSource = await client.GetAsync($"{IncidentsPath}?sourceId={theirs.Id}", Cancel);

        visible.Items.ShouldAllBe(item => item.SourceId == mine.Id);
        visible.Items.ShouldContain(item => item.Id == ownIncident.Id);
        (await otherSource.ShouldBeProblemAsync(400, "validation-failed")).GetProperty("errors").GetProperty("sourceId")[0].GetString()
            .ShouldBe($"The source {theirs.Id} doesn't exist or isn't one you can see.");
        foreach (var path in new[] { "", "/events", "/history" })
        {
            using var hidden = await client.GetAsync($"{IncidentsPath}/{otherIncident.Id}{path}", Cancel);
            using var missing = await client.GetAsync($"{IncidentsPath}/{unknown}{path}", Cancel);
            StoredRecords.WithoutRequestIds(await hidden.ShouldBeProblemAsync(404, "not-found"))
                .ShouldBe(StoredRecords.WithoutRequestIds(await missing.ShouldBeProblemAsync(404, "not-found")));
        }

        using var change = await PostAsync(client, otherIncident.Id, """{ "status": "Muted", "expectedVersion": 1 }""");
        await change.ShouldBeProblemAsync(404, "not-found");
        using var operatorClient = api.CreateClientFor(TestPersonas.Operator);
        (await GetAsync<IncidentDetails>(operatorClient, $"{IncidentsPath}/{otherIncident.Id}")).StatusVersion.ShouldBe(1);
    }

    /// <summary>
    /// A fresh source reports the same failure three times (one of them Critical, with IDs in the path), another failure
    /// once, and a plain event: two incidents.
    /// </summary>
    private async Task<(SourceDetails Source, CreatedSourceKey Key)> ArrangeAsync()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(
            key.ApiKey,
            Failure("i1", Start.AddSeconds(1), "Error", "POST /api/orders/41"),
            Failure("i2", Start.AddSeconds(2), "Critical", "POST /api/orders/42"),
            Failure("i3", Start.AddSeconds(3), "Error", "post /api/orders/43", """ "correlationId": "inc-1" """),
            $$"""
            { "eventId": "other", "occurredAt": "{{Iso(Start.AddSeconds(4))}}", "severity": "Error", "endpoint": "GET /api/health",
              "exception": { "type": "System.TimeoutException", "stackTrace": "   at Health.Probe.CheckAsync() in /src/Health/Probe.cs:line 9" } }
            """,
            $$"""{ "eventId": "plain", "occurredAt": "{{Iso(Start.AddSeconds(5))}}", "severity": "Information" }""");
        return (source, key);
    }

    private static string Failure(string eventId, DateTimeOffset occurredAt, string severity, string endpoint, string? extra = null) =>
        $$"""
        { "eventId": "{{eventId}}", "occurredAt": "{{Iso(occurredAt)}}", "severity": "{{severity}}", "environment": "production",
          "endpoint": "{{endpoint}}", "httpStatus": 500,
          "exception": { "type": "Npgsql.PostgresException", "message": "23505: duplicate key",
                         "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line {{eventId.Length * 7}}" }
          {{(extra is null ? "" : ", " + extra)}} }
        """;

    private static string Iso(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private async Task<IncidentListItem> RepeatedIncidentAsync(Guid sourceId)
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);
        var list = await GetAsync<PagedResponse<IncidentListItem>>(client, $"{IncidentsPath}?sourceId={sourceId}&sort=Occurrences");
        return list.Items[0];
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<T>();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid incidentId, string json) =>
        client.PostAsync($"{IncidentsPath}/{incidentId}/status-changes", new StringContent(json, Encoding.UTF8, "application/json"), Cancel);

    private static async Task<IncidentDetails> ChangeAsync(HttpClient client, Guid incidentId, string status, int expectedVersion)
    {
        using var response = await PostAsync(client, incidentId, $$"""{ "status": "{{status}}", "expectedVersion": {{expectedVersion}} }""");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<IncidentDetails>();
    }
}
