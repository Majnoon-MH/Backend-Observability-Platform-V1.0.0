namespace ObservabilityPlatform.Domain.Sources;

/// <summary>
/// The status of an approved application (spec F7): <c>Active ⇄ Disabled → Revoked</c>, and Revoked is final.
/// Only an Active source can submit events. Stored as <c>smallint</c>, so the numbers must never change.
/// </summary>
public enum SourceStatus
{
    Active = 0,
    Disabled = 1,
    Revoked = 2,
}
