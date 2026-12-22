using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Domain.Identity;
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

    [Theory]
    [InlineData("Database:RequireTls", "true", "ConnectionStrings:Platform must ask for an encrypted connection")]
    [InlineData("ReverseProxy:KnownProxies:0", "proxy.internal", "ReverseProxy:KnownProxies contains an invalid IP address 'proxy.internal'")]
    [InlineData("RequestLimits:Timeout", "00:00:00", "RequestLimits:Timeout must be between 00:00:01 and 00:10:00.")]
    [InlineData("RateLimits:People:TokenLimit", "0", "RateLimits:People:TokenLimit must be at least 1.")]
    public async Task AnUnsafeOrBrokenSetting_FailsFast_WithoutQuotingThePassword(string setting, string value, string expected)
    {
        await using var factory = new FunctionalApiFactory(
            "Host=db.example;Username=app;Password=canary-9d2e", new Dictionary<string, string?> { [setting] = value });

        var exception = Should.Throw<Exception>(() => factory.CreateClient());

        exception.ToString().ShouldContain(expected);
        exception.ToString().ShouldNotContain("canary-9d2e");
    }

    [Fact]
    public async Task AllowedHosts_RefusesOtherHostNames()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var factory = new FunctionalApiFactory(
            database.ApplicationConnectionString, new Dictionary<string, string?> { ["AllowedHosts"] = "observability.example" });
        using var client = factory.CreateClient();

        using var expected = await client.GetAsync(new Uri("http://observability.example/health/live"), cancellationToken);
        using var other = await client.GetAsync(new Uri("http://evil.example/health/live"), cancellationToken);

        expected.StatusCode.ShouldBe(HttpStatusCode.OK);
        other.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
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
        DescribesAccess(openApi);

        reference.StatusCode.ShouldBe(HttpStatusCode.OK);
        reference.Headers.Contains("Content-Security-Policy").ShouldBeFalse();

        await wrongMethod.ShouldBeProblemAsync(405, "method-not-allowed");
    }

    /// <summary>The two schemes, and on each operation the scheme, permission and MFA rule it has (D-047).</summary>
    private static void DescribesAccess(JsonElement openApi)
    {
        var schemes = openApi.GetProperty("components").GetProperty("securitySchemes");
        schemes.GetProperty("Bearer").GetProperty("type").GetString().ShouldBe("http");
        schemes.GetProperty("Bearer").GetProperty("scheme").GetString().ShouldBe("bearer");
        schemes.GetProperty("Bearer").GetProperty("bearerFormat").GetString().ShouldBe("JWT");
        schemes.GetProperty("ApiKey").GetProperty("type").GetString().ShouldBe("apiKey");
        schemes.GetProperty("ApiKey").GetProperty("in").GetString().ShouldBe("header");
        schemes.GetProperty("ApiKey").GetProperty("name").GetString().ShouldBe("Authorization");

        var ingest = Operation(openApi, "/api/v1/ingest/events", "post");
        SchemesOf(ingest).ShouldBe(["ApiKey"]);
        ingest.TryGetProperty("x-required-permission", out _).ShouldBeFalse();
        ingest.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _).ShouldBeTrue();
        ingest.GetProperty("responses").EnumerateObject().Select(response => response.Name)
            .ShouldBe(["200", "400", "401", "413", "415", "429", "504"]);

        var register = Operation(openApi, "/api/v1/admin/sources", "post");
        SchemesOf(register).ShouldBe(["Bearer"]);
        register.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.SourcesManage);
        register.GetProperty("x-requires-mfa").GetBoolean().ShouldBeTrue();

        var list = Operation(openApi, "/api/v1/admin/sources", "get");
        list.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.SourcesRead);
        list.GetProperty("x-requires-mfa").GetBoolean().ShouldBeFalse();

        var search = Operation(openApi, "/api/v1/events", "get");
        SchemesOf(search).ShouldBe(["Bearer"]);
        search.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.EventsRead);
        search.GetProperty("x-requires-mfa").GetBoolean().ShouldBeFalse();
        var parameters = search.GetProperty("parameters").EnumerateArray().ToList();
        parameters.Select(parameter => parameter.GetProperty("name").GetString()).ShouldBe(
            ["from", "to", "severity", "endpoint", "errorCategory", "sourceId", "correlationId", "sort", "page", "pageSize"]);
        foreach (var parameter in parameters)
        {
            parameter.GetProperty("in").GetString().ShouldBe("query");
            parameter.GetProperty("description").GetString().ShouldNotBeNullOrWhiteSpace();
        }

        var details = Operation(openApi, "/api/v1/events/{id}", "get");
        details.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.EventsRead);
        details.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "401", "403", "404", "429", "504"]);

        var incidents = Operation(openApi, "/api/v1/incidents", "get");
        incidents.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.IncidentsRead);
        incidents.GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString()).ShouldBe(
            ["from", "to", "status", "severity", "sourceId", "endpoint", "sort", "page", "pageSize"]);
        var history = Operation(openApi, "/api/v1/incidents/{id}/history", "get");
        history.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.IncidentsReadHistory);
        var review = Operation(openApi, "/api/v1/incidents/{id}/status-changes", "post");
        review.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.IncidentsChangeStatus);
        review.GetProperty("x-requires-mfa").GetBoolean().ShouldBeFalse();
        review.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldContain("409");

        var summary = Operation(openApi, "/api/v1/metrics/summary", "get");
        summary.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.MetricsRead);
        summary.GetProperty("description").GetString().ShouldNotBeNull().ShouldContain("not a measure of availability or health");
        summary.GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString())
            .ShouldBe(["from", "to", "sourceId", "refresh"]);

        var users = Operation(openApi, "/api/v1/admin/users", "get");
        users.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.UsersRead);
        users.GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString())
            .ShouldBe(["query", "status", "role", "page", "pageSize"]);
        var roles = Operation(openApi, "/api/v1/admin/users/{id}/roles", "put");
        roles.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.UsersManage);
        roles.GetProperty("x-requires-mfa").GetBoolean().ShouldBeTrue();
        roles.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldContain("409");

        var audit = Operation(openApi, "/api/v1/audit", "get");
        audit.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.AuditRead);
        audit.GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString())
            .ShouldBe(["from", "to", "category", "action", "actorId", "targetType", "targetId", "page", "pageSize"]);
        var activity = Operation(openApi, "/api/v1/security/activity", "get");
        activity.GetProperty("x-required-permission").GetString().ShouldBe(PlatformPermissions.SecurityEventsRead);
        activity.GetProperty("x-requires-mfa").GetBoolean().ShouldBeFalse();

        var me = Operation(openApi, "/api/v1/me", "get");
        SchemesOf(me).ShouldBe(["Bearer"]);
        me.TryGetProperty("x-required-permission", out _).ShouldBeFalse();

        var mySources = Operation(openApi, "/api/v1/me/sources", "get");
        SchemesOf(mySources).ShouldBe(["Bearer"]);
        mySources.TryGetProperty("x-required-permission", out _).ShouldBeFalse();
    }

    private static JsonElement Operation(JsonElement openApi, string path, string method) =>
        openApi.GetProperty("paths").EnumerateObject()
            .Single(candidate => candidate.Name.TrimEnd('/') == path).Value.GetProperty(method);

    private static List<string> SchemesOf(JsonElement operation) =>
        [.. operation.GetProperty("security").EnumerateArray().SelectMany(requirement => requirement.EnumerateObject().Select(scheme => scheme.Name))];
}
