using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Images;
using Testcontainers.Keycloak;
using Testcontainers.PostgreSql;

namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>
/// The deployed stack: PostgreSQL, Keycloak with the dev realm, and the API image built from the real Dockerfile,
/// on one Docker network (TESTING.md section 2.1). Set <c>E2E_BASE_URL</c> (and optionally <c>E2E_KEYCLOAK_URL</c>)
/// to test an already running stack instead; set <c>E2E_API_IMAGE</c> to reuse a prebuilt image.
/// <para>
/// The API runs with production settings plus the dev realm's bootstrap users (<see cref="DevUser"/>). Keycloak's
/// hostname is its address on the network, so every token carries the issuer the API trusts, whichever address the
/// tests use to sign in.
/// </para>
/// </summary>
public sealed class E2EEnvironment : IAsyncLifetime
{
    public const string PostgresImage = "postgres:18-alpine";
    public const string KeycloakImage = "quay.io/keycloak/keycloak:26.8";
    public const string RealmFile = "realm-observability.dev.json";
    public const string ApiPort = "8080";
    public const string InitScript = "01-create-databases.sh";

    // Throwaway credentials of the test containers; the roles come from the Compose init script (D-030).
    private const string SuperuserPassword = "e2e-only-superuser-password";
    private const string OwnerPassword = "e2e-only-owner-password";
    private const string ApplicationPassword = "e2e-only-app-password";
    private const string DatabaseConnection = "Host=postgres;Port=5432;Database=observability;Username={0};Password={1}";
    private const string KeycloakInternalAddress = "http://keycloak:8080";

    /// <summary>A token is renewed when less than this is left of it (the dev realm's tokens live 5 minutes).</summary>
    private static readonly TimeSpan TokenRenewalMargin = TimeSpan.FromMinutes(1);

    private readonly List<IAsyncDisposable> _resources = [];
    private readonly ConcurrentDictionary<string, SignedInUser> _signedIn = new(StringComparer.Ordinal);

    public Uri ApiBaseAddress { get; private set; } = null!;

    /// <summary>Null when testing an external stack without <c>E2E_KEYCLOAK_URL</c>.</summary>
    public Uri? KeycloakBaseAddress { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var externalApi = Environment.GetEnvironmentVariable("E2E_BASE_URL");
        if (!string.IsNullOrWhiteSpace(externalApi))
        {
            ApiBaseAddress = new Uri(externalApi);
            var externalKeycloak = Environment.GetEnvironmentVariable("E2E_KEYCLOAK_URL");
            KeycloakBaseAddress = string.IsNullOrWhiteSpace(externalKeycloak) ? null : new Uri(externalKeycloak);
            return;
        }

        var repositoryRoot = RepositoryRoot.Find();
        var network = Track(new NetworkBuilder().Build());
        await network.CreateAsync();

        // Sequential start keeps peak memory low on small Docker VMs (IS-004).
        var apiImage = await ResolveApiImageAsync(repositoryRoot);

        // The same init script as Docker Compose creates the platform database, its owner and the application role.
        var postgres = Track(new PostgreSqlBuilder(PostgresImage)
            .WithDatabase("postgres")
            .WithUsername("postgres")
            .WithPassword(SuperuserPassword)
            .WithEnvironment("PLATFORM_DB_PASSWORD", OwnerPassword)
            .WithEnvironment("PLATFORM_APP_DB_PASSWORD", ApplicationPassword)
            .WithEnvironment("KEYCLOAK_DB_PASSWORD", "e2e-only-keycloak-password")
            .WithResourceMapping(
                File.ReadAllBytes(Path.Combine(repositoryRoot.FullName, "properties", "docker", "postgres", "init", InitScript)),
                FilePath.Of("/docker-entrypoint-initdb.d/" + InitScript),
                fileMode: Unix.FileMode755)
            .WithNetwork(network)
            .WithNetworkAliases("postgres")
            .Build());
        await postgres.StartAsync();

        var api = Track(new ContainerBuilder(apiImage)
            .WithNetwork(network)
            .WithNetworkAliases("api")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Production")
            .WithEnvironment("ConnectionStrings__Platform", Format(DatabaseConnection, "observability_app", ApplicationPassword))
            .WithEnvironment("ConnectionStrings__PlatformMigrations", Format(DatabaseConnection, "observability", OwnerPassword))
            .WithEnvironment("Database__ApplyMigrationsOnStartup", "true")
            .WithEnvironment("Authentication__Authority", $"{KeycloakInternalAddress}/realms/{KeycloakTokens.Realm}")
            .WithEnvironment("Authentication__RequireHttpsMetadata", "false")
            .WithEnvironment(BootstrapSettings())
            .WithPortBinding(ApiPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request
                .ForPort(ushort.Parse(ApiPort, System.Globalization.CultureInfo.InvariantCulture))
                .ForPath("/health/ready")))
            .Build());
        await api.StartAsync();
        ApiBaseAddress = new UriBuilder(Uri.UriSchemeHttp, api.Hostname, api.GetMappedPublicPort(ApiPort)).Uri;

        var keycloak = Track(new KeycloakBuilder(KeycloakImage)
            .WithNetwork(network)
            .WithNetworkAliases("keycloak")
            .WithEnvironment("JAVA_OPTS_KC_HEAP", "-Xms64m -Xmx512m")
            .WithEnvironment("KC_HOSTNAME", KeycloakInternalAddress)
            .WithResourceMapping(
                FilePath.Of(Path.Combine(repositoryRoot.FullName, "properties", "docker", "keycloak", RealmFile)),
                DirectoryPath.Of("/opt/keycloak/data/import/"))
            .WithCommand("--import-realm")
            .Build());
        await keycloak.StartAsync();
        KeycloakBaseAddress = new Uri(keycloak.GetBaseAddress());
    }

    /// <summary>
    /// Signs <paramref name="user"/> in once per run (direct grant, with the current one-time code for platform admins)
    /// and returns the access token; it is valid for five minutes, longer than the E2E run after sign-in.
    /// </summary>
    /// <summary>
    /// A valid access token of <paramref name="user"/>. Each user signs in once and again only when the token is about
    /// to expire (IS-030): never twice within one one-time-code period, which Keycloak would refuse as a reused code.
    /// </summary>
    public async Task<string> AccessTokenAsync(DevUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        Assert.SkipWhen(KeycloakBaseAddress is null, "E2E_BASE_URL is set without E2E_KEYCLOAK_URL.");
        var signedIn = _signedIn.GetOrAdd(user.Username, _ => new SignedInUser());
        await signedIn.Gate.WaitAsync();
        try
        {
            if (signedIn.Token is not { } token || token.ExpiresAt - DateTimeOffset.UtcNow < TokenRenewalMargin)
            {
                signedIn.Token = await SignInAsync(user);
            }

            return signedIn.Token.Value;
        }
        finally
        {
            signedIn.Gate.Release();
        }
    }

    /// <summary>A client of the API, signed in with <paramref name="accessToken"/> when one is given.</summary>
    public HttpClient ApiClient(string? accessToken = null)
    {
        var client = new HttpClient(new ConnectionResetRetryHandler()) { BaseAddress = ApiBaseAddress };
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }

    public async ValueTask DisposeAsync()
    {
        _resources.Reverse();
        foreach (var resource in _resources)
        {
            await resource.DisposeAsync();
        }

        foreach (var signedIn in _signedIn.Values)
        {
            signedIn.Dispose();
        }
    }

    private static async Task<string> ResolveApiImageAsync(DirectoryInfo repositoryRoot)
    {
        var prebuilt = Environment.GetEnvironmentVariable("E2E_API_IMAGE");
        if (!string.IsNullOrWhiteSpace(prebuilt))
        {
            return prebuilt;
        }

        // A fixed tag that is kept between runs, so Docker's layer cache makes rebuilds fast.
        IFutureDockerImage image = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(repositoryRoot.FullName)
            .WithDockerfile("properties/docker/Dockerfile")
            .WithName("observability-platform-api:e2e")
            .WithCleanUp(false)
            .WithDeleteIfExists(false)
            .Build();
        await image.CreateAsync();
        return image.FullName;
    }

    /// <summary>The roles the dev realm's users get on first sign-in (what appsettings.Development.json sets for Compose).</summary>
    private static Dictionary<string, string> BootstrapSettings() => new(StringComparer.Ordinal)
    {
        ["Bootstrap__SuperAdministratorSubject"] = DevUser.SuperAdministrator.Subject,
        ["Bootstrap__Users__0__Subject"] = DevUser.Operator.Subject,
        ["Bootstrap__Users__0__Roles__0"] = "Operator",
        ["Bootstrap__Users__0__AllSources"] = "true",
        ["Bootstrap__Users__1__Subject"] = DevUser.Auditor.Subject,
        ["Bootstrap__Users__1__Roles__0"] = "Auditor",
        ["Bootstrap__Users__1__AllSources"] = "true",
        ["Bootstrap__Users__2__Subject"] = DevUser.Administrator.Subject,
        ["Bootstrap__Users__2__Roles__0"] = "Administrator",
        ["Bootstrap__Users__3__Subject"] = DevUser.AdministratorWithoutOtp.Subject,
        ["Bootstrap__Users__3__Roles__0"] = "Administrator",
    };

    private async Task<AccessToken> SignInAsync(DevUser user)
    {
        // Shared by every test that needs this user, so it is not tied to the first test's cancellation.
        var cancellationToken = CancellationToken.None;
        var oneTimeCode = user.OtpSecret is null ? null : Totp.Code(user.OtpSecret, DateTimeOffset.UtcNow);
        using var response = await KeycloakTokens.RequestAsync(
            KeycloakBaseAddress!, KeycloakTokens.TestClient, user.Username, user.Password, oneTimeCode, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Signing in {user} failed with {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return new AccessToken(
            body.GetProperty("access_token").GetString()!, DateTimeOffset.UtcNow.AddSeconds(body.GetProperty("expires_in").GetInt32()));
    }

    private static string Format(string template, string user, string password) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, template, user, password);

    private T Track<T>(T resource)
        where T : IAsyncDisposable
    {
        _resources.Add(resource);
        return resource;
    }

    private sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

    /// <summary>One user's current token; the gate lets one test at a time sign that user in.</summary>
    private sealed class SignedInUser : IDisposable
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public AccessToken? Token { get; set; }

        public void Dispose() => Gate.Dispose();
    }
}
