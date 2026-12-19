using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Identity;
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
        return api;
    }
}
