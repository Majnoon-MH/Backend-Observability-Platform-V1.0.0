using System.Net;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Audit;

/// <summary>
/// The audit trail only adds entries to the request's unit of work (no database is touched here): it stamps the time
/// and fills the correlation ID and client address from the request unless the draft brings its own.
/// </summary>
public sealed class AuditTrailTests
{
    private static readonly AuditDraft Draft = new()
    {
        Action = AuditActions.SourceRegistered,
        Actor = AuditActor.ForUser(TestData.Operator),
        TargetType = AuditTargets.Source,
        TargetId = "source-1",
    };

    [Fact]
    public void Entries_TakeTheRequestsCorrelationIdAndAddress_UnlessTheDraftHasItsOwn()
    {
        using var context = PlatformDbContextFactory.Create("Host=unused.invalid;Database=unused");
        var trail = new AuditTrail(context, new FixedRequestContext(), new FakeTimeProvider(TestData.Now));

        trail.Record(Draft);
        trail.Record(Draft with { CorrelationId = "corr-own", ClientIp = IPAddress.Parse("198.51.100.9") });

        var entries = context.ChangeTracker.Entries<AuditEntry>().Select(entry => entry.Entity).ToList();
        entries.Select(entry => (entry.CorrelationId, entry.ClientIp?.ToString())).ShouldBe(
            [("corr-request", "192.0.2.1"), ("corr-own", "198.51.100.9")], ignoreOrder: true);
        entries.ShouldAllBe(entry => entry.OccurredAt == TestData.Now && entry.Action == AuditActions.SourceRegistered);
        entries.Select(entry => entry.Id).Distinct().Count().ShouldBe(2);
        Should.Throw<ArgumentNullException>(() => trail.Record(null!));
    }

    private sealed class FixedRequestContext : IRequestContext
    {
        public string? CorrelationId => "corr-request";

        public IPAddress? ClientIp => IPAddress.Parse("192.0.2.1");
    }
}
