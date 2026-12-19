using System.Net;
using ObservabilityPlatform.FunctionalTests.Support;

namespace ObservabilityPlatform.FunctionalTests.Health;

public sealed class HealthEndpointTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Live_Returns200Healthy()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Ready_DatabaseReachable_Returns200Healthy()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Ready_DatabaseUnreachable_Returns503WhileLiveStays200()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FunctionalApiFactory(api.Server.ApplicationConnectionStringFor("database_that_does_not_exist"));
        using var client = factory.CreateClient();

        using var ready = await client.GetAsync("/health/ready", cancellationToken);
        using var live = await client.GetAsync("/health/live", cancellationToken);

        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync(cancellationToken)).ShouldBe("Unhealthy");
        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_SchemaNotMigrated_Returns503()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await api.Server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(database.ApplicationConnectionString);
        using var client = factory.CreateClient();

        using var ready = await client.GetAsync("/health/ready", cancellationToken);

        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync(cancellationToken)).ShouldBe("Unhealthy");
    }
}
