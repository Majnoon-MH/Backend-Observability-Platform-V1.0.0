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

    private readonly List<IAsyncDisposable> _resources = [];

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
            .WithResourceMapping(
                FilePath.Of(Path.Combine(repositoryRoot.FullName, "properties", "docker", "keycloak", RealmFile)),
                DirectoryPath.Of("/opt/keycloak/data/import/"))
            .WithCommand("--import-realm")
            .Build());
        await keycloak.StartAsync();
        KeycloakBaseAddress = new Uri(keycloak.GetBaseAddress());
    }

    public async ValueTask DisposeAsync()
    {
        _resources.Reverse();
        foreach (var resource in _resources)
        {
            await resource.DisposeAsync();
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

    private static string Format(string template, string user, string password) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, template, user, password);

    private T Track<T>(T resource)
        where T : IAsyncDisposable
    {
        _resources.Add(resource);
        return resource;
    }
}
