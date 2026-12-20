using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>
/// The person behind the current request: their platform record as it was when the request started, plus whether
/// their token comes from a multi-factor sign-in. Handlers receive it explicitly and never trust anything else.
/// </summary>
public sealed record SignedInUser
{
    public required Guid Id { get; init; }

    public required string DisplayName { get; init; }

    public string? Email { get; init; }

    public required UserStatus Status { get; init; }

    public required IReadOnlySet<Role> Roles { get; init; }

    public required IReadOnlySet<string> Permissions { get; init; }

    public required bool AllSources { get; init; }

    public required IReadOnlySet<Guid> SourceIds { get; init; }

    public required bool MfaAuthenticated { get; init; }

    public bool IsActive => Status == UserStatus.Active;

    public UserReference Reference => new(Id, DisplayName);

    public bool HasPermission(string permission) => Permissions.Contains(permission);

    /// <summary>Record-level access (ARCHITECTURE section 9.3): every source, or the explicit list. Queries apply it.</summary>
    public SourceScope Scope => AllSources ? SourceScope.All : SourceScope.Only(SourceIds);

    /// <summary>Whether <paramref name="sourceId"/> is inside <see cref="Scope"/>.</summary>
    public bool CanAccessSource(Guid sourceId) => AllSources || SourceIds.Contains(sourceId);

    public static SignedInUser From(PlatformUser user, bool mfaAuthenticated)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new SignedInUser
        {
            Id = user.Id,
            DisplayName = user.DisplayName,
            Email = user.Email,
            Status = user.Status,
            Roles = user.Roles,
            Permissions = user.Permissions,
            AllSources = user.AllSources,
            SourceIds = user.ExplicitSourceIds,
            MfaAuthenticated = mfaAuthenticated,
        };
    }
}

/// <summary>Who a validated token says the caller is. The issuer and subject identify the person (D-001).</summary>
public sealed record SignInIdentity(string Issuer, string Subject, string? Email, string? DisplayName, bool MfaAuthenticated);
