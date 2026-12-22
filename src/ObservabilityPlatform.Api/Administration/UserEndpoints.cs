using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Administration.Users;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Administration;

/// <summary>
/// User administration (spec §5.4–5.5, F8, Workflow D, D-060): <c>users.read</c> to look, <c>users.manage</c> with MFA to
/// change. Only a SuperAdministrator changes admin roles or admins; nobody changes themselves; one SuperAdministrator
/// always stays.
/// </summary>
internal static class UserEndpoints
{
    public const string Route = "/admin/users";

    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup(Route).WithTags("Administration");

        users.MapGet(string.Empty, ListAsync)
            .RequirePermission(UsersRead)
            .WithName("ListUsers")
            .WithSummary("People known to the platform, by display name.")
            .Produces<PagedResponse<UserListItem>>()
            .ProducesValidationProblem();

        users.MapGet("/{id:guid}", GetAsync)
            .RequirePermission(UsersRead)
            .WithName("GetUser")
            .WithSummary("One person: identity, roles and permissions, source access and status.")
            .Produces<UserDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPut("/{id:guid}/roles", SetRolesAsync)
            .RequirePermission(UsersManage)
            .WithName("SetUserRoles")
            .WithSummary("Replaces the person's roles. Admin roles need a SuperAdministrator; nobody changes their own.")
            .Produces<UserDetails>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPut("/{id:guid}/source-access", SetSourceAccessAsync)
            .RequirePermission(UsersManage)
            .WithName("SetUserSourceAccess")
            .WithSummary("Sets which sources the person can see: every source, or a list.")
            .Produces<UserDetails>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        MapStatusChange(users, "disable", UserStatusChange.Disable, "DisableUser", "Refuses the person from their next request on, even with a valid token.");
        MapStatusChange(users, "enable", UserStatusChange.Enable, "EnableUser", "Lets a disabled person in again.");
        return api;
    }

    private static void MapStatusChange(RouteGroupBuilder users, string action, UserStatusChange change, string name, string summary) =>
        users.MapPost(
                $"/{{id:guid}}/{action}",
                async (Guid id, CurrentUser currentUser, ChangeUserStatusHandler handler, CancellationToken cancellationToken) =>
                    (await handler.HandleAsync(currentUser.Required, id, change, cancellationToken)).ToHttp(details => TypedResults.Ok(details)))
            .RequirePermission(UsersManage)
            .WithName(name)
            .WithSummary(summary)
            .Produces<UserDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> ListAsync(
        [Description("Part of the display name or e-mail address, ignoring case.")] string? query,
        [Description("Active or Disabled.")] string? status,
        [Description("Operator, Auditor, Administrator or SuperAdministrator.")] string? role,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")] int? page,
        [Description("Items per page: 1 to 200, default 50.")] int? pageSize,
        ListUsersHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new SearchUsersRequest { Query = query, Status = status, Role = role, Page = page, PageSize = pageSize };
        return (await handler.HandleAsync(request, cancellationToken)).ToHttp(list => TypedResults.Ok(list));
    }

    private static async Task<IResult> GetAsync(Guid id, GetUserHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, cancellationToken)).ToHttp(details => TypedResults.Ok(details));

    private static async Task<IResult> SetRolesAsync(
        Guid id, SetUserRolesRequest request, CurrentUser currentUser, SetUserRolesHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, request, cancellationToken)).ToHttp(details => TypedResults.Ok(details));

    private static async Task<IResult> SetSourceAccessAsync(
        Guid id, SetUserSourceAccessRequest request, CurrentUser currentUser, SetUserSourceAccessHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, request, cancellationToken)).ToHttp(details => TypedResults.Ok(details));
}
