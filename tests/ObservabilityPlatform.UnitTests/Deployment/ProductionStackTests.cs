using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.Deployment;

/// <summary>
/// The production stack (D-065, OPERATIONS section 6): only the proxy is reachable, versions are pinned, no password has
/// a default, and the realm that goes to production holds nothing that belongs to development.
/// </summary>
public sealed partial class ProductionStackTests
{
    private static readonly string Compose = Read("compose.yaml");
    private static readonly string Template = Read(".env.example");

    [Fact]
    public void OnlyTheProxy_PublishesPorts()
    {
        var publishing = Services().Where(service => service.Value.Contains("\n    ports:", StringComparison.Ordinal)).Select(service => service.Key);

        publishing.ShouldBe(["proxy"]);
        Services()["postgres"].ShouldContain("networks: [data]");
        Compose.ShouldContain("  data:\n    internal: true\n");
    }

    [Fact]
    public void EveryImage_NamesItsVersion()
    {
        var images = Image().Matches(Compose).Select(match => match.Groups["image"].Value).ToList();

        images.Count.ShouldBe(4);
        images.Where(image => !image.StartsWith("${API_IMAGE:?", StringComparison.Ordinal))
            .ShouldAllBe(image => image.Contains(':') && !image.EndsWith(":latest"));
    }

    [Fact]
    public void EveryPassword_IsRequired_AndTheTemplateGivesNone()
    {
        var passwords = Variable().Matches(Compose).Select(match => match.Groups["name"].Value)
            .Where(name => name.EndsWith("_PASSWORD", StringComparison.Ordinal)).Distinct().ToList();

        passwords.Count.ShouldBe(5);
        foreach (var password in passwords)
        {
            Compose.ShouldContain($"${{{password}:?");
            Template.ShouldContain($"\n{password}=change-me\n");
        }
    }

    [Fact]
    public void TheApi_RunsAsInProduction_WithTheLeastPrivilegedRole()
    {
        var api = Services()["api"];

        api.ShouldContain("ASPNETCORE_ENVIRONMENT: Production");
        api.ShouldContain("Username=observability_app;");
        api.ShouldContain("Authentication__Authority: https://");
        api.ShouldNotContain("PlatformMigrations");
        api.ShouldNotContain("RequireHttpsMetadata");
        api.ShouldNotContain("OpenApi__Enabled");
    }

    /// <summary>The API and Keycloak believe forwarded addresses only from the proxy, so nothing else may get its address (IS-045).</summary>
    [Fact]
    public void TheProxysAddress_IsTheTrustedOne_AndNeverGivenToAnotherService()
    {
        Services()["proxy"].ShouldContain("ipv4_address: 172.30.90.2\n");
        Services()["api"].ShouldContain("ReverseProxy__KnownProxies__0: 172.30.90.2\n");
        Services()["keycloak"].ShouldContain("KC_PROXY_TRUSTED_ADDRESSES: 172.30.90.2\n");
        Compose.ShouldContain("        - subnet: 172.30.90.0/24\n");
        Compose.ShouldContain("          ip_range: 172.30.90.128/25\n");
    }

    /// <summary>Traefik runs template expressions inside comments too, and a broken one loads no route at all (IS-046).</summary>
    [Fact]
    public void TheProxyRoutes_HaveNoTemplateExpressionInAComment()
    {
        var comments = Read("traefik/dynamic.yaml").Split('\n').Where(line => line.TrimStart().StartsWith('#')).ToList();

        comments.ShouldNotBeEmpty();
        comments.ShouldAllBe(comment => !comment.Contains("{{"));
    }

    /// <summary>Only the realm's own pages are open to everyone; the admin console and the master realm are not.</summary>
    [Fact]
    public void KeycloaksAdministration_IsLimitedToTheAdminNetworks()
    {
        var routes = Read("traefik/dynamic.yaml");
        var open = routes[routes.IndexOf("    identity:\n", StringComparison.Ordinal)..routes.IndexOf("    identity-admin:\n", StringComparison.Ordinal)];
        var limited = routes[routes.IndexOf("    identity-admin:\n", StringComparison.Ordinal)..routes.IndexOf("  middlewares:\n", StringComparison.Ordinal)];

        open.ShouldContain("(PathPrefix(`/realms/observability/`) || PathPrefix(`/resources/`))");
        limited.ShouldContain("middlewares: [admin-networks, per-client]");
        Services()["proxy"].ShouldContain("allowEncodedSlash=false");
        Services()["proxy"].ShouldContain("--global.aliasHeadersStrategy=delete");
    }

    [Fact]
    public async Task TheProductionRealm_HoldsNothingOfDevelopment()
    {
        var output = Path.Combine(Path.GetTempPath(), $"realm-{Guid.NewGuid():N}.json");
        try
        {
            (await RunRealmScriptAsync("https://dashboard.example.com", output)).ShouldBe(0);

            using var realm = JsonDocument.Parse(await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken));
            var root = realm.RootElement;
            root.TryGetProperty("users", out _).ShouldBeFalse();
            root.GetProperty("otpPolicyCodeReusable").GetBoolean().ShouldBeFalse();
            root.GetProperty("sslRequired").GetString().ShouldBe("all");
            root.GetProperty("browserFlow").GetString().ShouldBe("browser with mfa");
            root.GetProperty("groups")[0].GetProperty("realmRoles")[0].GetString().ShouldBe("mfa-required");
            var client = root.GetProperty("clients").EnumerateArray().ShouldHaveSingleItem();
            client.GetProperty("clientId").GetString().ShouldBe("observability-web");
            client.GetProperty("directAccessGrantsEnabled").GetBoolean().ShouldBeFalse();
            client.GetProperty("redirectUris").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("https://dashboard.example.com/*");
            client.GetProperty("webOrigins").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("https://dashboard.example.com");
            client.GetProperty("protocolMappers").GetArrayLength().ShouldBe(2);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("http://dashboard.example.com")]
    [InlineData("https://dashboard.example.com/")]
    [InlineData("https://*.example.com")]
    public async Task AnUnsafeWebOrigin_IsRefused(string origin)
    {
        var output = Path.Combine(Path.GetTempPath(), $"realm-{Guid.NewGuid():N}.json");

        (await RunRealmScriptAsync(origin, output)).ShouldNotBe(0);

        File.Exists(output).ShouldBeFalse();
    }

    /// <summary>Windows PowerShell on Windows, PowerShell 7 elsewhere: what the scripts support.</summary>
    private static async Task<int> RunRealmScriptAsync(string origin, string output)
    {
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "powershell" : "pwsh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", RepositoryRoot.Combine("properties", "scripts", "production-realm.ps1"),
                     "-WebOrigin", origin, "-Output", output,
                 })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var streams = Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        await streams;
        return process.ExitCode;
    }

    private static string Read(string file) => File.ReadAllText(RepositoryRoot.Combine("properties", "docker", "production", file));

    /// <summary>Each service's block, by name.</summary>
    private static Dictionary<string, string> Services()
    {
        var section = Compose[(Compose.IndexOf("\nservices:\n", StringComparison.Ordinal) + "\nservices:\n".Length)..Compose.IndexOf("\nnetworks:\n", StringComparison.Ordinal)];
        return Service().Split("\n" + section).Skip(1).Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
    }

    [GeneratedRegex(@"\n  ([a-z]+):(?=\n)")]
    private static partial Regex Service();

    [GeneratedRegex(@"^    image: (?<image>.+)$", RegexOptions.Multiline)]
    private static partial Regex Image();

    [GeneratedRegex(@"\$\{(?<name>[A-Z_]+)")]
    private static partial Regex Variable();
}
