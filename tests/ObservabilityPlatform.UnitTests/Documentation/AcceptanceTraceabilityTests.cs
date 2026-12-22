using System.Globalization;
using System.Text.RegularExpressions;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.Documentation;

/// <summary>
/// The acceptance matrix (TESTING.md section 7) stays true: every outcome of the specification has a row that is done,
/// and every test it names as a proof exists. Whether those tests pass is what the test tiers show.
/// </summary>
public sealed partial class AcceptanceTraceabilityTests
{
    private const int Outcomes = 22;

    private static readonly List<Match> Rows =
    [
        .. File.ReadLines(RepositoryRoot.Combine("docs", "TESTING.md")).Select(line => Row().Match(line)).Where(match => match.Success),
    ];

    [Fact]
    public void EveryAcceptanceOutcome_HasOneRow_ThatIsDone()
    {
        Rows.Select(row => row.Groups["id"].Value)
            .ShouldBe(Enumerable.Range(1, Outcomes).Select(number => string.Create(CultureInfo.InvariantCulture, $"AC-{number:00}")));
        Rows.Where(row => row.Groups["status"].Value != "✅").Select(row => row.Groups["id"].Value).ShouldBeEmpty();
    }

    [Fact]
    public void EveryOutcome_NamesAProof_AndEveryNamedTestExists()
    {
        foreach (var row in Rows)
        {
            var proofs = Proof().Matches(row.Groups["proof"].Value);
            proofs.Count.ShouldBeGreaterThan(0, row.Groups["id"].Value);
            proofs.Where(proof => !Exists(proof)).Select(proof => proof.Value).ShouldBeEmpty(row.Groups["id"].Value);
        }
    }

    private static bool Exists(Match proof) =>
        proof.Groups["method"] is { Success: true } method
            ? TestSources.HasMethod(proof.Groups["class"].Value, method.Value)
            : TestSources.HasClass(proof.Groups["class"].Value);

    [GeneratedRegex(@"^\| (?<id>AC-\d\d) \| [^|]+ \| [^|]+ \| (?<proof>.+) \| (?<status>[^|]+) \|$")]
    private static partial Regex Row();

    [GeneratedRegex(@"`(?<class>\w+Tests)(\.(?<method>\w+))?`")]
    private static partial Regex Proof();
}
