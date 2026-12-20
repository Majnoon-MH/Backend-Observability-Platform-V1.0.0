using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>Workflow A's first steps: an administrator (with a second factor) registers a source and gives it a key.</summary>
public static class SourceSetup
{
    public static readonly Uri SourcesPath = new("/api/v1/admin/sources", UriKind.Relative);

    public static async Task<(Guid SourceId, string ApiKey)> CreateSourceWithKeyAsync(this E2EEnvironment environment, string purpose)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var administrator = environment.ApiClient(await environment.AccessTokenAsync(DevUser.Administrator));
        using var registered = await administrator.PostAsJsonAsync(
            SourcesPath, new { name = $"E2E {purpose} {Guid.NewGuid():N}", description = "Reports events in the E2E tests." }, cancellationToken);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var sourceId = (await registered.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("id").GetGuid();
        using var created = await administrator.PostAsJsonAsync(
            new Uri($"{SourcesPath}/{sourceId}/keys", UriKind.Relative), new { label = "e2e" }, cancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var apiKey = (await created.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("apiKey").GetString();
        return (sourceId, apiKey.ShouldNotBeNull());
    }

    /// <summary>A client that presents <paramref name="apiKey"/> the way reporting applications do.</summary>
    public static HttpClient SourceClient(this E2EEnvironment environment, string apiKey)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var client = environment.ApiClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "ApiKey " + apiKey).ShouldBeTrue();
        return client;
    }
}
