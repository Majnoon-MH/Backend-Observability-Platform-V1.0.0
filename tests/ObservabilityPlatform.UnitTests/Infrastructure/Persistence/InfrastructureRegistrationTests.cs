using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Infrastructure;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

public sealed class InfrastructureRegistrationTests
{
    private const string ConnectionString = "Host=db.example;Database=observability;Username=app;SSL Mode=VerifyFull";

    [Fact]
    public void AddPlatformInfrastructure_BindsTheConnectionStringAndMigrationFlag()
    {
        using var provider = BuildProvider(new()
        {
            ["ConnectionStrings:Platform"] = ConnectionString,
            ["Database:ApplyMigrationsOnStartup"] = "true",
        });

        var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        options.ConnectionString.ShouldBe(ConnectionString);
        options.ApplyMigrationsOnStartup.ShouldBeTrue();
    }

    [Fact]
    public void AddPlatformInfrastructure_BindsTheOwnerConnectionForMigrations()
    {
        const string owner = "Host=db.example;Database=observability;Username=owner;SSL Mode=Require";
        using var provider = BuildProvider(new()
        {
            ["ConnectionStrings:Platform"] = ConnectionString,
            ["ConnectionStrings:PlatformMigrations"] = owner,
        });

        var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        options.MigrationsConnectionString.ShouldBe(owner);
        options.EffectiveMigrationsConnectionString.ShouldBe(owner);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EffectiveMigrationsConnectionString_WithoutAnOwnerConnection_IsTheApplicationConnection(string? owner) =>
        new DatabaseOptions { ConnectionString = ConnectionString, MigrationsConnectionString = owner }
            .EffectiveMigrationsConnectionString.ShouldBe(ConnectionString);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddPlatformInfrastructure_MissingConnectionString_FailsValidation(string? connectionString)
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:Platform"] = connectionString });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);

        exception.Message.ShouldContain("ConnectionStrings:Platform is required.");
    }

    [Fact]
    public void AddPlatformInfrastructure_AnUnencryptedConnection_FailsValidation_UnlessItIsAllowed()
    {
        const string plain = "Host=db.example;Username=app;Password=canary-9d2e";
        using var refused = BuildProvider(new() { ["ConnectionStrings:Platform"] = plain });
        using var allowed = BuildProvider(new() { ["ConnectionStrings:Platform"] = plain, ["Database:RequireTls"] = "false" });

        var exception = Should.Throw<OptionsValidationException>(() => refused.GetRequiredService<IOptions<DatabaseOptions>>().Value);

        exception.Message.ShouldContain("ConnectionStrings:Platform must ask for an encrypted connection");
        exception.Message.ShouldNotContain("canary-9d2e");
        allowed.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString.ShouldBe(plain);
    }

    [Fact]
    public void AddPlatformInfrastructure_ContextUsesTheConfiguredConnectionString()
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:Platform"] = ConnectionString });
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        context.Database.ProviderName.ShouldBe("Npgsql.EntityFrameworkCore.PostgreSQL");
        context.Database.GetConnectionString().ShouldBe(ConnectionString);
    }

    [Fact]
    public void AddPlatformInfrastructure_RegistersTheDatabaseReadinessCheck()
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:Platform"] = ConnectionString });

        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .ShouldHaveSingleItem();

        registration.Name.ShouldBe("database");
        registration.Tags.ShouldContain(HealthCheckTags.Ready);
    }

    [Fact]
    public async Task ApplyDatabaseMigrationsIfEnabledAsync_Disabled_SkipsWithoutTouchingTheDatabase()
    {
        // The host does not exist: any connection attempt would fail.
        using var provider = BuildProvider(new() { ["ConnectionStrings:Platform"] = "Host=does-not-exist.invalid;SSL Mode=Require" });

        var applied = await provider.ApplyDatabaseMigrationsIfEnabledAsync(TestContext.Current.CancellationToken);

        applied.ShouldBeFalse();
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddLogging().AddPlatformInfrastructure(configuration).BuildServiceProvider();
    }
}
