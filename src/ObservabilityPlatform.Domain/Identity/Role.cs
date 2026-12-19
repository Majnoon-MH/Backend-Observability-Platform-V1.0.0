namespace ObservabilityPlatform.Domain.Identity;

/// <summary>
/// The roles of the people who use the platform (spec section 5, D-013). Roles are additive; what each one allows
/// is defined by <see cref="PermissionCatalog"/>. Stored as <c>smallint</c>, so the numbers must never change.
/// </summary>
public enum Role
{
    Operator = 0,
    Auditor = 1,
    Administrator = 2,
    SuperAdministrator = 3,
}

/// <summary>The status of a person's account. A disabled user is refused even with a valid token.</summary>
public enum UserStatus
{
    Active = 0,
    Disabled = 1,
}
