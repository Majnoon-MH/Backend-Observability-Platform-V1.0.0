using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Hosting;

/// <summary>
/// <c>docs/api/openapi.json</c> is the published contract for the front-end (D-066): exactly what the API serves, so a
/// contract change always shows up in a diff. <c>properties/scripts/openapi.ps1</c> writes it.
/// </summary>
public sealed class OpenApiContractTests(PostgresServerFixture server)
{
    private const string UpdateVariable = "UPDATE_OPENAPI_CONTRACT";

    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task TheServedDocument_IsThePublishedContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(
            database.ApplicationConnectionString, new Dictionary<string, string?> { ["OpenApi:Enabled"] = "true" });
        using var client = factory.CreateClient();
        var path = RepositoryRoot.Combine("docs", "api", "openapi.json");

        var served = Normalize(await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), cancellationToken));
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "true")
        {
            await File.WriteAllTextAsync(path, served, cancellationToken);
        }

        File.Exists(path).ShouldBeTrue("Run properties/scripts/openapi.ps1 to publish the contract.");
        var published = await File.ReadAllTextAsync(path, cancellationToken);
        FirstDifference(published, served).ShouldBeNull(
            "The API's contract changed. If that is intended, run properties/scripts/openapi.ps1, review the diff, and add a row to docs/hand-off.md section 13.");
    }

    /// <summary>Without <c>servers</c>, which only repeats the address of the request.</summary>
    private static string Normalize(string document)
    {
        var root = JsonNode.Parse(document)!.AsObject();
        root.Remove("servers");
        return root.ToJsonString(Readable) + "\n";
    }

    private static string? FirstDifference(string published, string served)
    {
        var before = published.Split('\n');
        var after = served.Split('\n');
        for (var line = 0; line < Math.Max(before.Length, after.Length); line++)
        {
            var old = line < before.Length ? before[line] : null;
            var current = line < after.Length ? after[line] : null;
            if (old != current)
            {
                return $"line {line + 1}: published '{old?.Trim()}', served '{current?.Trim()}'";
            }
        }

        return null;
    }
}
