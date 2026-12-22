namespace ObservabilityPlatform.Contracts.Identity;

/// <summary>
/// The signed-in person (<c>GET /api/v1/me</c>). The UI builds its navigation from <c>permissions</c>, but the
/// API checks every request itself. Roles and permissions are strings because the catalog may grow.
/// </summary>
public sealed record MeResponse(
    Guid Id,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    SourceScopeResponse SourceScope,
    bool MfaAuthenticated);

/// <summary>Which sources a person may see: every source, or only <c>sourceIds</c>.</summary>
public sealed record SourceScopeResponse(bool AllSources, IReadOnlyList<Guid> SourceIds);
