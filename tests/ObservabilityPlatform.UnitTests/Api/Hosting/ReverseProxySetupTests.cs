using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using ObservabilityPlatform.Api.Hosting;

namespace ObservabilityPlatform.UnitTests.Api.Hosting;

/// <summary>Who may say who the client is (D-063). <c>ReverseProxyTests</c> covers the behaviour end to end.</summary>
public sealed class ReverseProxySetupTests
{
    [Fact]
    public void ByDefault_NoProxyIsTrusted()
    {
        var settings = new ReverseProxySettings();

        settings.IsConfigured.ShouldBeFalse();
        settings.ForwardLimit.ShouldBe(1);
        new ReverseProxySettingsValidator().Validate(null, settings).Succeeded.ShouldBeTrue();
        Settings(proxies: ["10.0.0.5"]).IsConfigured.ShouldBeTrue();
        Settings(networks: ["10.0.0.0/8"]).IsConfigured.ShouldBeTrue();
    }

    [Fact]
    public void OnlyTheConfiguredProxies_AreTrusted_AndTheHostNameIsNeverTakenFromThem()
    {
        var options = new ForwardedHeadersOptions();

        ReverseProxySetup.Configure(options, Settings(["10.0.0.5", "fd00::5"], ["172.18.0.0/16"], forwardLimit: 2));

        options.ForwardedHeaders.ShouldBe(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
        options.ForwardLimit.ShouldBe(2);
        options.KnownProxies.Select(address => address.ToString()).ShouldBe(["10.0.0.5", "fd00::5"]);
        options.KnownIPNetworks.Select(network => network.ToString()).ShouldBe(["172.18.0.0/16"]);
    }

    [Fact]
    public void EveryBrokenSetting_IsReported()
    {
        var result = new ReverseProxySettingsValidator().Validate(
            null, Settings(["10.0.0.5", "proxy.internal"], ["10.0.0.0/8", "10.0.0.5", "10.0.0.0/33"], forwardLimit: 0));

        result.Failures.ShouldBe(
        [
            "ReverseProxy:KnownProxies contains an invalid IP address 'proxy.internal'.",
            "ReverseProxy:KnownNetworks contains an invalid network '10.0.0.5'. Use CIDR notation, such as 10.0.0.0/8.",
            "ReverseProxy:KnownNetworks contains an invalid network '10.0.0.0/33'. Use CIDR notation, such as 10.0.0.0/8.",
            "ReverseProxy:ForwardLimit must be between 1 and 10.",
        ]);
        Should.Throw<ArgumentNullException>(() => new ReverseProxySettingsValidator().Validate(null, null!));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void TheForwardLimit_IsBounded(int limit, bool valid) =>
        new ReverseProxySettingsValidator().Validate(null, Settings(forwardLimit: limit)).Succeeded.ShouldBe(valid);

    private static ReverseProxySettings Settings(string[]? proxies = null, string[]? networks = null, int forwardLimit = 1)
    {
        var settings = new ReverseProxySettings { ForwardLimit = forwardLimit };
        foreach (var proxy in proxies ?? [])
        {
            settings.KnownProxies.Add(proxy);
        }

        foreach (var network in networks ?? [])
        {
            settings.KnownNetworks.Add(network);
        }

        return settings;
    }
}
