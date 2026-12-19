namespace ObservabilityPlatform.Domain.Identity;

/// <summary>Every permission the platform knows (ARCHITECTURE section 9.2). The values are part of the API (<c>GET /me</c>).</summary>
public static class PlatformPermissions
{
    public const string EventsIngest = "events.ingest";
    public const string EventsRead = "events.read";
    public const string EventsReadExceptionDetails = "events.read-exception-details";
    public const string IncidentsRead = "incidents.read";
    public const string IncidentsReadHistory = "incidents.read-history";
    public const string IncidentsChangeStatus = "incidents.change-status";
    public const string MetricsRead = "metrics.read";
    public const string AuditRead = "audit.read";
    public const string SecurityEventsRead = "security-events.read";
    public const string SourcesRead = "sources.read";
    public const string SourcesManage = "sources.manage";
    public const string UsersRead = "users.read";
    public const string UsersManage = "users.manage";
    public const string UsersManagePrivileged = "users.manage-privileged";
    public const string SettingsSecurityManage = "settings.security.manage";

    /// <summary>Every permission, in the order of the catalog table.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        EventsIngest,
        EventsRead,
        EventsReadExceptionDetails,
        IncidentsRead,
        IncidentsReadHistory,
        IncidentsChangeStatus,
        MetricsRead,
        AuditRead,
        SecurityEventsRead,
        SourcesRead,
        SourcesManage,
        UsersRead,
        UsersManage,
        UsersManagePrivileged,
        SettingsSecurityManage,
    ];
}
