using System.Reflection;
using ArchUnitNET.Loader;

namespace ObservabilityPlatform.UnitTests.ArchitectureRules;

/// <summary>The production assemblies, loaded by name so that empty layers (no types yet) still count.</summary>
internal static class Layers
{
    public const string Domain = "ObservabilityPlatform.Domain";
    public const string Contracts = "ObservabilityPlatform.Contracts";
    public const string Application = "ObservabilityPlatform.Application";
    public const string Infrastructure = "ObservabilityPlatform.Infrastructure";
    public const string Api = "ObservabilityPlatform.Api";

    public static readonly string[] All = [Domain, Contracts, Application, Infrastructure, Api];

    /// <summary>
    /// The dependency rule (ARCHITECTURE section 4): the project references each layer may have.
    /// Api may also use Domain through Application; Infrastructure may use Domain and Contracts the same way.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> AllowedProjectReferences = new Dictionary<string, string[]>
    {
        [Domain] = [],
        [Contracts] = [],
        [Application] = [Domain, Contracts],
        [Infrastructure] = [Application, Domain, Contracts],
        [Api] = [Application, Infrastructure, Contracts, Domain],
    };

    public static Assembly Load(string name) => Assembly.Load(new AssemblyName(name));

    public static readonly Lazy<ArchUnitNET.Domain.Architecture> Architecture = new(() =>
        new ArchLoader().LoadAssemblies([.. All.Select(Load)]).Build());
}
