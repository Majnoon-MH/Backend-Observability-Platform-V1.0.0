using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// Adds an audit entry to the current unit of work, so it is written in the same transaction as the change it
/// describes (D-017). The correlation ID and client IP of the current request are filled in when the draft has none.
/// </summary>
public interface IAuditTrail
{
    void Record(AuditDraft draft);
}
