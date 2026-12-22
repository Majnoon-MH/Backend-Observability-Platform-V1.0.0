using System.Net;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Security;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.UnitTests.Application.Security;

public sealed class SecurityEventAggregatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 19, 12, 0, 10, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly SecurityEventAggregator _aggregator;

    public SecurityEventAggregatorTests() => _aggregator = new SecurityEventAggregator(_time);

    [Fact]
    public void RepeatsInAMinute_BecomeOneCountedEntry_KeepingTheFirstOccurrence()
    {
        _aggregator.Record(Event(correlationId: "c1"));
        _time.Advance(TimeSpan.FromSeconds(20));
        _aggregator.Record(Event(correlationId: "c2"));
        _aggregator.Record(Event(correlationId: "c3"));

        var entry = _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem();

        entry.OccurredAt.ShouldBe(Start);
        entry.Draft.Action.ShouldBe(AuditActions.AuthenticationFailed);
        entry.Draft.Outcome.ShouldBe(AuditOutcome.Failure);
        entry.Draft.OccurrenceCount.ShouldBe(3);
        entry.Draft.CorrelationId.ShouldBe("c1");
        entry.Draft.Actor.ShouldBe(AuditActor.Unidentified("key1"));
        entry.Draft.Note.ShouldBe("wrong API key secret");
        entry.Draft.ClientIp.ShouldBe(IPAddress.Parse("10.0.0.1"));
        _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldBeEmpty();
    }

    [Fact]
    public void DifferentReasonsCallersTargetsOrAddresses_AreSeparateEntries()
    {
        _aggregator.Record(Event());
        _aggregator.Record(Event(note: "unknown API key"));
        _aggregator.Record(Event(keyId: "key2"));
        _aggregator.Record(Event() with { TargetType = AuditTargets.Endpoint, TargetId = "GET /x" });
        _aggregator.Record(Event() with { ClientIp = IPAddress.Parse("10.0.0.2") });
        _aggregator.Record(Event() with { ClientIp = null });

        _aggregator.TakeCompleted(includeCurrentMinute: true).Count.ShouldBe(6);
    }

    [Fact]
    public void TakeCompleted_KeepsTheCurrentMinute_UnlessAskedForEverything()
    {
        _aggregator.Record(Event());
        _aggregator.TakeCompleted(includeCurrentMinute: false).ShouldBeEmpty();

        _time.SetUtcNow(new DateTimeOffset(2026, 12, 19, 12, 1, 0, TimeSpan.Zero));
        _aggregator.Record(Event());

        _aggregator.TakeCompleted(includeCurrentMinute: false).ShouldHaveSingleItem().OccurredAt.ShouldBe(Start);
        _aggregator.TakeCompleted(includeCurrentMinute: false).ShouldBeEmpty();
        _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem().OccurredAt.ShouldBe(_time.GetUtcNow());
    }

    [Fact]
    public void RefusedAccess_IsRecordedAsDenied()
    {
        _aggregator.Record(Event(action: AuditActions.AccessDenied));
        _time.Advance(TimeSpan.FromSeconds(1));
        _aggregator.Record(Event(action: AuditActions.MfaRequired));

        _aggregator.TakeCompleted(includeCurrentMinute: true).Select(entry => (entry.Draft.Action, entry.Draft.Outcome))
            .ShouldBe([(AuditActions.AccessDenied, AuditOutcome.Denied), (AuditActions.MfaRequired, AuditOutcome.Denied)]);
    }

    [Fact]
    public void OnlySecurityActions_AreAccepted()
    {
        Should.Throw<ArgumentNullException>(() => _aggregator.Record(null!));
        Should.Throw<ArgumentException>(() => _aggregator.Record(Event(action: AuditActions.SourceRegistered)));
        Should.Throw<ArgumentNullException>(() => _aggregator.Restore(null!));
    }

    [Fact]
    public void BeyondTheGroupLimit_NewCallersAreCountedInOneAnonymousOverflowEntryPerAction()
    {
        for (var index = 0; index < SecurityEventAggregator.MaxGroupsPerMinute; index++)
        {
            _aggregator.Record(Event(keyId: $"key{index}"));
        }

        _aggregator.Record(Event(keyId: "key0"));
        _aggregator.Record(Event(keyId: "late1"));
        _aggregator.Record(Event(keyId: "late2"));
        _aggregator.Record(Event(keyId: "late3", action: AuditActions.AccessDenied));

        var entries = _aggregator.TakeCompleted(includeCurrentMinute: true);

        entries.Count.ShouldBe(SecurityEventAggregator.MaxGroupsPerMinute + 2);
        entries.Single(entry => entry.Draft.Actor.Id == "key0").Draft.OccurrenceCount.ShouldBe(2);
        var overflow = entries.Where(entry => entry.Draft.Note == SecurityEventAggregator.OverflowNote).ToList();
        overflow.Select(entry => (entry.Draft.Action, entry.Draft.OccurrenceCount))
            .ShouldBe([(AuditActions.AuthenticationFailed, 2), (AuditActions.AccessDenied, 1)], ignoreOrder: true);
        overflow.ShouldAllBe(entry => entry.Draft.Actor == AuditActor.Anonymous && entry.Draft.ClientIp == null);

        _aggregator.Restore(overflow);
        _aggregator.TakeCompleted(includeCurrentMinute: true).Sum(entry => entry.Draft.OccurrenceCount).ShouldBe(3);
    }

    [Fact]
    public void AfterTheGroupsAreTaken_TheMinuteHasRoomForNewCallers()
    {
        for (var index = 0; index < SecurityEventAggregator.MaxGroupsPerMinute; index++)
        {
            _aggregator.Record(Event(keyId: $"key{index}"));
        }

        _aggregator.TakeCompleted(includeCurrentMinute: true);
        _aggregator.Record(Event(keyId: "late"));

        _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem().Draft.Actor.Id.ShouldBe("late");
    }

    [Fact]
    public void Restore_AddsCountsBack_KeepingTheEarliestOccurrence()
    {
        _aggregator.Record(Event(correlationId: "c1"));
        _aggregator.Record(Event(correlationId: "c2"));
        var taken = _aggregator.TakeCompleted(includeCurrentMinute: true);
        _time.Advance(TimeSpan.FromSeconds(5));
        _aggregator.Record(Event(correlationId: "c3"));

        _aggregator.Restore(taken);

        var entry = _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem();
        entry.Draft.OccurrenceCount.ShouldBe(3);
        entry.OccurredAt.ShouldBe(Start);
        entry.Draft.CorrelationId.ShouldBe("c1");
    }

    [Fact]
    public void Restore_OfAnEntryNewerThanTheGroup_KeepsTheGroupsFirstOccurrence()
    {
        _aggregator.Record(Event(correlationId: "c1"));
        var draft = _aggregator.TakeCompleted(includeCurrentMinute: true)[0].Draft;
        _aggregator.Record(Event(correlationId: "c2"));

        _aggregator.Restore([new PendingAuditEntry(Start.AddSeconds(30), draft with { CorrelationId = "c9" })]);

        var entry = _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem();
        entry.OccurredAt.ShouldBe(Start);
        entry.Draft.CorrelationId.ShouldBe("c2");
        entry.Draft.OccurrenceCount.ShouldBe(2);
    }

    [Fact]
    public void Restore_IntoAnEmptyAggregator_RecreatesTheEntries()
    {
        _aggregator.Record(Event());
        var taken = _aggregator.TakeCompleted(includeCurrentMinute: true);

        _aggregator.Restore(taken);

        _aggregator.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem().Draft.ShouldBe(taken[0].Draft);
    }

    private static SecurityEvent Event(
        string note = "wrong API key secret", string keyId = "key1", string? correlationId = "c1", string action = AuditActions.AuthenticationFailed) =>
        new()
        {
            Action = action,
            Actor = AuditActor.Unidentified(keyId),
            Note = note,
            ClientIp = IPAddress.Parse("10.0.0.1"),
            CorrelationId = correlationId,
        };
}
