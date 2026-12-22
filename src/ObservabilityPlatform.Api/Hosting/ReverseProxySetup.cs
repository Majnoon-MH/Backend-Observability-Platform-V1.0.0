using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using IPNetwork = System.Net.IPNetwork;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>
/// The reverse proxies that may say who the client is, bound from the <c>ReverseProxy</c> section (D-063). Without any,
/// <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> are ignored, because anyone can send them.
/// </summary>
public sealed class ReverseProxySettings
{
    public const string SectionName = "ReverseProxy";

    /// <summary>IP addresses of trusted proxies.</summary>
    public IList<string> KnownProxies { get; } = new List<string>();

    /// <summary>Networks of trusted proxies in CIDR notation, such as <c>172.18.0.0/16</c>.</summary>
    public IList<string> KnownNetworks { get; } = new List<string>();

    /// <summary>How many proxies stand in a row between the client and the API.</summary>
    public int ForwardLimit { get; set; } = 1;

    public bool IsConfigured => KnownProxies.Count > 0 || KnownNetworks.Count > 0;
}

/// <summary>Fails startup on a mistyped address instead of silently recording the proxy's address for every client.</summary>
public sealed class ReverseProxySettingsValidator : IValidateOptions<ReverseProxySettings>
{
    public const int MaxForwardLimit = 10;

    public ValidateOptionsResult Validate(string? name, ReverseProxySettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        failures.AddRange(options.KnownProxies
            .Where(proxy => !IPAddress.TryParse(proxy, out _))
            .Select(proxy => $"{ReverseProxySettings.SectionName}:KnownProxies contains an invalid IP address '{proxy}'."));
        failures.AddRange(options.KnownNetworks
            .Where(network => !IPNetwork.TryParse(network, out _))
            .Select(network => $"{ReverseProxySettings.SectionName}:KnownNetworks contains an invalid network '{network}'. Use CIDR notation, such as 10.0.0.0/8."));
        if (options.ForwardLimit is < 1 or > MaxForwardLimit)
        {
            failures.Add($"{ReverseProxySettings.SectionName}:ForwardLimit must be between 1 and {MaxForwardLimit}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

internal static class ReverseProxySetup
{
    public static IServiceCollection AddPlatformReverseProxy(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ReverseProxySettings>()
            .Bind(configuration.GetSection(ReverseProxySettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ReverseProxySettings>, ReverseProxySettingsValidator>();
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<ReverseProxySettings>>((options, settings) => Configure(options, settings.Value));
        return services;
    }

    public static WebApplication UsePlatformReverseProxy(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<ReverseProxySettings>>().Value.IsConfigured)
        {
            app.UseForwardedHeaders();
        }

        return app;
    }

    /// <summary>
    /// Trusts only the configured proxies, not ASP.NET Core's default (loopback). The host name is not taken from the
    /// proxy: nothing here builds absolute URLs from it, so a forged one must not matter.
    /// </summary>
    public static void Configure(ForwardedHeadersOptions options, ReverseProxySettings settings)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = settings.ForwardLimit;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in settings.KnownProxies)
        {
            options.KnownProxies.Add(IPAddress.Parse(proxy));
        }

        foreach (var network in settings.KnownNetworks)
        {
            options.KnownIPNetworks.Add(IPNetwork.Parse(network));
        }
    }
}
