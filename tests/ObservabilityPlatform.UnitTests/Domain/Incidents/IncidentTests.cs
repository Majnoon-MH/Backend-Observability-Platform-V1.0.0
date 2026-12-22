using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Incidents;

public sealed class IncidentTests
{
    private static readonly Guid SourceId = Guid.CreateVersion7(TestData.Now);
    private static readonly DateTimeOffset FirstSeen = TestData.Now.AddHours(-2);
    private static readonly UserReference Reviewer = TestData.Operator;

    [Fact]
    public void Open_StartsNewWithOneOccurrence()
    {
        var environment = EnvironmentName.Create("production").Value;
        var endpoint = Endpoint.Create("POST /api/orders").Value;
        var signature = IncidentSignature.For(TestData.Exception(), endpoint);

        var incident = Incident.Open(TestData.NewId(), SourceId, environment, signature, Severity.Error, FirstSeen);

        incident.SourceId.ShouldBe(SourceId);
        incident.Environment.ShouldBe(environment);
        incident.Fingerprint.ShouldBe(signature.Fingerprint);
        incident.Title.ShouldBe(signature.Title);
        incident.ExceptionType.ShouldBe("Npgsql.PostgresException");
        incident.Location.ShouldBe("Orders.OrderService.CreateAsync");
        incident.Endpoint.ShouldBe(endpoint);
        incident.Severity.ShouldBe(Severity.Error);
        incident.FirstSeenAt.ShouldBe(FirstSeen);
        incident.LastSeenAt.ShouldBe(FirstSeen);
        incident.OccurrenceCount.ShouldBe(1);
        incident.Status.ShouldBe(IncidentStatus.New);
        incident.StatusVersion.ShouldBe(Incident.InitialStatusVersion);
        incident.StatusChangedAt.ShouldBeNull();
        incident.StatusChangedByUserId.ShouldBeNull();
        incident.LastReviewedAt.ShouldBeNull();
        incident.OccurrencesSinceReview.ShouldBe(0);
        incident.AllowedNextStatuses.ShouldBe([IncidentStatus.Reviewed, IncidentStatus.Muted]);
    }

    [Fact]
    public void Open_UnknownLocation_IsNull()
    {
        var signature = IncidentSignature.For(ExceptionDetails.Create("E", null, null, null).Value, endpoint: null);

        Incident.Open(TestData.NewId(), SourceId, EnvironmentName.None, signature, Severity.Error, FirstSeen).Location.ShouldBeNull();
    }

    [Fact]
    public void Open_ConvertsToUtc_AndRejectsMissingParts()
    {
        var signature = IncidentSignature.For(TestData.Exception(), endpoint: null);
        var local = new DateTimeOffset(2026, 12, 19, 13, 0, 0, TimeSpan.FromHours(1));

        Incident.Open(TestData.NewId(), SourceId, EnvironmentName.None, signature, Severity.Error, local).FirstSeenAt.Offset
            .ShouldBe(TimeSpan.Zero);
        Should.Throw<ArgumentNullException>(() => Incident.Open(TestData.NewId(), SourceId, null!, signature, Severity.Error, local));
        Should.Throw<ArgumentNullException>(() => Incident.Open(TestData.NewId(), SourceId, EnvironmentName.None, null!, Severity.Error, local));
    }

    [Fact]
    public void RecordOccurrence_CountsAndWidensTheSeenPeriod()
    {
        var incident = TestData.Incident(SourceId, occurredAt: FirstSeen);

        incident.RecordOccurrence(Severity.Error, FirstSeen.AddMinutes(30));
        incident.RecordOccurrence(Severity.Error, FirstSeen.AddMinutes(-10));
        incident.RecordOccurrence(Severity.Error, FirstSeen.AddMinutes(5));

        incident.OccurrenceCount.ShouldBe(4);
        incident.FirstSeenAt.ShouldBe(FirstSeen.AddMinutes(-10));
        incident.LastSeenAt.ShouldBe(FirstSeen.AddMinutes(30));
    }

    [Fact]
    public void RecordOccurrence_SeverityIsTheHighestObserved_AndNeverDecreases()
    {
        var incident = TestData.Incident(SourceId, severity: Severity.Warning);

        incident.RecordOccurrence(Severity.Critical, FirstSeen);
        incident.Severity.ShouldBe(Severity.Critical);

        incident.RecordOccurrence(Severity.Information, FirstSeen);
        incident.Severity.ShouldBe(Severity.Critical);
    }

    [Fact]
    public void RecordOccurrence_BeforeAnyReview_LeavesTheSinceReviewCounterAlone()
    {
        var incident = TestData.Incident(SourceId);

        incident.RecordOccurrence(Severity.Error, TestData.Now);

        incident.OccurrencesSinceReview.ShouldBe(0);
    }

    [Fact]
    public void RecordOccurrence_AfterAReview_CountsOnlyLaterOccurrences_AndKeepsTheStatus()
    {
        var incident = TestData.Incident(SourceId, occurredAt: FirstSeen);
        var reviewedAt = FirstSeen.AddHours(1);
        Review(incident, reviewedAt);

        incident.RecordOccurrence(Severity.Error, reviewedAt.AddMinutes(-5));
        incident.RecordOccurrence(Severity.Error, reviewedAt);
        incident.RecordOccurrence(Severity.Error, reviewedAt.AddTicks(1));
        incident.RecordOccurrence(Severity.Critical, reviewedAt.AddMinutes(20));

        incident.OccurrencesSinceReview.ShouldBe(2);
        incident.Status.ShouldBe(IncidentStatus.Reviewed);
    }

    [Fact]
    public void ChangeStatus_Allowed_AppliesTheChange_AndReturnsTheHistoryRecord()
    {
        var incident = TestData.Incident(SourceId);
        var changeId = TestData.NewId();

        var change = incident.ChangeStatus(IncidentStatus.Muted, 1, Reviewer, "  known issue  ", changeId, TestData.Now).Value;

        incident.Status.ShouldBe(IncidentStatus.Muted);
        incident.StatusVersion.ShouldBe(2);
        incident.StatusChangedAt.ShouldBe(TestData.Now);
        incident.StatusChangedByUserId.ShouldBe(Reviewer.UserId);
        incident.LastReviewedAt.ShouldBeNull();
        change.Id.ShouldBe(changeId);
        change.IncidentId.ShouldBe(incident.Id);
        change.FromStatus.ShouldBe(IncidentStatus.New);
        change.ToStatus.ShouldBe(IncidentStatus.Muted);
        change.ChangedAt.ShouldBe(TestData.Now);
        change.ChangedByUserId.ShouldBe(Reviewer.UserId);
        change.ChangedByDisplay.ShouldBe(Reviewer.DisplayName);
        change.Note.ShouldBe("known issue");
    }

    [Fact]
    public void ChangeStatus_ToReviewed_SetsLastReviewedAt_AndResetsTheCounter()
    {
        var incident = TestData.Incident(SourceId, occurredAt: FirstSeen);
        Review(incident, FirstSeen.AddMinutes(1));
        incident.RecordOccurrence(Severity.Error, FirstSeen.AddMinutes(2));
        incident.ChangeStatus(IncidentStatus.Reopened, incident.StatusVersion, Reviewer, null, TestData.NewId(), FirstSeen.AddMinutes(3));
        incident.RecordOccurrence(Severity.Error, FirstSeen.AddMinutes(4));
        incident.OccurrencesSinceReview.ShouldBe(2);

        var reviewedAgainAt = FirstSeen.AddMinutes(5);
        incident.ChangeStatus(IncidentStatus.Reviewed, incident.StatusVersion, Reviewer, string.Empty, TestData.NewId(), reviewedAgainAt)
            .Value.Note.ShouldBeNull();

        incident.LastReviewedAt.ShouldBe(reviewedAgainAt);
        incident.OccurrencesSinceReview.ShouldBe(0);
        incident.StatusVersion.ShouldBe(4);
    }

    [Fact]
    public void ChangeStatus_StaleVersion_IsAConcurrencyConflict()
    {
        var incident = TestData.Incident(SourceId);

        var error = incident.ChangeStatus(IncidentStatus.Reviewed, 2, Reviewer, null, TestData.NewId(), TestData.Now).Error!;

        error.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);
        error.Message.ShouldBe("Someone else changed this incident's status. Reload it and try again.");
        incident.Status.ShouldBe(IncidentStatus.New);
        incident.StatusVersion.ShouldBe(1);
    }

    [Fact]
    public void ChangeStatus_SameStatus_IsAnInvalidTransition()
    {
        var incident = TestData.Incident(SourceId);
        Review(incident, TestData.Now);

        var error = incident.ChangeStatus(IncidentStatus.Reviewed, 2, Reviewer, null, TestData.NewId(), TestData.Now).Error!;

        error.Code.ShouldBe(DomainErrorCodes.InvalidStatusTransition);
        error.Message.ShouldBe("The incident is already Reviewed.");
        incident.StatusVersion.ShouldBe(2);
    }

    [Theory]
    [InlineData(IncidentStatus.Reopened)]
    [InlineData(IncidentStatus.New)]
    [InlineData((IncidentStatus)42)]
    public void ChangeStatus_DisallowedFromNew_IsAnInvalidTransition(IncidentStatus to)
    {
        var incident = TestData.Incident(SourceId);

        var error = incident.ChangeStatus(to, 1, Reviewer, null, TestData.NewId(), TestData.Now).Error!;

        error.Code.ShouldBe(DomainErrorCodes.InvalidStatusTransition);
        error.Target.ShouldBe("status");
        error.Message.ShouldBe(to == IncidentStatus.New ? "The incident is already New." : $"An incident can't move from New to {to}.");
        incident.Status.ShouldBe(IncidentStatus.New);
    }

    [Fact]
    public void ChangeStatus_NoteTooLong_FailsBeforeAnythingChanges()
    {
        var incident = TestData.Incident(SourceId);

        var error = incident.ChangeStatus(IncidentStatus.Reviewed, 1, Reviewer, new string('n', 1_001), TestData.NewId(), TestData.Now).Error!;

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Target.ShouldBe("note");
        error.Message.ShouldBe("The note must not be longer than 1000 characters.");
        incident.StatusVersion.ShouldBe(1);
        incident.ChangeStatus(IncidentStatus.Reviewed, 1, Reviewer, new string('n', 1_000), TestData.NewId(), TestData.Now)
            .IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void ChangeStatus_WithoutUser_Throws() =>
        Should.Throw<ArgumentNullException>(() =>
            TestData.Incident(SourceId).ChangeStatus(IncidentStatus.Reviewed, 1, null!, null, TestData.NewId(), TestData.Now));

    [Fact]
    public void ChangeStatus_WalksTheWholeLifecycle()
    {
        var incident = TestData.Incident(SourceId);
        IncidentStatus[] path = [IncidentStatus.Reviewed, IncidentStatus.Reopened, IncidentStatus.Muted, IncidentStatus.Reviewed, IncidentStatus.Muted, IncidentStatus.Reopened, IncidentStatus.Reviewed];

        foreach (var to in path)
        {
            incident.ChangeStatus(to, incident.StatusVersion, Reviewer, null, TestData.NewId(), TestData.Now).IsSuccess.ShouldBeTrue();
        }

        incident.Status.ShouldBe(IncidentStatus.Reviewed);
        incident.StatusVersion.ShouldBe(1 + path.Length);
    }

    private static void Review(Incident incident, DateTimeOffset at) =>
        incident.ChangeStatus(IncidentStatus.Reviewed, incident.StatusVersion, Reviewer, null, TestData.NewId(), at).IsSuccess.ShouldBeTrue();
}
