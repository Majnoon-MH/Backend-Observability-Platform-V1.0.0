using System.Reflection;
using System.Text.RegularExpressions;
using ObservabilityPlatform.Contracts.Errors;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.Contracts;

public sealed partial class ProblemCodesTests
{
    public static TheoryData<string> AllCodes => [.. Codes()];

    [Fact]
    public void TypeFor_BuildsTheUrn() =>
        ProblemCodes.TypeFor("not-found").ShouldBe("urn:observability:problem:not-found");

    [Fact]
    public void Codes_AreUnique() =>
        Codes().ShouldBeUnique();

    [Theory]
    [MemberData(nameof(AllCodes))]
    public void Code_IsKebabCase(string code) =>
        KebabCase().IsMatch(code).ShouldBeTrue();

    /// <summary>The front-end contract (hand-off.md section 6) must explain every code the API can return.</summary>
    [Theory]
    [MemberData(nameof(AllCodes))]
    public void Code_IsDocumentedInTheFrontEndHandOff(string code) =>
        File.ReadAllText(RepositoryRoot.Combine("docs", "hand-off.md")).ShouldContain($"`{code}`");

    [Theory]
    [MemberData(nameof(AllCodes))]
    public void Code_IsListedInTheArchitecture(string code) =>
        File.ReadAllText(RepositoryRoot.Combine("docs", "ARCHITECTURE.md")).ShouldContain($"`{code}`");

    private static IEnumerable<string> Codes() =>
        typeof(ProblemCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field is { IsLiteral: true } && field.Name != nameof(ProblemCodes.TypePrefix))
            .Select(field => (string)field.GetRawConstantValue()!);

    [GeneratedRegex("^[a-z]+(-[a-z]+)*$")]
    private static partial Regex KebabCase();
}
