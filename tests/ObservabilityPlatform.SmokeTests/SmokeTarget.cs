namespace ObservabilityPlatform.SmokeTests;

/// <summary>The environment under test, from <c>SMOKE_BASE_URL</c> (for example <c>http://localhost:8080</c>).</summary>
internal static class SmokeTarget
{
    public const string BaseUrlVariable = "SMOKE_BASE_URL";

    public static HttpClient CreateClient()
    {
        var baseUrl = Environment.GetEnvironmentVariable(BaseUrlVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(baseUrl), $"{BaseUrlVariable} is not set; there is no environment to smoke-test.");

        return new HttpClient { BaseAddress = new Uri(baseUrl!), Timeout = TimeSpan.FromSeconds(10) };
    }
}
