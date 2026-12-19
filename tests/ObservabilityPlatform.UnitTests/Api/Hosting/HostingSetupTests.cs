using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Api.Telemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ObservabilityPlatform.UnitTests.Api.Hosting;

public sealed class HostingSetupTests
{
    private enum Sample
    {
        FirstValue,
    }

    [Theory]
    [InlineData("Development", ConsoleFormatterNames.Simple)]
    [InlineData("Production", ConsoleFormatterNames.Json)]
    [InlineData("Testing", ConsoleFormatterNames.Json)]
    public void AddPlatformLogging_ChoosesTheFormatterByEnvironment(string environment, string expectedFormatter)
    {
        using var provider = new ServiceCollection()
            .AddLogging(logging => logging.AddPlatformLogging(new FakeHostEnvironment(environment)))
            .BuildServiceProvider();

        provider.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.FormatterName.ShouldBe(expectedFormatter);
    }

    [Fact]
    public void JsonConventions_SerializeEnumsAsStringsWithBoundedDepth()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        JsonConventions.Apply(options);

        JsonSerializer.Serialize(new { Value = Sample.FirstValue }, options).ShouldBe("""{"value":"FirstValue"}""");
        options.MaxDepth.ShouldBe(JsonConventions.MaxDepth);
        var tooDeep = new string('[', JsonConventions.MaxDepth + 1) + new string(']', JsonConventions.MaxDepth + 1);
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<JsonElement>(tooDeep, options));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("http://collector:4317", true)]
    public void IsOtlpExportEnabled_DependsOnTheStandardEndpointSetting(string? endpoint, bool expected) =>
        TelemetrySetup.IsOtlpExportEnabled(Configuration(endpoint)).ShouldBe(expected);

    [Theory]
    [InlineData("/health/live", true)]
    [InlineData("/health/ready", true)]
    [InlineData("/HEALTH/live", true)]
    [InlineData("/healthz", false)]
    [InlineData("/api/v1/events", false)]
    public void IsHealthRequest_MatchesOnlyHealthEndpoints(string path, bool expected) =>
        TelemetrySetup.IsHealthRequest(path).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:4317")]
    public void AddPlatformTelemetry_BuildsTracingAndMetrics(string? endpoint)
    {
        using var provider = new ServiceCollection()
            .AddLogging()
            .AddPlatformTelemetry(Configuration(endpoint))
            .BuildServiceProvider();

        provider.GetService<TracerProvider>().ShouldNotBeNull();
        provider.GetService<MeterProvider>().ShouldNotBeNull();
    }

    private static IConfiguration Configuration(string? otlpEndpoint) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelemetrySetup.OtlpEndpointKey] = otlpEndpoint })
            .Build();

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "ObservabilityPlatform.Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
