using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

/// <summary>The API never starts with a database connection that could fall back to plain text (spec S7, D-063).</summary>
public sealed class DatabaseOptionsValidatorTests
{
    private const string Server = "Host=db.example;Username=app;Password=canary-9d2e";

    [Theory]
    [InlineData("Require")]
    [InlineData("VerifyCA")]
    [InlineData("VerifyFull")]
    public void AnEncryptedConnection_IsAccepted(string mode) =>
        Validate($"{Server};SSL Mode={mode}", migrations: $"{Server};SSL Mode={mode}").ShouldBeEmpty();

    [Theory]
    [InlineData("")]
    [InlineData(";SSL Mode=Disable")]
    [InlineData(";SSL Mode=Allow")]
    [InlineData(";SSL Mode=Prefer")]
    public void AConnectionThatMayBePlainText_IsRefused_UnlessTlsIsNotRequired(string mode)
    {
        Validate(Server + mode).ShouldBe([Refusal("Platform")]);
        Validate(Server + mode, requireTls: false).ShouldBeEmpty();
    }

    [Fact]
    public void TheMigrationsConnection_IsCheckedToo()
    {
        Validate($"{Server};SSL Mode=Require", migrations: Server).ShouldBe([Refusal("PlatformMigrations")]);
        Validate(Server, migrations: Server).ShouldBe([Refusal("Platform"), Refusal("PlatformMigrations")]);
        Validate($"{Server};SSL Mode=Require", migrations: "  ").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Host=db.example;Nonsense=canary-9d2e")]
    [InlineData("canary-9d2e")]
    [InlineData("Host=db.example;SSL Mode=canary-9d2e")]
    public void AConnectionStringThatCantBeRead_IsReportedWithoutQuotingIt(string connectionString) =>
        Validate(connectionString, requireTls: false).ShouldBe(["ConnectionStrings:Platform is not a valid PostgreSQL connection string."]);

    [Fact]
    public void ThePlatformConnection_IsRequired()
    {
        Validate(" ").ShouldBe(["ConnectionStrings:Platform is required."]);
        new DatabaseOptions().RequireTls.ShouldBeTrue("encryption must be the default");
        Should.Throw<ArgumentNullException>(() => new DatabaseOptionsValidator().Validate(null, null!));
    }

    private static string Refusal(string name) =>
        $"ConnectionStrings:{name} must ask for an encrypted connection: add 'SSL Mode=VerifyFull' (or 'Require'). " +
        "Only on a trusted private network, set Database:RequireTls to false instead.";

    private static IEnumerable<string> Validate(string connectionString, string? migrations = null, bool requireTls = true) =>
        new DatabaseOptionsValidator().Validate(null, new DatabaseOptions
        {
            ConnectionString = connectionString,
            MigrationsConnectionString = migrations,
            RequireTls = requireTls,
        }).Failures ?? [];
}
