namespace ObservabilityPlatform.Domain.Audit;

/// <summary>The three kinds of audit records (D-017). Stored as <c>smallint</c>, so the numbers must never change.</summary>
public enum AuditCategory
{
    Incident = 0,
    Administration = 1,
    Security = 2,
}

/// <summary>Who acted. Stored as <c>smallint</c>, so the numbers must never change.</summary>
public enum ActorType
{
    User = 0,
    Source = 1,
    System = 2,
    Anonymous = 3,
}

/// <summary>How the action ended. Stored as <c>smallint</c>, so the numbers must never change.</summary>
public enum AuditOutcome
{
    Success = 0,
    Failure = 1,
    Denied = 2,
}
