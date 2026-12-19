using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Identity;

/// <summary>
/// A person known to the platform, identified by the identity provider's <c>(issuer, subject)</c> (D-001).
/// Provisioned on the first valid request <b>without roles or sources</b>, so access is denied by default (D-013).
/// The source scope is either all sources or an explicit list (ARCHITECTURE section 9.3).
/// Privilege rules that need other users (only a SuperAdministrator grants admin roles, nobody changes their own
/// roles, the last SuperAdministrator stays) are application rules (Step 8).
/// </summary>
public sealed class PlatformUser
{
    public const int IssuerMaxLength = 500;
    public const int SubjectMaxLength = 255;
    public const int EmailMaxLength = 320;
    public const int DisplayNameMaxLength = 200;
    public const int MaxExplicitSources = 1_000;

    /// <summary><see cref="LastSeenAt"/> is written at most this often, so requests don't each cause a database write.</summary>
    public static readonly TimeSpan SeenInterval = TimeSpan.FromMinutes(1);

    private readonly List<RoleAssignment> _roleAssignments = [];
    private readonly List<SourceAccessGrant> _sourceAccessGrants = [];

    private PlatformUser()
    {
    }

    public Guid Id { get; private set; }

    public string Issuer { get; private set; } = string.Empty;

    public string Subject { get; private set; } = string.Empty;

    public string? Email { get; private set; }

    public string DisplayName { get; private set; } = string.Empty;

    public UserStatus Status { get; private set; }

    /// <summary>True when the user may see every source; otherwise only <see cref="SourceAccessGrants"/>.</summary>
    public bool AllSources { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? StatusChangedAt { get; private set; }

    public Guid? StatusChangedByUserId { get; private set; }

    public IReadOnlyCollection<RoleAssignment> RoleAssignments => _roleAssignments;

    public IReadOnlyCollection<SourceAccessGrant> SourceAccessGrants => _sourceAccessGrants;

    public IReadOnlySet<Role> Roles => _roleAssignments.Select(assignment => assignment.Role).ToHashSet();

    public IReadOnlySet<Guid> ExplicitSourceIds => _sourceAccessGrants.Select(grant => grant.SourceId).ToHashSet();

    public bool IsActive => Status == UserStatus.Active;

    public UserReference Reference => new(Id, DisplayName);

    public IReadOnlySet<string> Permissions => PermissionCatalog.For(Roles);

    /// <summary>
    /// Creates the record for a person seen for the first time. Issuer and subject are the identity and must be valid;
    /// profile values come from a validated token, so they are trimmed and cut to length rather than rejected.
    /// </summary>
    public static Result<PlatformUser> Provision(
        Guid id, string? issuer, string? subject, string? email, string? displayName, DateTimeOffset now)
    {
        var errors = new List<DomainError>();
        CheckIdentityPart(issuer, IssuerMaxLength, "issuer", errors);
        CheckIdentityPart(subject, SubjectMaxLength, "subject", errors);
        if (errors.Count > 0)
        {
            return Result.Failure<PlatformUser>(DomainError.Validation(errors));
        }

        var user = new PlatformUser
        {
            Id = id,
            Issuer = issuer!,
            Subject = subject!,
            Status = UserStatus.Active,
            AllSources = false,
            CreatedAt = now.ToUniversalTime(),
            LastSeenAt = now.ToUniversalTime(),
        };
        user.UpdateProfile(email, displayName);
        return Result.Success(user);
    }

    /// <summary>Applies the profile from the latest token. Returns true when something changed.</summary>
    public bool UpdateProfile(string? email, string? displayName)
    {
        var newEmail = TextRules.TrimToNull(email) is { } trimmedEmail ? Cut(trimmedEmail, EmailMaxLength) : null;
        var newDisplayName = Cut(TextRules.TrimToNull(displayName) ?? newEmail ?? Subject, DisplayNameMaxLength);
        if (newEmail == Email && newDisplayName == DisplayName)
        {
            return false;
        }

        Email = newEmail;
        DisplayName = newDisplayName;
        return true;
    }

    /// <summary>Moves <see cref="LastSeenAt"/> forward, at most once per <see cref="SeenInterval"/>. Returns true when it changed.</summary>
    public bool RecordSeen(DateTimeOffset now)
    {
        if (now - LastSeenAt < SeenInterval)
        {
            return false;
        }

        LastSeenAt = now.ToUniversalTime();
        return true;
    }

    /// <summary>Replaces the user's roles. Unchanged roles keep their rows.</summary>
    public Result SetRoles(IEnumerable<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var wanted = roles.ToHashSet();
        if (wanted.Any(role => !Enum.IsDefined(role)))
        {
            return Result.Failure(DomainError.Validation("One of the roles is not valid.", "roles"));
        }

        _roleAssignments.RemoveAll(assignment => !wanted.Contains(assignment.Role));
        foreach (var role in wanted.Where(role => _roleAssignments.All(assignment => assignment.Role != role)).Order())
        {
            _roleAssignments.Add(new RoleAssignment(role));
        }

        return Result.Success();
    }

    /// <summary>Sets the source scope: every source, or an explicit list (which must then be the only scope).</summary>
    public Result SetSourceScope(bool allSources, IEnumerable<Guid> sourceIds)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        var wanted = sourceIds.ToHashSet();
        if (allSources && wanted.Count > 0)
        {
            return Result.Failure(DomainError.Validation("Give either all sources or a list of sources, not both.", "sourceIds"));
        }

        if (wanted.Contains(Guid.Empty))
        {
            return Result.Failure(DomainError.Validation("A source ID is not valid.", "sourceIds"));
        }

        if (wanted.Count > MaxExplicitSources)
        {
            return Result.Failure(DomainError.Validation(
                $"A user can be given at most {MaxExplicitSources} sources; use all sources instead.", "sourceIds"));
        }

        AllSources = allSources;
        _sourceAccessGrants.RemoveAll(grant => !wanted.Contains(grant.SourceId));
        foreach (var sourceId in wanted.Where(sourceId => _sourceAccessGrants.All(grant => grant.SourceId != sourceId)).Order())
        {
            _sourceAccessGrants.Add(new SourceAccessGrant(sourceId));
        }

        return Result.Success();
    }

    public bool CanAccessSource(Guid sourceId) =>
        AllSources || _sourceAccessGrants.Exists(grant => grant.SourceId == sourceId);

    public bool HasPermission(string permission) => Permissions.Contains(permission);

    public Result Disable(Guid byUserId, DateTimeOffset now)
    {
        if (Status == UserStatus.Disabled)
        {
            return Result.Failure(DomainError.Conflict("The user is already disabled."));
        }

        ChangeStatus(UserStatus.Disabled, byUserId, now);
        return Result.Success();
    }

    public Result Enable(Guid byUserId, DateTimeOffset now)
    {
        if (Status == UserStatus.Active)
        {
            return Result.Failure(DomainError.Conflict("The user is already active."));
        }

        ChangeStatus(UserStatus.Active, byUserId, now);
        return Result.Success();
    }

    private void ChangeStatus(UserStatus status, Guid byUserId, DateTimeOffset now)
    {
        Status = status;
        StatusChangedAt = now.ToUniversalTime();
        StatusChangedByUserId = byUserId;
    }

    private static void CheckIdentityPart(string? value, int maxLength, string target, List<DomainError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(DomainError.Validation($"The {target} is required.", target));
        }
        else if (value.Length > maxLength)
        {
            errors.Add(DomainError.Validation($"The {target} must not be longer than {maxLength} characters.", target));
        }
        else if (TextRules.HasControlCharacters(value) || !TextRules.IsStorable(value) || value.Trim().Length != value.Length)
        {
            errors.Add(DomainError.Validation($"The {target} must not contain control characters or surrounding spaces.", target));
        }
    }

    private static string Cut(string value, int maxLength) => TextRules.Cut(TextRules.ToStorable(value)!, maxLength);
}

/// <summary>One role held by a user (table <c>user_roles</c>).</summary>
public sealed class RoleAssignment
{
    public RoleAssignment(Role role) => Role = role;

    public Role Role { get; private set; }
}

/// <summary>One source in a user's explicit scope (table <c>user_source_access</c>).</summary>
public sealed class SourceAccessGrant
{
    public SourceAccessGrant(Guid sourceId) => SourceId = sourceId;

    public Guid SourceId { get; private set; }
}
