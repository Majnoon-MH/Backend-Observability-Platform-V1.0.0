using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;
using DomainUserStatus = ObservabilityPlatform.Domain.Identity.UserStatus;

namespace ObservabilityPlatform.Infrastructure.Identity;

/// <summary>People for administrators (D-060): ordered by display name as people sort names, then ID; roles and grants load with each person.</summary>
internal sealed class UserQueries(PlatformDbContext dbContext) : IUserQueries
{
    /// <summary>PostgreSQL's language-neutral ICU collation: case and accents only break ties, whatever collation the database was created with.</summary>
    private const string NameCollation = "und-x-icu";

    public async Task<PagedResponse<UserListItem>> ListAsync(UserSearchCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var users = dbContext.PlatformUsers.AsNoTracking();
        if (criteria.Query is { } query)
        {
            var pattern = "%" + EscapeLike(query) + "%";
            users = users.Where(user => EF.Functions.ILike(user.DisplayName, pattern, "\\")
                || (user.Email != null && EF.Functions.ILike(user.Email, pattern, "\\")));
        }

        if (criteria.Status is { } status)
        {
            users = users.Where(user => user.Status == status);
        }

        if (criteria.Role is { } role)
        {
            users = users.Where(user => user.RoleAssignments.Any(assignment => assignment.Role == role));
        }

        var totalCount = await users.LongCountAsync(cancellationToken);
        var page = criteria.Page;
        var rows = await users
            .OrderBy(user => EF.Functions.Collate(user.DisplayName, NameCollation))
            .ThenBy(user => user.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<UserListItem>(
            [.. rows.Select(user => new UserListItem(
                user.Id,
                user.DisplayName,
                user.Email,
                ToContract(user.Status),
                UserRoles.Names(user.Roles),
                user.AllSources,
                user.ExplicitSourceIds.Count,
                user.CreatedAt,
                user.LastSeenAt))],
            page.Page,
            page.PageSize,
            totalCount,
            page.TotalPages(totalCount));
    }

    public async Task<UserDetails?> FindDetailsAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await dbContext.PlatformUsers.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (user is null)
        {
            return null;
        }

        List<Guid> granted = [.. user.ExplicitSourceIds];
        var sources = await dbContext.Sources.AsNoTracking()
            .Where(source => granted.Contains(source.Id))
            .OrderBy(source => EF.Property<string>(source, SourceConfiguration.NameKey))
            .ThenBy(source => source.Id)
            .Select(source => new { source.Id, source.Name, source.Status })
            .ToListAsync(cancellationToken);

        return new UserDetails(
            user.Id,
            user.DisplayName,
            user.Email,
            user.Issuer,
            user.Subject,
            ToContract(user.Status),
            UserRoles.Names(user.Roles),
            [.. PlatformPermissions.All.Where(user.Permissions.Contains)],
            user.AllSources,
            [.. sources.Select(source => new VisibleSource(source.Id, source.Name, SourceMapping.ToContract(source.Status)))],
            user.CreatedAt,
            user.LastSeenAt,
            user.StatusChangedAt,
            user.StatusChangedByUserId);
    }

    private static Contracts.Administration.UserStatus ToContract(DomainUserStatus status) => status switch
    {
        DomainUserStatus.Active => Contracts.Administration.UserStatus.Active,
        DomainUserStatus.Disabled => Contracts.Administration.UserStatus.Disabled,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown user status."),
    };

    /// <summary>Searches for the text as typed: <c>%</c>, <c>_</c> and the escape character match only themselves.</summary>
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
