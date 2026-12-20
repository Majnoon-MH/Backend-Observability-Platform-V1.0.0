using System.Net.Http.Headers;

namespace ObservabilityPlatform.SmokeTests;

/// <summary>
/// The environment under test, from <c>SMOKE_BASE_URL</c> (for example <c>http://localhost:8080</c>), and optionally
/// <c>SMOKE_INGEST_KEY</c>, the API key of a source set aside for the ingestion round trip, and
/// <c>SMOKE_ACCESS_TOKEN</c>, an access token of the smoke user obtained just before the run (never a password, D-052).
/// </summary>
internal static class SmokeTarget
{
    public const string BaseUrlVariable = "SMOKE_BASE_URL";
    public const string ApiKeyVariable = "SMOKE_INGEST_KEY";
    public const string AccessTokenVariable = "SMOKE_ACCESS_TOKEN";
    public const string EventsPath = "/api/v1/ingest/events";

    public static HttpClient CreateClient()
    {
        var baseUrl = Environment.GetEnvironmentVariable(BaseUrlVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(baseUrl), $"{BaseUrlVariable} is not set; there is no environment to smoke-test.");

        return new HttpClient { BaseAddress = new Uri(baseUrl!), Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>A client that presents the smoke source's key; skips the test when none is configured.</summary>
    public static HttpClient CreateIngestionClient()
    {
        var apiKey = Environment.GetEnvironmentVariable(ApiKeyVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(apiKey), $"{ApiKeyVariable} is not set; the ingestion round trip needs a smoke source's key.");

        var client = CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "ApiKey " + apiKey);
        return client;
    }

    /// <summary>A client that acts as the smoke user; skips the test when no token is configured.</summary>
    public static HttpClient CreatePersonClient()
    {
        var accessToken = Environment.GetEnvironmentVariable(AccessTokenVariable);
        Assert.SkipWhen(
            string.IsNullOrWhiteSpace(accessToken), $"{AccessTokenVariable} is not set; reading the smoke event back needs the smoke user's token.");

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }
}
