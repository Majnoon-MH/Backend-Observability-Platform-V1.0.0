using System.Collections.Frozen;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Common;
using DomainRole = ObservabilityPlatform.Domain.Identity.Role;
using DomainUserStatus = ObservabilityPlatform.Domain.Identity.UserStatus;

namespace ObservabilityPlatform.Application.Administration.Users;

/// <summary>Reads people for administrators (port; Infrastructure.Identity).</summary>
public interface IUserQueries
{
    Task<PagedResponse<UserListItem>> ListAsync(UserSearchCriteria criteria, CancellationToken cancellationToken);

    Task<UserDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>A checked user search: optional text, status and role, by display name; paged.</summary>
public sealed record UserSearchCriteria
{
    public const int QueryMaxLength = 200;

    private UserSearchCriteria(PageRequest page) => Page = page;

    public PageRequest Page { get; }

    /// <summary>Part of the display name or e-mail address, ignoring case; null: everyone.</summary>
    public string? Query { get; private init; }

    public DomainUserStatus? Status { get; private init; }

    public DomainRole? Role { get; private init; }

    public static Result<UserSearchCriteria> Parse(SearchUsersRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reader = new QueryReader();
        var query = string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim();
        if (query?.Length > QueryMaxLength)
        {
            reader.Add(DomainError.Validation($"query must not be longer than {QueryMaxLength} characters.", "query"));
        }

        DomainUserStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            status = reader.Choice(request.Status, "status", Contracts.Administration.UserStatus.Active) == Contracts.Administration.UserStatus.Active
                ? DomainUserStatus.Active
                : DomainUserStatus.Disabled;
        }

        DomainRole? role = null;
        if (!string.IsNullOrWhiteSpace(request.Role))
        {
            if (UserRoles.TryParse(request.Role.Trim(), out var parsed))
            {
                role = parsed;
            }
            else
            {
                reader.Add(DomainError.Validation(UserRoles.RoleMessage, "role"));
            }
        }

        var page = reader.Page(request.Page, request.PageSize);
        return reader.Finish(() => new UserSearchCriteria(page!) { Query = query, Status = status, Role = role });
    }
}

/// <summary>Role names, as the API and <c>GET /me</c> write them.</summary>
public static class UserRoles
{
    public static readonly string RoleMessage = $"Each role must be one of {string.Join(", ", Enum.GetNames<DomainRole>())}.";

    private static readonly FrozenDictionary<string, DomainRole> ByName =
        Enum.GetValues<DomainRole>().ToFrozenDictionary(role => role.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A role by name, ignoring case; numbers and unknown names are refused.</summary>
    public static bool TryParse(string? value, out DomainRole role)
    {
        role = default;
        return value is not null && ByName.TryGetValue(value, out role);
    }

    /// <summary>Role names in the order of the catalog.</summary>
    public static IReadOnlyList<string> Names(IEnumerable<DomainRole> roles) => [.. roles.Order().Select(role => role.ToString())];
}

/// <summary>The errors user administration shares.</summary>
public static class UserErrors
{
    public static DomainError UserNotFound { get; } = DomainError.NotFound("The user was not found.");

    public static DomainError LastSuperAdministrator { get; } =
        DomainError.Conflict("The last active SuperAdministrator must stay one: give the role to someone else first.");
}
