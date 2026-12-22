using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>
/// The log levels of <c>appsettings.json</c>, which production uses, never let payloads, search terms, notes or
/// people's details into the log (spec S4, S8, D-063), even when they aren't secrets and the request fails.
/// </summary>
public sealed class LogHygieneTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Canary = "logcanary";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProductionLogs_ContainNoPayloadsSearchTermsNotesOrPersonalData()
    {
        var (source, key) = await api.CreateSourceWithKeyAsync();
        await api.IngestAsync(key.ApiKey, $$"""
            {
              "eventId": "{{Canary}}-event", "occurredAt": "{{DateTimeOffset.UtcNow.AddMinutes(-1):O}}", "severity": "Error",
              "environment": "{{Canary}}-env", "endpoint": "/{{Canary}}/path", "message": "{{Canary}} message", "correlationId": "{{Canary}}-correlation",
              "exception": { "type": "{{Canary}}.Exception", "message": "{{Canary}} exception", "stackTrace": "   at {{Canary}}.Run()" },
              "attributes": { "{{Canary}}": "{{Canary}} value" }
            }
            """);
        using (var reporter = api.CreateClientWithApiKey(key.ApiKey))
        {
            using var rejected = await reporter.PostAsync(EventSetup.IngestPath, Json($$"""{ "events": [ { "eventId": "{{Canary}} !", "severity": "{{Canary}}" } ] }"""), Cancel);
            using var malformed = await reporter.PostAsync(EventSetup.IngestPath, Json($$"""{ "events": [ {{Canary}} ] }"""), Cancel);
            rejected.StatusCode.ShouldBe(HttpStatusCode.OK);
            malformed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        var person = new TestPersona(Canary + "-subject", Canary + " person", [], AllSources: false);
        (await TestUsers.IdOfAsync(api, person)).ShouldNotBe(Guid.Empty);
        using (var client = api.CreateClientFor(TestPersonas.Operator))
        {
            using var found = await client.GetAsync(EventSetup.SearchPath(("endpoint", $"/{Canary}/path"), ("correlationId", Canary + "-correlation")), Cancel);
            using var invalid = await client.GetAsync($"{EventSetup.EventsPath}?severity={Canary}", Cancel);
            using var listed = await client.GetAsync($"/api/v1/incidents?sourceId={source.Id}", Cancel);
            var incident = (await listed.ReadJsonAsync<PagedResponse<IncidentListItem>>()).Items.ShouldHaveSingleItem();
            using var reviewed = await client.PostJsonAsync(
                $"/api/v1/incidents/{incident.Id}/status-changes", new { status = "Reviewed", note = Canary + " note", expectedVersion = 1 });
            using var stale = await client.PostJsonAsync(
                $"/api/v1/incidents/{incident.Id}/status-changes", new { status = "Muted", note = Canary + " note", expectedVersion = 1 });
            found.StatusCode.ShouldBe(HttpStatusCode.OK);
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            reviewed.StatusCode.ShouldBe(HttpStatusCode.OK);
            stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        using (var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true))
        {
            using var people = await admin.GetAsync($"{TestUsers.UsersPath}?query={Canary}", Cancel);
            people.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var written = ProductionLines();

        written.ShouldContain(line => line.Contains("[1010]", StringComparison.Ordinal), "the submissions are logged, so the filter works");
        written.ShouldNotContain(line => line.Contains(Canary, StringComparison.OrdinalIgnoreCase));
        api.Factory.Logs.Lines.ShouldContain(line => line.Contains(Canary, StringComparison.Ordinal), "the framework's own request logs would show it: their level matters");
    }

    /// <summary>The captured lines that the levels configured in <c>appsettings.json</c> let through, and every scope.</summary>
    private List<string> ProductionLines()
    {
        using var factory = LoggerFactory.Create(logging => logging
            .AddConfiguration(api.Factory.Services.GetRequiredService<IConfiguration>().GetSection("Logging"))
            .AddProvider(new EverythingProvider()));
        return [.. api.Factory.Logs.Lines.Where(line =>
        {
            var words = line.Split(' ', 3);
            return words[0] == "scope" || factory.CreateLogger(words[1].Split('[')[0]).IsEnabled(Enum.Parse<LogLevel>(words[0]));
        })];
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>A provider that accepts every level, so only the configured levels decide.</summary>
    private sealed class EverythingProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new EverythingLogger();

        public void Dispose()
        {
        }

        private sealed class EverythingLogger : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
            }
        }
    }
}
