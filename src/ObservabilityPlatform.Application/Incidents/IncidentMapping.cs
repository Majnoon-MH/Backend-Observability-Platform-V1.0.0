using ObservabilityPlatform.Domain.Incidents;
using ContractIncidentStatus = ObservabilityPlatform.Contracts.Incidents.IncidentStatus;

namespace ObservabilityPlatform.Application.Incidents;

/// <summary>Domain values to their contract names: explicit, so renaming one side can't silently change the API.</summary>
public static class IncidentMapping
{
    public static ContractIncidentStatus ToContract(IncidentStatus status) => status switch
    {
        IncidentStatus.New => ContractIncidentStatus.New,
        IncidentStatus.Reviewed => ContractIncidentStatus.Reviewed,
        IncidentStatus.Muted => ContractIncidentStatus.Muted,
        IncidentStatus.Reopened => ContractIncidentStatus.Reopened,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown incident status."),
    };

    public static IReadOnlyList<ContractIncidentStatus> AllowedNext(IncidentStatus status) =>
        [.. IncidentStatusTransitions.AllowedFrom(status).Select(ToContract)];

    /// <summary>The exception type, or null when nothing usable was reported (stored as <see cref="IncidentSignature.Missing"/>).</summary>
    public static string? ExceptionTypeOrNull(string exceptionType)
    {
        ArgumentNullException.ThrowIfNull(exceptionType);
        return exceptionType == IncidentSignature.Missing ? null : exceptionType;
    }
}
