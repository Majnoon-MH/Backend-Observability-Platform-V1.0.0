using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace ObservabilityPlatform.Testing.Api;

/// <summary>
/// The real API in process (environment <c>Testing</c>) with the real middleware pipeline. Settings are passed
/// with <c>UseSetting</c> so they're visible while <c>Program</c> builds the host.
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
        };

        if (settings is not null)
        {
            foreach (var (key, value) in settings)
            {
                _settings[key] = value;
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(EnvironmentName);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.ClearProviders());
    }
}
