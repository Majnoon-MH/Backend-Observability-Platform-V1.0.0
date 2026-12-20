using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;

namespace ObservabilityPlatform.Api.Identity;

internal static class IdentityEndpoints
{
    public static RouteGroupBuilder MapIdentityEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/me", (CurrentUser currentUser) => TypedResults.Ok(GetMeHandler.Handle(currentUser.Required)))
            .RequireSignedInUser()
            .WithName("GetMe")
            .WithTags("Identity")
            .WithSummary("The signed-in person: profile, roles, permissions and source scope.")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        api.MapGet("/me/sources", ListSourcesAsync)
            .RequireSignedInUser()
            .WithName("ListMySources")
            .WithTags("Identity")
            .WithSummary("The sources the signed-in person can see, by name: the choices for source filters.")
            .WithDescription(
                "Disabled and revoked sources are included, with their status, because their events stay searchable. " +
                "People without access to any source get an empty list.")
            .Produces<PagedResponse<VisibleSource>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        return api;
    }

    private static async Task<IResult> ListSourcesAsync(
        [Description("1-based page number. page × pageSize may not exceed 10,000.")]
        int? page,
        [Description("Items per page: 1 to 200, default 50.")]
        int? pageSize,
        CurrentUser currentUser,
        ListVisibleSourcesHandler handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, page, pageSize, cancellationToken)).ToHttp(sources => TypedResults.Ok(sources));
}
