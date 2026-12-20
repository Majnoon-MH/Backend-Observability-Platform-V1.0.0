using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Testing.Builders;
using DomainIncidentStatus = ObservabilityPlatform.Domain.Incidents.IncidentStatus;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.UnitTests.Application.Incidents;

/// <summary>Reading an incident search (spec F4, D-055): optional filters, two orders, every problem explained.</summary>
public sealed class IncidentSearchCriteriaTests
{
    [Fact]
    public void AnEmptySearch_ListsEveryIncident_MostRecentlySeenFirst_FirstPageOf50()
    {
        var criteria = Parse(new SearchIncidentsRequest());

        (criteria.LastSeenFrom, criteria.LastSeenTo, criteria.Endpoint).ShouldBe((null, null, null));
        criteria.Statuses.ShouldBeEmpty();
        criteria.Severities.ShouldBeEmpty();
        criteria.SourceIds.ShouldBeEmpty();
        criteria.Sort.ShouldBe(IncidentSort.LastSeen);
        criteria.Page.ShouldBe(PageRequest.First);
    }

    [Fact]
    public void EveryValue_IsRead_IgnoringCaseAndSpaces()
    {
        var source = TestData.NewId();
        var criteria = Parse(new SearchIncidentsRequest
        {
            From = "2026-12-18T00:00:00+02:00",
            To = " 2026-12-19T00:00:00Z ",
            Statuses = ["new", " REOPENED ", ""],
            Severities = ["critical"],
            SourceIds = [source.ToString()],
            Endpoint = "post /api/orders/42",
            Sort = "occurrences",
            Page = 2,
            PageSize = 10,
        });

        criteria.LastSeenFrom.ShouldBe(new DateTimeOffset(2026, 12, 17, 22, 0, 0, TimeSpan.Zero));
        criteria.LastSeenFrom!.Value.Offset.ShouldBe(TimeSpan.Zero);
        criteria.LastSeenTo.ShouldBe(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        criteria.Statuses.ShouldBe([DomainIncidentStatus.New, DomainIncidentStatus.Reopened], ignoreOrder: true);
        criteria.Severities.ShouldBe([DomainSeverity.Critical]);
        criteria.SourceIds.ShouldBe([source]);
        criteria.Endpoint!.Value.ShouldBe("POST /api/orders/{id}");
        criteria.Sort.ShouldBe(IncidentSort.Occurrences);
        (criteria.Page.Page, criteria.Page.PageSize).ShouldBe((2, 10));
    }

    [Fact]
    public void OneBound_IsEnough_AndThePeriodHasNoMaximum()
    {
        Parse(new SearchIncidentsRequest { From = "2026-01-01T00:00:00Z" }).LastSeenTo.ShouldBeNull();
        Parse(new SearchIncidentsRequest { To = "2026-12-01T00:00:00Z" }).LastSeenFrom.ShouldBeNull();
        Parse(new SearchIncidentsRequest { From = "2025-01-01T00:00:00Z", To = "2026-12-01T00:00:00Z" }).LastSeenTo.ShouldNotBeNull();
    }

    [Fact]
    public void EveryProblem_IsReportedAtOnce_EachUnderItsParameter()
    {
        var errors = ErrorsOf(new SearchIncidentsRequest
        {
            From = "yesterday",
            Statuses = ["Fixed"],
            Severities = ["Loud"],
            SourceIds = ["orders"],
            Endpoint = "GET /" + new string('a', 2_100),
            Sort = "Newest",
            Page = 0,
        });

        errors.Select(error => error.Target).ShouldBe(["from", "status", "severity", "sourceId", "endpoint", "sort", "page"]);
        errors.Single(error => error.Target == "status").Message
            .ShouldBe("Each status must be one of New, Reviewed, Muted, Reopened; repeat the parameter to choose several.");
        errors.Single(error => error.Target == "sort").Message.ShouldBe("sort must be LastSeen or Occurrences.");
    }

    [Theory]
    [InlineData("2026-12-19T10:00:00Z", "2026-12-19T10:00:00Z")]
    [InlineData("2026-12-19T11:00:00+01:00", "2026-12-19T09:00:00Z")]
    public void AnEmptyOrReversedPeriod_IsExplained(string from, string to) =>
        ErrorsOf(new SearchIncidentsRequest { From = from, To = to }).Select(error => (error.Target, error.Message))
            .ShouldBe([("from", "'from' must be earlier than 'to'.")]);

    [Fact]
    public void AMissingRequest_IsAProgrammingError() =>
        Should.Throw<ArgumentNullException>(() => IncidentSearchCriteria.Parse(null!));

    private static IncidentSearchCriteria Parse(SearchIncidentsRequest request)
    {
        var result = IncidentSearchCriteria.Parse(request);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static IReadOnlyList<DomainError> ErrorsOf(SearchIncidentsRequest request)
    {
        var result = IncidentSearchCriteria.Parse(request);
        result.Error!.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        return result.Error.Flatten();
    }
}

/// <summary>The shared reader of query parameters (D-048), beyond what the searches exercise.</summary>
public sealed class QueryReaderTests
{
    private enum One
    {
        Only,
    }

    private enum Three
    {
        Red,
        Green,
        Blue,
    }

    [Fact]
    public void Choices_NameEveryAllowedValue()
    {
        var reader = new QueryReader();

        reader.Choice("purple", "color", Three.Red).ShouldBe(Three.Red);
        reader.Choice("x", "mode", One.Only).ShouldBe(One.Only);
        reader.Choice(" blue ", "color", Three.Red).ShouldBe(Three.Blue);

        reader.Errors.Select(error => error.Message).ShouldBe(["color must be Red, Green or Blue.", "mode must be Only."]);
    }

    [Fact]
    public void Finish_ReturnsTheValue_OnlyWhenNothingWasWrong()
    {
        var reader = new QueryReader();
        reader.Finish(() => 42).Value.ShouldBe(42);

        reader.Add(DomainError.Validation("Something is off.", "x"));
        reader.Finish(() => 42).Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe("x");
    }

    [Fact]
    public void MissingArguments_AreProgrammingErrors()
    {
        var reader = new QueryReader();

        Should.Throw<ArgumentNullException>(() => reader.Add(null!));
        Should.Throw<ArgumentNullException>(() => reader.Names<int>(["1"], null!, "x", "message"));
        Should.Throw<ArgumentNullException>(() => reader.Optional<string>("x", null!));
        Should.Throw<ArgumentNullException>(() => reader.Finish<int>(null!));
    }
}
