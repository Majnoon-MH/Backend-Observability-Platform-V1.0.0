using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Incidents;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Incidents;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Incidents;

/// <summary>
/// Incident grouping and review (spec F4, F5, Workflows B and C): <c>incidents.read</c> to look,
/// <c>incidents.read-history</c> for the history and <c>incidents.change-status</c> to review; always limited to the
/// person's sources.
/// </summary>
internal static class IncidentEndpoints
{
    public const string Route = "/incidents";

    public static RouteGroupBuilder MapIncidentEndpoints(this RouteGroupBuilder api)
    {
        var incidents = api.MapGroup(Route).WithTags("Incidents");

        incidents.MapGet(string.Empty, SearchAsync)
            .RequirePermission(IncidentsRead)
            .WithName("SearchIncidents")
            .WithSummary("Lists incidents, most recently seen first by default.")
            .WithDescription(
                "Only incidents of the sources the caller can see are listed. Several values of one filter match any of them; " +
                "different filters must all match. Without from and to, incidents are listed whenever they were last seen.")
            .Produces<PagedResponse<IncidentListItem>>()
            .ProducesValidationProblem();

        incidents.MapGet("/{id:guid}", GetAsync)
            .RequirePermission(IncidentsRead)
            .WithName("GetIncident")
            .WithSummary("One incident, with the statuses it can move to next.")
            .Produces<IncidentDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        incidents.MapGet("/{id:guid}/events", EventsAsync)
            .RequirePermission(IncidentsRead)
            .WithName("ListIncidentEvents")
            .WithSummary("The incident's events, newest first: grouping is no proof of one root cause, so each occurrence can be inspected.")
            .Produces<EventPage>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        incidents.MapGet("/{id:guid}/history", HistoryAsync)
            .RequirePermission(IncidentsReadHistory)
            .WithName("GetIncidentHistory")
            .WithSummary("Every status change of the incident, newest first: from, to, when, who and the note.")
            .Produces<PagedResponse<IncidentHistoryItem>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        incidents.MapPost("/{id:guid}/status-changes", ChangeStatusAsync)
            .RequirePermission(IncidentsChangeStatus)
            .WithName("ChangeIncidentStatus")
            .WithSummary("Moves the incident to Reviewed, Muted or Reopened, with an optional note; returns the updated incident.")
            .WithDescription(
                "Send the statusVersion you saw as expectedVersion: 409 concurrency-conflict means someone changed it first. " +
                "409 invalid-status-transition means the move isn't allowed from the current status (see allowedNextStatuses). " +
                "The change is kept in the incident's history and in the audit log.")
            .Produces<IncidentDetails>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> SearchAsync(
        [Description("Last seen at or after this time: an ISO-8601 time with a time zone (Z or ±hh:mm, + sent as %2B).")]
        string? from,
        [Description("Last seen before this time.")]
        string? to,
        [Description("New, Reviewed, Muted or Reopened; repeat for several.")]
        string[]? status,
        [Description("Information, Warning, Error or Critical (the highest the incident has seen); repeat for several.")]
        string[]? severity,
        [Description("A source ID; repeat for several (at most 50). Each must be a source the caller can see.")]
        string[]? sourceId,
        [Description("An endpoint, normalized like reported ones (POST /api/orders/42 matches POST /api/orders/{id}).")]
        string? endpoint,
        [Description("LastSeen (default) or Occurrences: most occurrences first.")]
        string? sort,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")]
        int? page,
        [Description("Items per page: 1 to 200, default 50.")]
        int? pageSize,
        CurrentUser currentUser,
        SearchIncidentsHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new SearchIncidentsRequest
        {
            From = from,
            To = to,
            Statuses = status,
            Severities = severity,
            SourceIds = sourceId,
            Endpoint = endpoint,
            Sort = sort,
            Page = page,
            PageSize = pageSize,
        };
        return (await handler.HandleAsync(currentUser.Required, request, cancellationToken)).ToHttp(list => TypedResults.Ok(list));
    }

    private static async Task<IResult> GetAsync(Guid id, CurrentUser currentUser, GetIncidentHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, cancellationToken)).ToHttp(details => TypedResults.Ok(details));

    private static async Task<IResult> EventsAsync(
        Guid id,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")] int? page,
        [Description("Items per page: 1 to 200, default 50.")] int? pageSize,
        CurrentUser currentUser,
        ListIncidentEventsHandler handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, page, pageSize, cancellationToken)).ToHttp(events => TypedResults.Ok(events));

    private static async Task<IResult> HistoryAsync(
        Guid id,
        [Description("1-based page number.")] int? page,
        [Description("Items per page: 1 to 200, default 50.")] int? pageSize,
        CurrentUser currentUser,
        GetIncidentHistoryHandler handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, page, pageSize, cancellationToken)).ToHttp(history => TypedResults.Ok(history));

    private static async Task<IResult> ChangeStatusAsync(
        Guid id, ChangeIncidentStatusRequest request, CurrentUser currentUser, ChangeIncidentStatusHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, request, cancellationToken)).ToHttp(details => TypedResults.Ok(details));
}
