using ArchUnitNET.Fluent;

namespace ObservabilityPlatform.UnitTests.ArchitectureRules;

internal static class ArchRuleAssertions
{
    /// <summary>Evaluates the rule against the production assemblies and fails with every violation listed.</summary>
    public static void ShouldPass(this IArchRule rule)
    {
        var violations = rule.Evaluate(Layers.Architecture.Value)
            .Where(result => !result.Passed)
            .Select(result => result.Description)
            .ToList();

        violations.ShouldBeEmpty($"Architecture rule violated: {rule.Description}");
    }
}
