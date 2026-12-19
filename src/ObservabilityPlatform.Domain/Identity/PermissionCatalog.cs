using System.Collections.Frozen;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Domain.Identity;

/// <summary>
/// The static role → permission catalog (D-013, ARCHITECTURE section 9.2). Deny by default: a permission that is not
/// listed for any of a person's roles is not granted. <c>events.ingest</c> belongs to sources (API keys) only.
/// </summary>
public static class PermissionCatalog
{
    private static readonly FrozenDictionary<Role, FrozenSet<string>> ByRole = new Dictionary<Role, FrozenSet<string>>
    {
        // Auditors do not get events.read-exception-details: least privilege, provisional until P-002 is answered.
        [Role.Operator] = Set(
            EventsRead, EventsReadExceptionDetails, IncidentsRead, IncidentsReadHistory, IncidentsChangeStatus, MetricsRead),
        [Role.Auditor] = Set(
            EventsRead, IncidentsRead, IncidentsReadHistory, MetricsRead, AuditRead, SecurityEventsRead),
        [Role.Administrator] = Set(
            AuditRead, SecurityEventsRead, SourcesRead, SourcesManage, UsersRead, UsersManage),
        [Role.SuperAdministrator] = Set(
            EventsRead, EventsReadExceptionDetails, IncidentsRead, IncidentsReadHistory, IncidentsChangeStatus, MetricsRead,
            AuditRead, SecurityEventsRead, SourcesRead, SourcesManage, UsersRead, UsersManage, UsersManagePrivileged,
            SettingsSecurityManage),
    }.ToFrozenDictionary();

    /// <summary>Permissions that also need a token from a multi-factor sign-in (the 🔐 rows, spec S3).</summary>
    public static IReadOnlySet<string> MfaRequired { get; } =
        Set(SourcesManage, UsersManage, UsersManagePrivileged, SettingsSecurityManage);

    /// <summary>Permissions held by reporting applications through their API key, never by people.</summary>
    public static IReadOnlySet<string> SourcePermissions { get; } = Set(EventsIngest);

    /// <summary>The permissions of one role. An undefined role has none.</summary>
    public static IReadOnlySet<string> For(Role role) =>
        ByRole.TryGetValue(role, out var permissions) ? permissions : FrozenSet<string>.Empty;

    /// <summary>The union of the permissions of several roles (roles are additive).</summary>
    public static IReadOnlySet<string> For(IEnumerable<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        return roles.SelectMany(For).ToFrozenSet(StringComparer.Ordinal);
    }

    public static bool RequiresMfa(string permission) => MfaRequired.Contains(permission);

    private static FrozenSet<string> Set(params string[] permissions) => permissions.ToFrozenSet(StringComparer.Ordinal);
}
