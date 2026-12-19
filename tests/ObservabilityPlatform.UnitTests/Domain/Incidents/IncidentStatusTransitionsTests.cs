using ObservabilityPlatform.Domain.Incidents;

namespace ObservabilityPlatform.UnitTests.Domain.Incidents;

/// <summary>The D-002 transition table, tested for every pair of statuses (and for values outside the enum).</summary>
public sealed class IncidentStatusTransitionsTests
{
    /// <summary>D-002, written out independently of the implementation.</summary>
    private static readonly HashSet<(IncidentStatus From, IncidentStatus To)> Allowed =
    [
        (IncidentStatus.New, IncidentStatus.Reviewed),
        (IncidentStatus.New, IncidentStatus.Muted),
        (IncidentStatus.Reviewed, IncidentStatus.Muted),
        (IncidentStatus.Reviewed, IncidentStatus.Reopened),
        (IncidentStatus.Muted, IncidentStatus.Reviewed),
        (IncidentStatus.Muted, IncidentStatus.Reopened),
        (IncidentStatus.Reopened, IncidentStatus.Reviewed),
        (IncidentStatus.Reopened, IncidentStatus.Muted),
    ];

    private static readonly IncidentStatus[] StatusesAndOutsiders =
        [.. Enum.GetValues<IncidentStatus>(), (IncidentStatus)(-1), (IncidentStatus)4, (IncidentStatus)99];

    public static TheoryData<IncidentStatus, IncidentStatus> AllPairs
    {
        get
        {
            var pairs = new TheoryData<IncidentStatus, IncidentStatus>();
            foreach (var from in StatusesAndOutsiders)
            {
                foreach (var to in StatusesAndOutsiders)
                {
                    pairs.Add(from, to);
                }
            }

            return pairs;
        }
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void IsAllowed_MatchesD002(IncidentStatus from, IncidentStatus to) =>
        IncidentStatusTransitions.IsAllowed(from, to).ShouldBe(Allowed.Contains((from, to)));

    [Fact]
    public void Statuses_HaveStableNumbers() =>
        Enum.GetValues<IncidentStatus>().Select(status => (int)status).ShouldBe([0, 1, 2, 3]);

    [Fact]
    public void NothingReturnsToNew_AndNothingStaysPut()
    {
        foreach (var from in Enum.GetValues<IncidentStatus>())
        {
            IncidentStatusTransitions.IsAllowed(from, IncidentStatus.New).ShouldBeFalse();
            IncidentStatusTransitions.IsAllowed(from, from).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(IncidentStatus.New, new[] { IncidentStatus.Reviewed, IncidentStatus.Muted })]
    [InlineData(IncidentStatus.Reviewed, new[] { IncidentStatus.Muted, IncidentStatus.Reopened })]
    [InlineData(IncidentStatus.Muted, new[] { IncidentStatus.Reviewed, IncidentStatus.Reopened })]
    [InlineData(IncidentStatus.Reopened, new[] { IncidentStatus.Reviewed, IncidentStatus.Muted })]
    [InlineData((IncidentStatus)99, new IncidentStatus[0])]
    public void AllowedFrom_ListsTheNextStatusesInOrder(IncidentStatus from, IncidentStatus[] expected) =>
        IncidentStatusTransitions.AllowedFrom(from).ShouldBe(expected);

    [Theory]
    [InlineData("Reviewed", IncidentStatus.Reviewed)]
    [InlineData("muted", IncidentStatus.Muted)]
    [InlineData("REOPENED", IncidentStatus.Reopened)]
    [InlineData("new", IncidentStatus.New)]
    public void TryParse_AcceptsNamesIgnoringCase(string value, IncidentStatus expected)
    {
        IncidentStatusTransitions.TryParse(value, out var status).ShouldBeTrue();
        status.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Resolved")]
    [InlineData("Reviewed,Muted")]
    public void TryParse_RejectsNumbersAndUnknownNames(string? value) =>
        IncidentStatusTransitions.TryParse(value, out _).ShouldBeFalse();
}
