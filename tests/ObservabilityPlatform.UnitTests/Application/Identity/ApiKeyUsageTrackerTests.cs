using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class ApiKeyUsageTrackerTests
{
    private static readonly Guid Key = TestData.NewId();
    private static readonly DateTimeOffset T0 = TestData.Now;

    [Fact]
    public void Record_KeepsTheLatestUsePerKey_UntilTaken()
    {
        var tracker = new ApiKeyUsageTracker();
        var other = TestData.NewId();

        tracker.Record(Key, T0.AddSeconds(5));
        tracker.Record(Key, T0);
        tracker.Record(other, T0);

        var pending = tracker.TakePending().ToDictionary(use => use.Key, use => use.Value);
        pending.Count.ShouldBe(2);
        pending[Key].ShouldBe(T0.AddSeconds(5));
        pending[other].ShouldBe(T0);
        tracker.TakePending().ShouldBeEmpty();
    }

    [Fact]
    public void AfterAWrite_UsesWithinTheIntervalAreSkipped_AndLaterOnesArePending()
    {
        var tracker = new ApiKeyUsageTracker();
        tracker.Record(Key, T0);
        tracker.MarkWritten(tracker.TakePending());

        tracker.Record(Key, T0 + SourceApiKey.UseRecordInterval - TimeSpan.FromSeconds(1));
        tracker.TakePending().ShouldBeEmpty();

        tracker.Record(Key, T0 + SourceApiKey.UseRecordInterval);
        tracker.TakePending().ShouldHaveSingleItem().Value.ShouldBe(T0 + SourceApiKey.UseRecordInterval);
    }

    [Fact]
    public void Restore_PutsUnwrittenUsesBack_KeepingTheLatest()
    {
        var tracker = new ApiKeyUsageTracker();
        tracker.Record(Key, T0);
        var taken = tracker.TakePending();
        tracker.Record(Key, T0.AddSeconds(-5));

        tracker.Restore(taken);

        tracker.TakePending().ShouldHaveSingleItem().Value.ShouldBe(T0);
        tracker.Restore([new KeyValuePair<Guid, DateTimeOffset>(Key, T0.AddSeconds(-1))]);
        tracker.Record(Key, T0.AddSeconds(3));
        tracker.TakePending().ShouldHaveSingleItem().Value.ShouldBe(T0.AddSeconds(3));
    }

    [Fact]
    public void Restore_OfAnOlderUse_DoesNotReplaceANewerOne()
    {
        var tracker = new ApiKeyUsageTracker();
        tracker.Record(Key, T0);
        var taken = tracker.TakePending();
        tracker.Record(Key, T0.AddSeconds(5));

        tracker.Restore(taken);

        tracker.TakePending().ShouldHaveSingleItem().Value.ShouldBe(T0.AddSeconds(5));
    }

    [Fact]
    public void NullArguments_AreRefused()
    {
        var tracker = new ApiKeyUsageTracker();

        Should.Throw<ArgumentNullException>(() => tracker.MarkWritten(null!));
        Should.Throw<ArgumentNullException>(() => tracker.Restore(null!));
    }
}
