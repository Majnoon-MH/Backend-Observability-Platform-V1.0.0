using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using ObservabilityPlatform.Testing.Identity;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.Testing.Api;

/// <summary>
/// The real API in process (environment <c>Testing</c>) with the real middleware pipeline. Settings are passed
/// with <c>UseSetting</c> so they're visible while <c>Program</c> builds the host. People's tokens come from
/// <see cref="TestTokenIssuer"/>, which the API trusts instead of fetching Keycloak's keys; the
/// <see cref="TestPersonas"/> get their roles through <c>Bootstrap:Users</c>.
/// </summary>
public class PlatformApiFactory : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    private readonly Dictionary<string, string?> _settings;

    public PlatformApiFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    {
        _settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:Platform"] = connectionString,
            ["Database:ApplyMigrationsOnStartup"] = "false",

            // The test container has no certificate, and one persona sends far more requests than a person would.
            ["Database:RequireTls"] = "false",
            ["RateLimits:People:TokenLimit"] = "100000",
            ["RateLimits:People:TokensPerPeriod"] = "100000",
            ["Authentication:Authority"] = TestTokenIssuer.Issuer,
            ["Authentication:Audience"] = TestTokenIssuer.Audience,
            ["Authentication:RequireHttpsMetadata"] = "true",
        };
        foreach (var (key, value) in TestPersonas.BootstrapSettings())
        {
            _settings[key] = value;
        }

        if (settings is not null)
        {
            foreach (var (key, value) in settings)
            {
                _settings[key] = value;
            }
        }
    }

    /// <summary>Every log line the API wrote, at every level.</summary>
    public CapturedLogs Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(EnvironmentName);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging
            .ClearProviders()
            .AddProvider(Logs)
            .AddFilter<CapturedLogs>(category: null, LogLevel.Trace));
        builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options => options.ConfigurationManager =
                new StaticConfigurationManager<OpenIdConnectConfiguration>(TestTokenIssuer.Configuration)));
    }

    /// <summary>A client that sends <paramref name="persona"/>'s token, from a sign-in with or without a second factor.</summary>
    public HttpClient CreateClientFor(TestPersona persona, bool mfa = false) => CreateClientWithToken(TestTokenIssuer.CreateToken(persona, mfa));

    public HttpClient CreateClientWithToken(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
