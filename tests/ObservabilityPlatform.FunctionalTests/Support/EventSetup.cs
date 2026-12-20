using System.Net;
using System.Text;
using ObservabilityPlatform.Contracts.Ingestion;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>Stores events the way reporting applications do: through ingestion, with the source's API key.</summary>
public static class EventSetup
{
    public const string IngestPath = "/api/v1/ingest/events";
    public const string EventsPath = "/api/v1/events";

    /// <summary>Sends <paramref name="events"/> (JSON objects) in one batch; every one must be accepted.</summary>
    public static async Task<IngestEventsResponse> IngestAsync(this ApiFixture api, string apiKey, params IEnumerable<string> events)
    {
        ArgumentNullException.ThrowIfNull(api);
        using var client = api.CreateClientWithApiKey(apiKey);
        using var content = new StringContent("{ \"events\": [" + string.Join(",", events) + "] }", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(IngestPath, content, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.ReadJsonAsync<IngestEventsResponse>();
        result.Rejected.ShouldBe(0, "every arranged event must be accepted");
        return result;
    }

    /// <summary><see cref="EventsPath"/> with each parameter escaped, so <c>+</c> in an offset arrives as <c>+</c>.</summary>
    public static string SearchPath(params IEnumerable<(string Name, string Value)> parameters)
    {
        var query = string.Join("&", parameters.Select(parameter => parameter.Name + "=" + Uri.EscapeDataString(parameter.Value)));
        return query.Length == 0 ? EventsPath : EventsPath + "?" + query;
    }
}
