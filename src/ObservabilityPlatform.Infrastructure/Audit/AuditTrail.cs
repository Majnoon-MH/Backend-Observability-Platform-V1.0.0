using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Audit;

/// <summary>Adds audit entries to the request's <see cref="PlatformDbContext"/>, so they commit with the change (D-017).</summary>
internal sealed class AuditTrail(PlatformDbContext dbContext, IRequestContext requestContext, TimeProvider timeProvider) : IAuditTrail
{
    public void Record(AuditDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var completed = draft with
        {
            CorrelationId = draft.CorrelationId ?? requestContext.CorrelationId,
            ClientIp = draft.ClientIp ?? requestContext.ClientIp,
        };
        dbContext.AuditLog.Add(AuditEntry.Record(Guid.CreateVersion7(), timeProvider.GetUtcNow(), completed));
    }
}

/// <summary>The request context outside an HTTP request (background work, tools): nothing to add.</summary>
public sealed class NoRequestContext : IRequestContext
{
    public static NoRequestContext Instance { get; } = new();

    public string? CorrelationId => null;

    public System.Net.IPAddress? ClientIp => null;
}
