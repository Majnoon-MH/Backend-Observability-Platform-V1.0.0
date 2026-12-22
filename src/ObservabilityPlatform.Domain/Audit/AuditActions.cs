using System.Collections.Frozen;

namespace ObservabilityPlatform.Domain.Audit;

/// <summary>Every audited action and its category (ARCHITECTURE section 9.6). The values are part of the API (<c>GET /audit</c>).</summary>
public static class AuditActions
{
    public const string IncidentStatusChanged = "incident.status_changed";
    public const string SourceRegistered = "source.registered";
    public const string SourceDisabled = "source.disabled";
    public const string SourceEnabled = "source.enabled";
    public const string SourceRevoked = "source.revoked";
    public const string SourceKeyCreated = "source.key_created";
    public const string SourceKeyRevoked = "source.key_revoked";
    public const string UserProvisioned = "user.provisioned";
    public const string UserRolesChanged = "user.roles_changed";
    public const string UserSourceAccessChanged = "user.source_access_changed";
    public const string UserDisabled = "user.disabled";
    public const string UserEnabled = "user.enabled";
    public const string BootstrapSuperAdministratorApplied = "bootstrap.super_administrator_applied";

    /// <summary>Written by <c>properties/scripts/retention-cleanup.sql</c>, not by the application (D-062).</summary>
    public const string RetentionCleanup = "retention.cleanup";
    public const string AuthenticationFailed = "security.authentication_failed";
    public const string AccessDenied = "security.access_denied";
    public const string MfaRequired = "security.mfa_required";
    public const string RateLimited = "security.rate_limited";

    private static readonly FrozenDictionary<string, AuditCategory> Categories = new Dictionary<string, AuditCategory>
    {
        [IncidentStatusChanged] = AuditCategory.Incident,
        [SourceRegistered] = AuditCategory.Administration,
        [SourceDisabled] = AuditCategory.Administration,
        [SourceEnabled] = AuditCategory.Administration,
        [SourceRevoked] = AuditCategory.Administration,
        [SourceKeyCreated] = AuditCategory.Administration,
        [SourceKeyRevoked] = AuditCategory.Administration,
        [UserProvisioned] = AuditCategory.Administration,
        [UserRolesChanged] = AuditCategory.Administration,
        [UserSourceAccessChanged] = AuditCategory.Administration,
        [UserDisabled] = AuditCategory.Administration,
        [UserEnabled] = AuditCategory.Administration,
        [BootstrapSuperAdministratorApplied] = AuditCategory.Administration,
        [RetentionCleanup] = AuditCategory.Administration,
        [AuthenticationFailed] = AuditCategory.Security,
        [AccessDenied] = AuditCategory.Security,
        [MfaRequired] = AuditCategory.Security,
        [RateLimited] = AuditCategory.Security,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every action, in the order of ARCHITECTURE section 9.6.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        IncidentStatusChanged,
        SourceRegistered,
        SourceDisabled,
        SourceEnabled,
        SourceRevoked,
        SourceKeyCreated,
        SourceKeyRevoked,
        UserProvisioned,
        UserRolesChanged,
        UserSourceAccessChanged,
        UserDisabled,
        UserEnabled,
        BootstrapSuperAdministratorApplied,
        RetentionCleanup,
        AuthenticationFailed,
        AccessDenied,
        MfaRequired,
        RateLimited,
    ];

    public static bool IsKnown(string? action) => action is not null && Categories.ContainsKey(action);

    /// <summary>The category of a known action. An unknown action is a programming error.</summary>
    public static AuditCategory CategoryOf(string action) =>
        action is not null && Categories.TryGetValue(action, out var category)
            ? category
            : throw new ArgumentException($"'{action}' is not a known audit action.", nameof(action));
}
