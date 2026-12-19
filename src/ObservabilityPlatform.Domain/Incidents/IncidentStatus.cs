using System.Collections.Frozen;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// The review status of an incident (spec F5, D-002). <see cref="New"/> is the initial status; every other status is
/// set by a person. Stored as <c>smallint</c>, so the numbers must never change.
/// </summary>
public enum IncidentStatus
{
    New = 0,
    Reviewed = 1,
    Muted = 2,
    Reopened = 3,
}

/// <summary>The transition table of D-002. Nothing returns to <see cref="IncidentStatus.New"/>, and staying put is not a transition.</summary>
public static class IncidentStatusTransitions
{
    private static readonly FrozenDictionary<IncidentStatus, FrozenSet<IncidentStatus>> Allowed =
        new Dictionary<IncidentStatus, FrozenSet<IncidentStatus>>
        {
            [IncidentStatus.New] = FrozenSet.Create(IncidentStatus.Reviewed, IncidentStatus.Muted),
            [IncidentStatus.Reviewed] = FrozenSet.Create(IncidentStatus.Muted, IncidentStatus.Reopened),
            [IncidentStatus.Muted] = FrozenSet.Create(IncidentStatus.Reviewed, IncidentStatus.Reopened),
            [IncidentStatus.Reopened] = FrozenSet.Create(IncidentStatus.Reviewed, IncidentStatus.Muted),
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<string, IncidentStatus> ByName =
        Enum.GetValues<IncidentStatus>().ToFrozenDictionary(status => status.ToString(), StringComparer.OrdinalIgnoreCase);

    public static bool IsAllowed(IncidentStatus from, IncidentStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    /// <summary>The statuses an incident can move to next, in enum order (the API exposes them to the front-end).</summary>
    public static IReadOnlyList<IncidentStatus> AllowedFrom(IncidentStatus from) =>
        Allowed.TryGetValue(from, out var targets) ? [.. targets.Order()] : [];

    /// <summary>
    /// Parses a status name, ignoring case. Numbers, unknown names and combinations are rejected
    /// (<see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> would read "Reviewed,Muted" as Reopened).
    /// </summary>
    public static bool TryParse(string? value, out IncidentStatus status)
    {
        status = default;
        return value is not null && ByName.TryGetValue(value, out status);
    }
}
