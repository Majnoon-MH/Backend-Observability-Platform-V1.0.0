using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.FunctionalTests.Support;

namespace ObservabilityPlatform.FunctionalTests.Hosting;

/// <summary>Cross-cutting services that every feature relies on (ARCHITECTURE section 10).</summary>
public sealed class ServiceRegistrationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public void TimeProvider_IsTheSystemClock() =>
        api.Factory.Services.GetRequiredService<TimeProvider>().ShouldBeSameAs(TimeProvider.System);
}
