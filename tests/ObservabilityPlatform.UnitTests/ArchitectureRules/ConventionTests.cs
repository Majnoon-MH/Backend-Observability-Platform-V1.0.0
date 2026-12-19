using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.ArchitectureRules;

/// <summary>Coding conventions (CONVENTIONS.md) and the package policy (D-020).</summary>
public sealed class ConventionTests
{
    /// <summary>Banned because their licenses became commercial (D-020). We use none of their versions.</summary>
    public static TheoryData<string> BannedPackages => ["MediatR", "AutoMapper", "FluentAssertions", "MassTransit"];

    [Fact]
    public void ConcreteClasses_AreSealed()
    {
        var unsealed = Layers.All.Select(Layers.Load)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, IsSealed: false })
            .Where(type => type.Namespace?.StartsWith("ObservabilityPlatform", StringComparison.Ordinal) == true)
            .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Where(type => !typeof(Migration).IsAssignableFrom(type) && !typeof(ModelSnapshot).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .ToList();

        unsealed.ShouldBeEmpty("Classes are sealed by default (CONVENTIONS.md); EF migrations are the only exception.");
    }

    [Theory]
    [MemberData(nameof(BannedPackages))]
    public void BannedPackage_IsNotReferencedDirectly(string package)
    {
        var files = Directory.GetFiles(RepositoryRoot.Combine("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(RepositoryRoot.Combine("tests"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(RepositoryRoot.Combine("properties", "build"), "*.props"));

        var references = files.SelectMany(file => XDocument.Load(file).Descendants())
            .Where(element => element.Name.LocalName is "PackageReference" or "PackageVersion")
            .Select(element => (string)element.Attribute("Include")!);

        references.ShouldNotContain(reference => IsPackageOrSubPackage(reference, package));
    }

    [Theory]
    [MemberData(nameof(BannedPackages))]
    public void BannedPackage_IsNotADependencyTransitively(string package)
    {
        var depsFile = Path.Combine(AppContext.BaseDirectory, typeof(ConventionTests).Assembly.GetName().Name + ".deps.json");
        using var deps = JsonDocument.Parse(File.ReadAllText(depsFile));

        var libraries = deps.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/')[0]);

        libraries.ShouldNotContain(library => IsPackageOrSubPackage(library, package));
    }

    private static bool IsPackageOrSubPackage(string reference, string package) =>
        reference.Equals(package, StringComparison.OrdinalIgnoreCase)
        || reference.StartsWith(package + ".", StringComparison.OrdinalIgnoreCase);
}
