using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Events;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;
using ContractErrorCategory = ObservabilityPlatform.Contracts.Events.ErrorCategory;
using ContractSeverity = ObservabilityPlatform.Contracts.Events.Severity;
using DomainErrorCategory = ObservabilityPlatform.Domain.Events.ErrorCategory;
using DomainSeverity = ObservabilityPlatform.Domain.Events.Severity;

namespace ObservabilityPlatform.UnitTests.Application.Events;

/// <summary>
/// Event search and details (spec F2, F3; AC-07, AC-08): searches are checked before anything is read and always run
/// within the person's scope; details hide the exception's message and stack trace without the permission.
/// </summary>
public sealed class EventQueryHandlerTests
{
    private static readonly Guid MySource = TestData.NewId();
    private static readonly Guid OtherSource = TestData.NewId();

    private readonly FakeEventQueries _queries = new();
    private readonly FakeSourceDirectory _directory = new(MySource, OtherSource);
    private readonly FakeTimeProvider _time = new(TestData.Now);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void EverySeverityAndCategory_HasTheContractValueOfTheSameName()
    {
        foreach (var severity in Enum.GetValues<DomainSeverity>())
        {
            EventMapping.ToContract(severity).ToString().ShouldBe(severity.ToString());
        }

        foreach (var category in Enum.GetValues<DomainErrorCategory>())
        {
            EventMapping.ToContract(category).ToString().ShouldBe(category.ToString());
            EventMapping.ToContract((DomainErrorCategory?)category).ShouldBe(EventMapping.ToContract(category));
        }

        Enum.GetNames<ContractSeverity>().ShouldBe(Enum.GetNames<DomainSeverity>(), ignoreOrder: true);
        Enum.GetNames<ContractErrorCategory>().ShouldBe(Enum.GetNames<DomainErrorCategory>(), ignoreOrder: true);
        EventMapping.ToContract((DomainErrorCategory?)null).ShouldBeNull();
        Should.Throw<ArgumentOutOfRangeException>(() => EventMapping.ToContract((DomainSeverity)42));
        Should.Throw<ArgumentOutOfRangeException>(() => EventMapping.ToContract((DomainErrorCategory)42));
    }

    [Fact]
    public void Details_ShowEverythingStored_WithThePermission()
    {
        var stored = TestData.Event(MySource, TestData.FullEventDraft("evt-full"));

        var details = EventMapping.ToDetails(stored, "Orders API", includeExceptionDetails: true);

        details.ShouldBe(new EventDetails(
            stored.Id,
            "evt-full",
            MySource,
            "Orders API",
            stored.OccurredAt,
            stored.ReceivedAt,
            ContractSeverity.Error,
            "production",
            "POST /api/orders",
            500,
            812.4,
            "Order creation failed",
            ContractErrorCategory.Database,
            "c0a8012e-7f3b-4d2a",
            null,
            HasException: true,
            "Npgsql.PostgresException",
            1,
            new EventExceptionInfo(
                "Npgsql.PostgresException",
                "Orders.OrderService.CreateAsync",
                "23505: duplicate key value violates unique constraint",
                stored.Exception!.StackTrace),
            ExceptionDetailsHidden: false,
            stored.Attributes));
    }

    [Fact]
    public void WithoutThePermission_TheExceptionsMessageAndStackTraceAreLeftOut_AndThatIsSaid()
    {
        var stored = TestData.Event(MySource, TestData.FullEventDraft("evt-full"));

        var details = EventMapping.ToDetails(stored, "Orders API", includeExceptionDetails: false);

        details.Exception.ShouldBe(new EventExceptionInfo("Npgsql.PostgresException", "Orders.OrderService.CreateAsync", null, null));
        details.ExceptionDetailsHidden.ShouldBeTrue();
        details.Message.ShouldBe("Order creation failed");
        details.Attributes.ShouldBe(stored.Attributes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEventWithoutAnException_HidesNothing(bool includeExceptionDetails)
    {
        var stored = TestData.Event(MySource, TestData.EventDraft("evt-plain"));

        var details = EventMapping.ToDetails(stored, "Orders API", includeExceptionDetails);

        (details.Exception, details.ExceptionDetailsHidden, details.HasException, details.ExceptionType).ShouldBe((null, false, false, null));
        (details.Environment, details.Endpoint, details.CorrelationId, details.ErrorCategory).ShouldBe((null, null, null, null));
        details.Attributes.ShouldBeEmpty();
    }

    [Fact]
    public void MappingRejectsMissingArguments()
    {
        var stored = TestData.Event(MySource);

        Should.Throw<ArgumentNullException>(() => EventMapping.ToDetails(null!, "Orders API", true));
        Should.Throw<ArgumentNullException>(() => EventMapping.ToDetails(stored, null!, true));
        Should.Throw<ArgumentNullException>(() => EventMapping.EnvironmentOrNull(null!));
        EventMapping.EnvironmentOrNull(EnvironmentName.Create("Staging").Value).ShouldBe("staging");
    }

    [Fact]
    public async Task ASearch_RunsWithinThePersonsScope()
    {
        var operatorWithOneSource = Person(Role.Operator, allSources: false, MySource);

        var result = await SearchHandler().HandleAsync(
            operatorWithOneSource, new SearchEventsRequest { Severities = ["Error"], SourceIds = [MySource.ToString()] }, Cancel);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Period.ShouldBe(new Period(TestData.Now.AddHours(-24), TestData.Now));
        var (criteria, scope) = _queries.Searches.ShouldHaveSingleItem();
        scope.AllSources.ShouldBeFalse();
        scope.SourceIds.ShouldBe([MySource]);
        criteria.Severities.ShouldBe([DomainSeverity.Error]);
        _directory.Lookups.ShouldBe(0);
    }

    [Fact]
    public async Task InvalidCriteria_AreExplained_WithoutReadingAnything()
    {
        var result = await SearchHandler().HandleAsync(
            Person(Role.Operator, allSources: true), new SearchEventsRequest { Severities = ["Loud"], SourceIds = ["x"] }, Cancel);

        result.Error!.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        result.Error.Flatten().Select(error => error.Target).ShouldBe(["severity", SourceFilter.Target]);
        _queries.Searches.ShouldBeEmpty();
        _directory.Lookups.ShouldBe(0);
    }

    [Fact]
    public async Task ASourceOutsideTheScope_IsRefusedLikeAnUnknownOne_AndNothingIsSearched()
    {
        var unknown = TestData.NewId();
        var scoped = Person(Role.Operator, allSources: false, MySource);
        var everything = Person(Role.Operator, allSources: true);

        var outside = await SearchHandler().HandleAsync(scoped, new SearchEventsRequest { SourceIds = [OtherSource.ToString()] }, Cancel);
        var missing = await SearchHandler().HandleAsync(everything, new SearchEventsRequest { SourceIds = [unknown.ToString()] }, Cancel);

        outside.Error!.Message.ShouldBe(SourceFilter.UnavailableMessage(OtherSource));
        missing.Error!.Message.ShouldBe(SourceFilter.UnavailableMessage(unknown));
        (outside.Error.Target, missing.Error.Target).ShouldBe((SourceFilter.Target, SourceFilter.Target));
        _queries.Searches.ShouldBeEmpty();
    }

    [Fact]
    public async Task Details_AreFoundOnlyInsideTheScope_AndShowExceptionDetailsOnlyWithThePermission()
    {
        var mine = TestData.Event(MySource, TestData.FullEventDraft("evt-mine"));
        var theirs = TestData.Event(OtherSource, TestData.FullEventDraft("evt-theirs"));
        _queries.Stored.AddRange([new StoredEvent(mine, "Orders API"), new StoredEvent(theirs, "Payments API")]);
        var handler = new GetEventDetailsHandler(_queries);
        var operatorWithOneSource = Person(Role.Operator, allSources: false, MySource);
        var auditor = Person(Role.Auditor, allSources: true);

        var own = await handler.HandleAsync(operatorWithOneSource, mine.Id, Cancel);
        var other = await handler.HandleAsync(operatorWithOneSource, theirs.Id, Cancel);
        var unknown = await handler.HandleAsync(operatorWithOneSource, TestData.NewId(), Cancel);
        var audited = await handler.HandleAsync(auditor, theirs.Id, Cancel);

        own.Value.ExceptionDetailsHidden.ShouldBeFalse();
        own.Value.Exception!.StackTrace.ShouldNotBeNull();
        other.Error.ShouldBe(GetEventDetailsHandler.EventNotFound);
        unknown.Error.ShouldBe(GetEventDetailsHandler.EventNotFound);
        GetEventDetailsHandler.EventNotFound.Code.ShouldBe(DomainErrorCodes.NotFound);
        audited.Value.ExceptionDetailsHidden.ShouldBeTrue();
        audited.Value.SourceName.ShouldBe("Payments API");
    }

    [Fact]
    public async Task TheHandlersRejectAMissingPerson()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => SearchHandler().HandleAsync(null!, new SearchEventsRequest(), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => new GetEventDetailsHandler(_queries).HandleAsync(null!, TestData.NewId(), Cancel));
    }

    private SearchEventsHandler SearchHandler() => new(_queries, new SourceFilter(_directory), _time);

    private static SignedInUser Person(Role role, bool allSources, params Guid[] sourceIds) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Tess Tester",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { role },
        Permissions = PermissionCatalog.For([role]),
        AllSources = allSources,
        SourceIds = sourceIds.ToHashSet(),
        MfaAuthenticated = false,
    };
}
