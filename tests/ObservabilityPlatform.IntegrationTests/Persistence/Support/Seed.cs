using System.Net;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>
/// Stores valid domain objects through EF Core as the application role, like the API does. Names and keys are unique
/// per call, so several seeds can share one database.
/// </summary>
internal static class Seed
{
    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    public static async Task<T> SaveAsync<T>(TestDatabase database, T entity, CancellationToken cancellationToken)
        where T : class
    {
        await using var context = database.CreateApplicationDbContext();
        context.Add(entity);
        await context.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public static Task<Source> SourceAsync(TestDatabase database, CancellationToken cancellationToken) =>
        SaveAsync(database, TestData.Source(Unique("Source")), cancellationToken);

    /// <summary>An open incident of <paramref name="sourceId"/> with its own exception type, so its key is unique.</summary>
    public static Task<Incident> IncidentAsync(TestDatabase database, Guid sourceId, CancellationToken cancellationToken) =>
        SaveAsync(database, TestData.Incident(sourceId, TestData.Exception(type: $"App.Failure{Guid.NewGuid():N}")), cancellationToken);

    public static PlatformUser User() => TestData.User(subject: Unique("user"));

    public static AuditEntry AuditEntry(string? targetId = null) =>
        Domain.Audit.AuditEntry.Record(TestData.NewId(), TestData.Now, new AuditDraft
        {
            Action = AuditActions.SourceRegistered,
            Actor = AuditActor.ForUser(TestData.Operator),
            TargetType = AuditTargets.Source,
            TargetId = targetId ?? TestData.NewId().ToString(),
            Before = """{"status":"Active"}""",
            After = """{"name":"Orders API","tags":["checkout",1,true,null]}""",
            Note = "Registered for the checkout team.",
            CorrelationId = "corr-7f3a",
            ClientIp = IPAddress.Parse("2001:db8::7"),
            OccurrenceCount = 3,
        });
}
