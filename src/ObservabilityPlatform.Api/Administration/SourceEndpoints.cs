using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Administration.Sources;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Administration;

/// <summary>Source administration (Workflow D): <c>sources.read</c> to view, <c>sources.manage</c> (with MFA) to act.</summary>
internal static class SourceEndpoints
{
    public const string Route = "/admin/sources";

    public static RouteGroupBuilder MapSourceEndpoints(this RouteGroupBuilder api)
    {
        var sources = api.MapGroup(Route).WithTags("Sources");

        sources.MapGet(string.Empty, ListAsync)
            .RequirePermission(SourcesRead)
            .WithName("ListSources")
            .WithSummary("Sources ordered by name, optionally filtered by status.")
            .Produces<PagedResponse<SourceListItem>>()
            .ProducesValidationProblem();

        sources.MapPost(string.Empty, RegisterAsync)
            .RequirePermission(SourcesManage)
            .WithName("RegisterSource")
            .WithSummary("Registers a source. It starts Active, without keys.")
            .Produces<SourceDetails>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        sources.MapGet("/{id:guid}", GetAsync)
            .RequirePermission(SourcesRead)
            .WithName("GetSource")
            .WithSummary("A source with its keys (never their secrets).")
            .Produces<SourceDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        MapStatusChange(sources, "disable", SourceStatusChange.Disable, "DisableSource", "Stops accepting events from the source until it is enabled again.");
        MapStatusChange(sources, "enable", SourceStatusChange.Enable, "EnableSource", "Accepts events from a disabled source again.");
        MapStatusChange(sources, "revoke", SourceStatusChange.Revoke, "RevokeSource", "Permanently stops the source and revokes all its keys.");

        sources.MapPost("/{id:guid}/keys", CreateKeyAsync)
            .RequirePermission(SourcesManage)
            .WithName("CreateSourceKey")
            .WithSummary("Creates an API key. The response is the only time the full key is shown.")
            .Produces<CreatedSourceKey>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // The key is addressed by its id (keys[].id), not by its public keyId, like every other resource.
        sources.MapPost("/{sourceId:guid}/keys/{id:guid}/revoke", RevokeKeyAsync)
            .RequirePermission(SourcesManage)
            .WithName("RevokeSourceKey")
            .WithSummary("Revokes one key (its id, not its public keyId); it is refused from the next request on.")
            .Produces<SourceDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static void MapStatusChange(RouteGroupBuilder sources, string action, SourceStatusChange change, string name, string summary) =>
        sources.MapPost(
                $"/{{id:guid}}/{action}",
                async (Guid id, CurrentUser currentUser, ChangeSourceStatusHandler handler, CancellationToken cancellationToken) =>
                    (await handler.HandleAsync(currentUser.Required, id, change, cancellationToken)).ToHttp(details => TypedResults.Ok(details)))
            .RequirePermission(SourcesManage)
            .WithName(name)
            .WithSummary(summary)
            .Produces<SourceDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> ListAsync(
        string? status, int? page, int? pageSize, ListSourcesHandler handler, CancellationToken cancellationToken)
    {
        if (!ResultResponses.TryParseQueryEnum<SourceStatus>(status, "status", out var wanted, out var problem))
        {
            return problem!;
        }

        return (await handler.HandleAsync(wanted, page, pageSize, cancellationToken)).ToHttp(list => TypedResults.Ok(list));
    }

    private static async Task<IResult> RegisterAsync(
        RegisterSourceRequest request, CurrentUser currentUser, RegisterSourceHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, request, cancellationToken))
            .ToHttp(details => TypedResults.Created(Location(details.Id), details));

    private static async Task<IResult> GetAsync(Guid id, GetSourceHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, cancellationToken)).ToHttp(details => TypedResults.Ok(details));

    private static async Task<IResult> CreateKeyAsync(
        Guid id, CreateSourceKeyRequest? request, CurrentUser currentUser, CreateSourceKeyHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, request ?? new CreateSourceKeyRequest(null, null), cancellationToken))
            .ToHttp(key => TypedResults.Created(Location(id), key));

    private static async Task<IResult> RevokeKeyAsync(
        Guid sourceId, Guid id, CurrentUser currentUser, RevokeSourceKeyHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, sourceId, id, cancellationToken)).ToHttp(details => TypedResults.Ok(details));

    private static string Location(Guid sourceId) => $"{ApiRoutes.V1}{Route}/{sourceId}";
}
