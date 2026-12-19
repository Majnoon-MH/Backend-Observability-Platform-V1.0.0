using System.Xml.Linq;
using ObservabilityPlatform.Testing;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ObservabilityPlatform.UnitTests.ArchitectureRules;

/// <summary>
/// The dependency rule (ARCHITECTURE section 4) at three levels: project files (catches a reference before any
/// code uses it), compiled assembly references, and type-level dependencies (ArchUnitNET).
/// </summary>
public sealed class DependencyRuleTests
{
    private const string PersistenceAndWebFrameworks =
        @"Microsoft\.EntityFrameworkCore|Microsoft\.AspNetCore|Npgsql";

    private static readonly string[] PersistenceAndWebPackagePrefixes =
        ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql"];

    public static TheoryData<string> Projects => [.. Layers.All];

    [Fact]
    public void EverySourceProject_IsCoveredByTheDependencyRule()
    {
        var projects = Directory.GetFiles(RepositoryRoot.Combine("src"), "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)
            .ToList();

        projects.ShouldBe(
            Layers.All.Order(StringComparer.Ordinal),
            ignoreOrder: false,
            customMessage: "A new src/ project needs an entry in Layers.AllowedProjectReferences.");
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void ProjectReferences_FollowTheDependencyRule(string project)
    {
        var references = ProjectFile(project).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!))
            .ToList();

        references.ShouldBeSubsetOf(Layers.AllowedProjectReferences[project]);
    }

    [Theory]
    [InlineData(Layers.Domain)]
    [InlineData(Layers.Contracts)]
    public void InnermostProjects_HaveNoPackageOrFrameworkReferences(string project)
    {
        var references = ProjectFile(project).Descendants()
            .Where(element => element.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(element => (string?)element.Attribute("Include"))
            .ToList();

        references.ShouldBeEmpty($"{project} must depend on nothing but the base class library.");
    }

    [Fact]
    public void Application_HasNoPersistenceOrWebFrameworkReferences()
    {
        var references = ProjectFile(Layers.Application).Descendants()
            .Where(element => element.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(element => (string)element.Attribute("Include")!)
            .ToList();

        references.ShouldNotContain(reference =>
            PersistenceAndWebPackagePrefixes.Any(prefix => reference.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(Layers.Domain, "ObservabilityPlatform.", "Microsoft.", "Npgsql")]
    [InlineData(Layers.Contracts, "ObservabilityPlatform.", "Microsoft.", "Npgsql")]
    [InlineData(Layers.Application, Layers.Infrastructure, Layers.Api, "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql")]
    [InlineData(Layers.Infrastructure, Layers.Api)]
    public void CompiledAssemblies_DoNotReferenceOuterLayersOrForbiddenFrameworks(string layer, params string[] forbiddenPrefixes)
    {
        var references = Layers.Load(layer).GetReferencedAssemblies().Select(reference => reference.Name!).ToList();

        references.ShouldNotContain(reference => forbiddenPrefixes.Any(prefix => reference.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Fact]
    public void DomainTypes_DependOnNoOtherLayerAndNoFramework() =>
        Types().That().ResideInAssembly(Layers.Load(Layers.Domain))
            .Should().NotDependOnAny(Types(true).That().ResideInNamespaceMatching(
                @"^(ObservabilityPlatform\.(Contracts|Application|Infrastructure|Api)|" + PersistenceAndWebFrameworks + @"|Microsoft\.Extensions)(\..+)?$"))
            .WithoutRequiringPositiveResults()
            .ShouldPass();

    [Fact]
    public void ContractTypes_DependOnNoOtherLayer() =>
        Types().That().ResideInAssembly(Layers.Load(Layers.Contracts))
            .Should().NotDependOnAny(Types(true).That().ResideInNamespaceMatching(
                @"^(ObservabilityPlatform\.(Domain|Application|Infrastructure|Api)|" + PersistenceAndWebFrameworks + @")(\..+)?$"))
            .WithoutRequiringPositiveResults()
            .ShouldPass();

    [Fact]
    public void ApplicationTypes_DependOnNeitherInfrastructureNorApi() =>
        Types().That().ResideInAssembly(Layers.Load(Layers.Application))
            .Should().NotDependOnAny(Types(true).That().ResideInNamespaceMatching(
                @"^(ObservabilityPlatform\.(Infrastructure|Api)|" + PersistenceAndWebFrameworks + @")(\..+)?$"))
            .WithoutRequiringPositiveResults()
            .ShouldPass();

    [Fact]
    public void InfrastructureTypes_DoNotDependOnApi() =>
        Types().That().ResideInAssembly(Layers.Load(Layers.Infrastructure))
            .Should().NotDependOnAny(Types(true).That().ResideInNamespaceMatching(@"^ObservabilityPlatform\.Api(\..+)?$"))
            .ShouldPass();

    private static XDocument ProjectFile(string project) =>
        XDocument.Load(RepositoryRoot.Combine("src", project, project + ".csproj"));
}
