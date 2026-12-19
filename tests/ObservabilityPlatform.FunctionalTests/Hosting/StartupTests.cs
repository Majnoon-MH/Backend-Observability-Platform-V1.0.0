using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.FunctionalTests.Hosting;

/// <summary>Host configuration: options validated on start, migrate-on-startup, and the OpenAPI switch.</summary>
public sealed class StartupTests(PostgresServerFixture server)
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task MissingConnectionString_FailsFast(string connectionString)
    {
        await using var factory = new FunctionalApiFactory(connectionString);

        var exception = Should.Throw<Exception>(() => factory.CreateClient());

        exception.ToString().ShouldContain("ConnectionStrings:Platform is required.");
    }

    [Fact]
    public async Task ApplyMigrationsOnStartup_MigratesAnEmptyDatabaseAsTheOwnerBeforeServing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(
            database.ApplicationConnectionString,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:PlatformMigrations"] = database.OwnerConnectionString,
                ["Database:ApplyMigrationsOnStartup"] = "true",
            });

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready", cancellationToken);

        ready.StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var context = database.CreateOwnerDbContext();
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await context.Database.SqlQuery<bool>($"SELECT to_regclass('\"__EFMigrationsHistory\"') IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task OpenApi_DisabledByDefault_IsNotServed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(database.ApplicationConnectionString);
        using var client = factory.CreateClient();

        using var document = await client.GetAsync("/openapi/v1.json", cancellationToken);
        using var reference = await client.GetAsync("/scalar", cancellationToken);

        await document.ShouldBeProblemAsync(404, "not-found");
        reference.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OpenApi_Enabled_ServesTheDocumentAndTheReference()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(
            database.ApplicationConnectionString,
            new Dictionary<string, string?> { ["OpenApi:Enabled"] = "true" });
        using var client = factory.CreateClient();

        using var document = await client.GetAsync("/openapi/v1.json", cancellationToken);
        using var reference = await client.GetAsync("/scalar", cancellationToken);
        using var wrongMethod = await client.PostAsync("/openapi/v1.json", content: null, cancellationToken);

        document.StatusCode.ShouldBe(HttpStatusCode.OK);
        var openApi = await document.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        openApi.GetProperty("info").GetProperty("title").GetString().ShouldBe("Backend Observability & Operations Platform API");
        openApi.GetProperty("openapi").GetString().ShouldStartWith("3.");

        reference.StatusCode.ShouldBe(HttpStatusCode.OK);
        reference.Headers.Contains("Content-Security-Policy").ShouldBeFalse();

        await wrongMethod.ShouldBeProblemAsync(405, "method-not-allowed");
    }
}
