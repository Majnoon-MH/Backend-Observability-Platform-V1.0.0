using ObservabilityPlatform.Contracts.Identity;

namespace ObservabilityPlatform.Contracts.Administration;

/// <summary>Whether a person may use the platform. A disabled person is refused even with a valid token.</summary>
public enum UserStatus
{
    Active,
    Disabled,
}

/// <summary>The query of <c>GET /api/v1/admin/users</c>, as sent; every invalid value is explained under its parameter.</summary>
public sealed record SearchUsersRequest
{
    /// <summary>Part of the display name or e-mail address, ignoring case.</summary>
    public string? Query { get; init; }

    public string? Status { get; init; }

    public string? Role { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>A person in the user list. Roles are names (the catalog may grow), as in <c>GET /me</c>.</summary>
public sealed record UserListItem(
    Guid Id,
    string DisplayName,
    string? Email,
    UserStatus Status,
    IReadOnlyList<string> Roles,
    bool AllSources,
    int SourceCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt);

/// <summary>
/// One person (<c>GET /api/v1/admin/users/{id}</c> and every user change): identity at the sign-in provider, roles and
/// the permissions they give, source access with the sources' names, and the last status change.
/// </summary>
public sealed record UserDetails(
    Guid Id,
    string DisplayName,
    string? Email,
    string Issuer,
    string Subject,
    UserStatus Status,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool AllSources,
    IReadOnlyList<VisibleSource> Sources,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? StatusChangedAt,
    Guid? StatusChangedByUserId);

/// <summary>The body of <c>PUT /api/v1/admin/users/{id}/roles</c>: the complete set of roles the person should have.</summary>
public sealed record SetUserRolesRequest(IReadOnlyList<string>? Roles);

/// <summary>
/// The body of <c>PUT /api/v1/admin/users/{id}/source-access</c>: every source, or exactly <see cref="SourceIds"/>
/// (an empty list means none).
/// </summary>
public sealed record SetUserSourceAccessRequest(bool? AllSources, IReadOnlyList<Guid>? SourceIds);
