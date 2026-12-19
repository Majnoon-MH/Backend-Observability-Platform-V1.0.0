using System.Net;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>Arranges sources and keys through the API, as an administrator with MFA.</summary>
public static class SourceSetup
{
    public const string SourcesPath = "/api/v1/admin/sources";

    /// <summary>A valid source name that no other test uses (names are unique, ignoring case).</summary>
    public static string UniqueName(string prefix = "Source") => $"{prefix} {Guid.NewGuid():N}";

    public static async Task<SourceDetails> RegisterSourceAsync(this ApiFixture api, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var response = await admin.PostJsonAsync(SourcesPath, new RegisterSourceRequest(name ?? UniqueName(), "Created by a test."));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await response.ReadJsonAsync<SourceDetails>();
    }

    public static async Task<CreatedSourceKey> CreateKeyAsync(this ApiFixture api, Guid sourceId, string? label = "test key")
    {
        ArgumentNullException.ThrowIfNull(api);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var response = await admin.PostJsonAsync($"{SourcesPath}/{sourceId}/keys", new CreateSourceKeyRequest(label, null));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await response.ReadJsonAsync<CreatedSourceKey>();
    }

    public static async Task<(SourceDetails Source, CreatedSourceKey Key)> CreateSourceWithKeyAsync(this ApiFixture api)
    {
        var source = await api.RegisterSourceAsync();
        return (source, await api.CreateKeyAsync(source.Id));
    }

    public static async Task<SourceDetails> ChangeSourceStatusAsync(this ApiFixture api, Guid sourceId, string action)
    {
        ArgumentNullException.ThrowIfNull(api);
        using var admin = api.CreateClientFor(TestPersonas.Administrator, mfa: true);
        using var response = await admin.PostEmptyAsync($"{SourcesPath}/{sourceId}/{action}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<SourceDetails>();
    }

    /// <summary>A client that presents <paramref name="apiKey"/> the way reporting applications do.</summary>
    public static HttpClient CreateClientWithApiKey(this ApiFixture api, string apiKey)
    {
        ArgumentNullException.ThrowIfNull(api);
        var client = api.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "ApiKey " + apiKey).ShouldBeTrue();
        return client;
    }
}
