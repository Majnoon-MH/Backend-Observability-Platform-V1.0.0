using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Contracts.Incidents;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;
using DomainIncident = ObservabilityPlatform.Domain.Incidents.Incident;
using DomainIncidentStatus = ObservabilityPlatform.Domain.Incidents.IncidentStatus;
using DomainSignature = ObservabilityPlatform.Domain.Incidents.IncidentSignature;

namespace ObservabilityPlatform.UnitTests.Application.Incidents;

/// <summary>
/// Incident lists, details and reviews (spec F4, F5, Workflow C): always within the person's scope, and a status change
/// stores the incident, its history record and an audit entry together, or explains why it can't.
/// </summary>
public sealed class IncidentHandlerTests
{
    private static readonly Guid MySource = TestData.NewId();
    private static readonly Guid OtherSource = TestData.NewId();

    private readonly InMemoryIncidents _incidents = new();
    private readonly FakeIncidentQueries _queries;
    private readonly FakeSourceDirectory _directory = new(MySource, OtherSource);
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAuditTrail _audit = new();
    private readonly FakeTimeProvider _time = new(TestData.Now);

    public IncidentHandlerTests() => _queries = new FakeIncidentQueries(_incidents);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASearch_RunsWithinThePersonsScope()
    {
        var result = await new SearchIncidentsHandler(_queries, new SourceFilter(_directory)).HandleAsync(
            Operator(MySource), new SearchIncidentsRequest { Statuses = ["New"], SourceIds = [MySource.ToString()] }, Cancel);

        result.IsSuccess.ShouldBeTrue();
        var (criteria, scope) = _queries.Searches.ShouldHaveSingleItem();
        criteria.Statuses.ShouldBe([DomainIncidentStatus.New]);
        scope.SourceIds.ShouldBe([MySource]);
    }

    [Fact]
    public async Task InvalidCriteria_AndSourcesOutsideTheScope_AreRefused_WithoutSearching()
    {
        var handler = new SearchIncidentsHandler(_queries, new SourceFilter(_directory));

        var invalid = await handler.HandleAsync(Operator(MySource), new SearchIncidentsRequest { Statuses = ["Fixed"] }, Cancel);
        var outside = await handler.HandleAsync(Operator(MySource), new SearchIncidentsRequest { SourceIds = [OtherSource.ToString()] }, Cancel);

        invalid.Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe("status");
        outside.Error!.Message.ShouldBe(SourceFilter.UnavailableMessage(OtherSource));
        _queries.Searches.ShouldBeEmpty();
    }

    [Fact]
    public async Task DetailsEventsAndHistory_AreFoundOnlyInsideTheScope()
    {
        var mine = _incidents.Add(TestData.Incident(MySource));
        var theirs = _incidents.Add(TestData.Incident(OtherSource));
        var person = Operator(MySource);

        (await new GetIncidentHandler(_queries).HandleAsync(person, mine.Id, Cancel)).Value.Id.ShouldBe(mine.Id);
        (await new ListIncidentEventsHandler(_queries).HandleAsync(person, mine.Id, 2, 10, Cancel)).Value.Page.ShouldBe(2);
        (await new GetIncidentHistoryHandler(_queries).HandleAsync(person, mine.Id, null, null, Cancel)).Value.PageSize.ShouldBe(50);
        foreach (var id in new[] { theirs.Id, TestData.NewId() })
        {
            (await new GetIncidentHandler(_queries).HandleAsync(person, id, Cancel)).Error.ShouldBe(IncidentErrors.IncidentNotFound);
            (await new ListIncidentEventsHandler(_queries).HandleAsync(person, id, null, null, Cancel)).Error.ShouldBe(IncidentErrors.IncidentNotFound);
            (await new GetIncidentHistoryHandler(_queries).HandleAsync(person, id, null, null, Cancel)).Error.ShouldBe(IncidentErrors.IncidentNotFound);
        }

        IncidentErrors.IncidentNotFound.Code.ShouldBe(DomainErrorCodes.NotFound);
    }

    [Fact]
    public async Task ListsOfEventsAndHistory_CheckThePaging_BeforeLookingAnythingUp()
    {
        var mine = _incidents.Add(TestData.Incident(MySource));

        var events = await new ListIncidentEventsHandler(_queries).HandleAsync(Operator(MySource), mine.Id, 0, 500, Cancel);
        var history = await new GetIncidentHistoryHandler(_queries).HandleAsync(Operator(MySource), mine.Id, 201, 50, Cancel);

        events.Error!.Flatten().Select(error => error.Target).ShouldBe(["page", "pageSize"]);
        history.Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe("page");
        _queries.PageRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AReview_ChangesTheStatus_KeepsTheHistory_AndIsAudited()
    {
        var incident = _incidents.Add(TestData.Incident(MySource));
        var person = Operator(MySource);

        var result = await Handler().HandleAsync(person, incident.Id, new ChangeIncidentStatusRequest(" reviewed ", "  Known issue, fix scheduled  ", 1), Cancel);

        result.Value.Status.ShouldBe(IncidentStatus.Reviewed);
        result.Value.StatusVersion.ShouldBe(2);
        result.Value.AllowedNextStatuses.ShouldBe([IncidentStatus.Muted, IncidentStatus.Reopened]);
        result.Value.LastReviewedAt.ShouldBe(TestData.Now);
        var (stored, change) = _incidents.StatusChanges.ShouldHaveSingleItem();
        stored.ShouldBeSameAs(incident);
        (change.FromStatus, change.ToStatus, change.Note, change.ChangedByUserId, change.ChangedAt)
            .ShouldBe((DomainIncidentStatus.New, DomainIncidentStatus.Reviewed, "Known issue, fix scheduled", person.Id, TestData.Now));
        var audit = _audit.Drafts.ShouldHaveSingleItem();
        (audit.Action, audit.TargetType, audit.TargetId, audit.Note)
            .ShouldBe((AuditActions.IncidentStatusChanged, AuditTargets.Incident, incident.Id.ToString(), "Known issue, fix scheduled"));
        audit.Actor.ShouldBe(AuditActor.ForUser(person.Reference));
        audit.Before.ShouldBe("""{"status":"New","statusVersion":1}""");
        audit.After.ShouldBe("""{"status":"Reviewed","statusVersion":2}""");
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Theory]
    [InlineData(null, 1, "status")]
    [InlineData("  ", 1, "status")]
    [InlineData("Fixed", 1, "status")]
    [InlineData("Reviewed,Muted", 1, "status")]
    [InlineData("2", 1, "status")]
    [InlineData("Reviewed", null, "expectedVersion")]
    [InlineData("Reviewed", 0, "expectedVersion")]
    public async Task AnIncompleteRequest_IsExplained_WithoutChangingAnything(string? status, int? expectedVersion, string target)
    {
        var incident = _incidents.Add(TestData.Incident(MySource));

        var result = await Handler().HandleAsync(Operator(MySource), incident.Id, new ChangeIncidentStatusRequest(status, null, expectedVersion), Cancel);

        result.Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe(target);
        result.Error.Flatten()[0].Message.ShouldBe(target == "status" ? ChangeIncidentStatusHandler.StatusMessage : ChangeIncidentStatusHandler.ExpectedVersionMessage);
        NothingChanged(incident);
    }

    [Fact]
    public async Task BothProblems_AreReportedAtOnce() =>
        (await Handler().HandleAsync(Operator(MySource), TestData.NewId(), new ChangeIncidentStatusRequest(null, null, null), Cancel))
            .Error!.Flatten().Select(error => error.Target).ShouldBe(["status", "expectedVersion"]);

    [Fact]
    public async Task AnIncidentOutsideTheScope_IsNotFound_AndStaysAsItWas()
    {
        var theirs = _incidents.Add(TestData.Incident(OtherSource));

        var outside = await Handler().HandleAsync(Operator(MySource), theirs.Id, new ChangeIncidentStatusRequest("Reviewed", null, 1), Cancel);
        var unknown = await Handler().HandleAsync(Operator(MySource), TestData.NewId(), new ChangeIncidentStatusRequest("Reviewed", null, 1), Cancel);

        (outside.Error, unknown.Error).ShouldBe((IncidentErrors.IncidentNotFound, IncidentErrors.IncidentNotFound));
        NothingChanged(theirs);
    }

    [Theory]
    [InlineData("Reviewed", 2, DomainErrorCodes.ConcurrencyConflict, "expectedVersion")]
    [InlineData("Reopened", 1, DomainErrorCodes.InvalidStatusTransition, "status")]
    [InlineData("New", 1, DomainErrorCodes.InvalidStatusTransition, "status")]
    public async Task AStaleVersion_OrAMoveD002DoesntAllow_IsAConflict(string status, int expectedVersion, string code, string target)
    {
        var incident = _incidents.Add(TestData.Incident(MySource));

        var result = await Handler().HandleAsync(Operator(MySource), incident.Id, new ChangeIncidentStatusRequest(status, null, expectedVersion), Cancel);

        (result.Error!.Code, result.Error.Target).ShouldBe((code, target));
        NothingChanged(incident);
    }

    [Fact]
    public async Task ANoteTooLong_IsExplained()
    {
        var incident = _incidents.Add(TestData.Incident(MySource));

        var result = await Handler().HandleAsync(
            Operator(MySource), incident.Id, new ChangeIncidentStatusRequest("Muted", new string('n', DomainIncident.NoteMaxLength + 1), 1), Cancel);

        result.Error!.Flatten().ShouldHaveSingleItem().Target.ShouldBe("note");
        NothingChanged(incident);
    }

    [Fact]
    public async Task AFailedSave_IsTheAnswer()
    {
        var incident = _incidents.Add(TestData.Incident(MySource));
        var conflict = new DomainError(DomainErrorCodes.ConcurrencyConflict, "Someone else changed this record.");
        _unitOfWork.FailNextSaveWith(conflict);

        var result = await Handler().HandleAsync(Operator(MySource), incident.Id, new ChangeIncidentStatusRequest("Muted", null, 1), Cancel);

        result.Error.ShouldBe(conflict);
    }

    [Fact]
    public void Statuses_MapOneToOne_AndAMissingExceptionTypeIsNull()
    {
        foreach (var status in Enum.GetValues<DomainIncidentStatus>())
        {
            IncidentMapping.ToContract(status).ToString().ShouldBe(status.ToString());
        }

        Enum.GetNames<IncidentStatus>().ShouldBe(Enum.GetNames<DomainIncidentStatus>());
        Should.Throw<ArgumentOutOfRangeException>(() => IncidentMapping.ToContract((DomainIncidentStatus)9));
        IncidentMapping.AllowedNext(DomainIncidentStatus.New).ShouldBe([IncidentStatus.Reviewed, IncidentStatus.Muted]);
        IncidentMapping.ExceptionTypeOrNull(DomainSignature.Missing).ShouldBeNull();
        IncidentMapping.ExceptionTypeOrNull("System.TimeoutException").ShouldBe("System.TimeoutException");
        Should.Throw<ArgumentNullException>(() => IncidentMapping.ExceptionTypeOrNull(null!));
    }

    [Fact]
    public async Task TheHandlersRejectMissingArguments()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => new SearchIncidentsHandler(_queries, new SourceFilter(_directory)).HandleAsync(null!, new SearchIncidentsRequest(), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => new GetIncidentHandler(_queries).HandleAsync(null!, TestData.NewId(), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => new ListIncidentEventsHandler(_queries).HandleAsync(null!, TestData.NewId(), null, null, Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => new GetIncidentHistoryHandler(_queries).HandleAsync(null!, TestData.NewId(), null, null, Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => Handler().HandleAsync(null!, TestData.NewId(), new ChangeIncidentStatusRequest("Reviewed", null, 1), Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => Handler().HandleAsync(Operator(MySource), TestData.NewId(), null!, Cancel));
    }

    private ChangeIncidentStatusHandler Handler() => new(_incidents, _queries, _unitOfWork, _audit, _time);

    private void NothingChanged(DomainIncident incident)
    {
        (incident.Status, incident.StatusVersion).ShouldBe((DomainIncidentStatus.New, DomainIncident.InitialStatusVersion));
        _incidents.StatusChanges.ShouldBeEmpty();
        _audit.Drafts.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    private static SignedInUser Operator(params Guid[] sourceIds) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Olivia Operator",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { Role.Operator },
        Permissions = PermissionCatalog.For([Role.Operator]),
        AllSources = false,
        SourceIds = sourceIds.ToHashSet(),
        MfaAuthenticated = false,
    };
}
