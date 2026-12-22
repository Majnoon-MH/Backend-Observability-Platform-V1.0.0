using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Infrastructure;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Testing;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.UnitTests.Documentation;

/// <summary>The retention policy (AC-22, D-062) and the threat model (D-063) can't silently fall behind the code.</summary>
public sealed partial class PolicyDocumentTests
{
    private static readonly string RetentionPolicy = File.ReadAllText(RepositoryRoot.Combine("docs", "DATA-RETENTION.md"));

    [Fact]
    public void EveryDatabaseTable_HasExactlyOneRetentionRule()
    {
        var documented = RetentionPolicy.Split('\n')
            .Select(line => PolicyRow().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["table"].Value);

        documented.ShouldBe(Tables(), ignoreOrder: true);
    }

    [Theory]
    [InlineData("events", "events_before")]
    [InlineData("incidents", "incidents_before")]
    [InlineData("audit_log", "audit_before")]
    public void ThePeriods_AreTheOnesTheCleanupScriptUses(string table, string cutoff)
    {
        var period = Regex.Match(RetentionCleanupScript.Text, $@"interval '(?<period>\d+ (days|years))'\s+AS {cutoff}\b").Groups["period"].Value;

        period.ShouldNotBeEmpty();
        RetentionPolicy.Split('\n').Single(line => PolicyRow().Match(line).Groups["table"].Value == table).ShouldContain($"**{period}**");
    }

    /// <summary>As delivered, the script must not change anything and must ask who is responsible.</summary>
    [Fact]
    public void TheCleanupScript_IsDeliveredAsARehearsalWithoutAnApprover()
    {
        RetentionCleanupScript.Text.TrimEnd().ShouldEndWith("\nROLLBACK;");
        RetentionCleanupScript.Text.ShouldNotContain("\nCOMMIT;");
        RetentionCleanupScript.Text.ShouldContain("SELECT ''  ");
        RetentionCleanupScript.Text.ShouldNotContain("\nINSERT INTO retention_holds");
    }

    [Fact]
    public void EveryProofInTheThreatModel_IsATestThatExists()
    {
        var existing = Directory.EnumerateDirectories(RepositoryRoot.Combine("tests"))
            .SelectMany(project => Directory.EnumerateDirectories(project).Where(folder => Path.GetFileName(folder) is not ("bin" or "obj")))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*Tests.cs", SearchOption.AllDirectories))
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.Ordinal);
        var named = TestName().Matches(File.ReadAllText(RepositoryRoot.Combine("docs", "THREAT-MODEL.md")))
            .Select(match => match.Groups["name"].Value).Distinct().ToList();

        named.Count.ShouldBeGreaterThan(15);
        named.Where(name => !existing.Contains(name)).ShouldBeEmpty();
    }

    private static List<string> Tables()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = "Host=db.example;SSL Mode=Require" })
            .Build();
        using var provider = new ServiceCollection().AddLogging().AddPlatformInfrastructure(configuration).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var tables = scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Model.GetEntityTypes()
            .Select(entity => entity.GetTableName()!).Distinct().ToList();
        tables.Count.ShouldBeGreaterThanOrEqualTo(9);
        return tables;
    }

    [GeneratedRegex(@"^\| [^|]+ \| `(?<table>[a-z_]+)` \| ")]
    private static partial Regex PolicyRow();

    [GeneratedRegex(@"`(?<name>\w+Tests)`")]
    private static partial Regex TestName();
}
