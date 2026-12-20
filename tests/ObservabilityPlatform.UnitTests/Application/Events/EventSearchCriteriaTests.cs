using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Testing.Builders;
using DomainErrorCategory = ObservabilityPlatform.Domain.Events.ErrorCategory;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.UnitTests.Application.Events;

/// <summary>
/// Reading an event search (spec F3, D-048): the defaults, every filter, and an explanation for every invalid value
/// under its own parameter, never a misleading result (AC-08).
/// </summary>
public sealed class EventSearchCriteriaTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    [Fact]
    public void AnEmptySearch_IsTheLast24Hours_NewestFirst_FirstPageOf50()
    {
        var criteria = Parse(new SearchEventsRequest());

        criteria.Period.From.ShouldBe(Now.AddHours(-24));
        criteria.Period.To.ShouldBe(Now);
        criteria.Sort.ShouldBe(EventSort.Newest);
        (criteria.Page.Page, criteria.Page.PageSize).ShouldBe((1, PageRequest.DefaultPageSize));
        criteria.Severities.ShouldBeEmpty();
        criteria.ErrorCategories.ShouldBeEmpty();
        criteria.SourceIds.ShouldBeEmpty();
        criteria.Endpoint.ShouldBeNull();
        criteria.CorrelationId.ShouldBeNull();
    }

    [Fact]
    public void EveryValue_IsRead_IgnoringCaseAndSurroundingSpaces_AndRepeatedValuesCountOnce()
    {
        var source = TestData.NewId();
        var criteria = Parse(new SearchEventsRequest
        {
            From = " 2026-12-19T09:00:00+01:00 ",
            To = "2026-12-19T11:30:00Z",
            Severities = ["error", " CRITICAL ", "Error"],
            ErrorCategories = ["database", "ExternalService"],
            SourceIds = [source.ToString(), source.ToString("N").ToUpperInvariant()],
            Endpoint = "post /api/Orders/42?retry=1",
            CorrelationId = " corr-7f3a ",
            Sort = "LONGEST",
            Page = 3,
            PageSize = 20,
        });

        criteria.Period.From.ShouldBe(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        criteria.Period.To.ShouldBe(new DateTimeOffset(2026, 12, 19, 11, 30, 0, TimeSpan.Zero));
        criteria.Severities.ShouldBe([DomainSeverity.Error, DomainSeverity.Critical], ignoreOrder: true);
        criteria.ErrorCategories.ShouldBe([DomainErrorCategory.Database, DomainErrorCategory.ExternalService], ignoreOrder: true);
        criteria.SourceIds.ShouldBe([source]);
        criteria.Endpoint!.Value.ShouldBe("POST /api/orders/{id}");
        criteria.CorrelationId!.Value.ShouldBe("corr-7f3a");
        criteria.Sort.ShouldBe(EventSort.Longest);
        (criteria.Page.Page, criteria.Page.PageSize).ShouldBe((3, 20));
    }

    [Fact]
    public void BlankValues_CountAsNotGiven()
    {
        var criteria = Parse(new SearchEventsRequest
        {
            From = " ",
            To = string.Empty,
            Severities = ["", "  "],
            ErrorCategories = [" "],
            SourceIds = [""],
            Endpoint = "   ",
            CorrelationId = "",
            Sort = " ",
        });

        criteria.Period.To.ShouldBe(Now);
        criteria.Severities.ShouldBeEmpty();
        criteria.ErrorCategories.ShouldBeEmpty();
        criteria.SourceIds.ShouldBeEmpty();
        (criteria.Endpoint, criteria.CorrelationId, criteria.Sort).ShouldBe((null, null, EventSort.Newest));
    }

    [Fact]
    public void OnlyAnEnd_MeansThe24HoursBeforeIt_AndOnlyAStart_EndsNow()
    {
        Parse(new SearchEventsRequest { To = "2026-12-01T00:00:00Z" }).Period.From.ShouldBe(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
        Parse(new SearchEventsRequest { From = "2026-12-01T00:00:00Z" }).Period.To.ShouldBe(Now);
    }

    [Theory]
    [InlineData("from", "2026-12-19")]
    [InlineData("from", "2026-12-19T10:00:00")]
    [InlineData("to", "2026-12-19T10:00:00 01:00")]
    [InlineData("to", "tomorrow")]
    public void ATimeWithoutATimeZone_IsExplained(string parameter, string value)
    {
        var request = parameter == "from" ? new SearchEventsRequest { From = value } : new SearchEventsRequest { To = value };

        ErrorsOf(request).ShouldBe([(parameter, EventSearchCriteria.TimestampMessage(parameter))]);
        EventSearchCriteria.TimestampMessage("from").ShouldBe(
            "from must be a date and time with a time zone, such as 2026-12-19T10:00:00Z (send + as %2B).");
    }

    [Fact]
    public void APeriodThatIsEmpty_OrLongerThan30Days_IsExplained()
    {
        ErrorsOf(new SearchEventsRequest { From = "2026-12-19T10:00:00Z", To = "2026-12-19T10:00:00Z" })
            .ShouldBe([("from", "'from' must be earlier than 'to'.")]);
        ErrorsOf(new SearchEventsRequest { From = "2026-11-01T00:00:00Z", To = "2026-12-01T00:00:01Z" })
            .ShouldBe([("to", "The period cannot exceed 30 days.")]);
        Parse(new SearchEventsRequest { From = "2026-11-01T00:00:00Z", To = "2026-12-01T00:00:00Z" }).Period.Length.ShouldBe(TimeSpan.FromDays(30));
    }

    [Fact]
    public void UnknownNames_AreExplained_OncePerParameter_WithTheAllowedValues()
    {
        var errors = ErrorsOf(new SearchEventsRequest
        {
            Severities = ["Error", "Loud", "2", "Error,Critical"],
            ErrorCategories = ["Database", "external-service", "Unknown"],
            Sort = "slowest",
        });

        errors.ShouldBe(
        [
            ("severity", "Each severity must be one of Information, Warning, Error, Critical; repeat the parameter to choose several."),
            ("errorCategory", "Each errorCategory must be one of Validation, Database, Timeout, ExternalService, Authentication, " +
                "Authorization, NotFound, Conflict, RateLimited, Internal, Other; repeat the parameter to choose several."),
            ("sort", "sort must be Newest or Longest."),
        ]);
    }

    [Fact]
    public void SourceIds_MustBeUuids_AndAtMost50()
    {
        ErrorsOf(new SearchEventsRequest { SourceIds = [TestData.NewId().ToString(), "orders-api"] })
            .ShouldBe([(SourceFilter.Target, "Each sourceId must be a source ID (a UUID); repeat the parameter to choose several.")]);
        ErrorsOf(new SearchEventsRequest { SourceIds = [.. Enumerable.Range(0, SourceFilter.MaxSources + 1).Select(_ => TestData.NewId().ToString())] })
            .ShouldBe([(SourceFilter.Target, "At most 50 sources can be chosen.")]);
        Parse(new SearchEventsRequest { SourceIds = [.. Enumerable.Range(0, SourceFilter.MaxSources).Select(_ => TestData.NewId().ToString())] })
            .SourceIds.Count.ShouldBe(SourceFilter.MaxSources);
    }

    [Fact]
    public void AnEndpointOrCorrelationIdThatCantBeStored_IsExplained_AsItWouldBeOnIngestion()
    {
        ErrorsOf(new SearchEventsRequest { Endpoint = "GET /api/" + new string('a', 2_100) })
            .ShouldBe([("endpoint", "The endpoint must not be longer than 2048 characters.")]);
        ErrorsOf(new SearchEventsRequest { CorrelationId = "two words" })
            .ShouldBe([("correlationId", "correlationId may contain only visible ASCII characters, without spaces.")]);
    }

    [Fact]
    public void EveryProblem_IsReportedAtOnce_EachUnderItsParameter()
    {
        var errors = ErrorsOf(new SearchEventsRequest
        {
            From = "yesterday",
            To = "2026-12-19T10:00:00",
            Severities = ["Loud"],
            SourceIds = ["x"],
            CorrelationId = "a b",
            Sort = "random",
            Page = 0,
            PageSize = 500,
        });

        errors.Select(error => error.Target).ShouldBe(["from", "to", "severity", "sourceId", "correlationId", "sort", "page", "pageSize"]);
    }

    [Fact]
    public void PagingRules_AreThoseOfEveryList()
    {
        ErrorsOf(new SearchEventsRequest { Page = 201, PageSize = 50 })
            .ShouldBe([("page", "Results are available up to item 10,000; narrow the filters to see older items.")]);
        Parse(new SearchEventsRequest { Page = 50, PageSize = 200 }).Page.Skip.ShouldBe(9_800);
    }

    [Fact]
    public void TheCountCap_IsThePagingDepthCap() =>
        EventSearchResponse.MaxTotalCount.ShouldBe(PageRequest.MaxDepth);

    [Fact]
    public void AMissingRequest_IsAProgrammingError() =>
        Should.Throw<ArgumentNullException>(() => EventSearchCriteria.Parse(null!, Now));

    private static EventSearchCriteria Parse(SearchEventsRequest request)
    {
        var result = EventSearchCriteria.Parse(request, Now);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static List<(string? Target, string Message)> ErrorsOf(SearchEventsRequest request)
    {
        var result = EventSearchCriteria.Parse(request, Now);
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        return [.. result.Error.Flatten().Select(error => (error.Target, error.Message))];
    }
}
