using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Events;
using ObservabilityPlatform.Contracts.Events;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Events;

/// <summary>Event investigation (spec F2, F3, Workflow B): <c>events.read</c>, always limited to the person's sources.</summary>
internal static class EventEndpoints
{
    public const string Route = "/events";

    public static RouteGroupBuilder MapEventEndpoints(this RouteGroupBuilder api)
    {
        var events = api.MapGroup(Route).WithTags("Events");

        events.MapGet(string.Empty, SearchAsync)
            .RequirePermission(EventsRead)
            .WithName("SearchEvents")
            .WithSummary("Finds events in a period (default the last 24 hours, at most 30 days), newest first by default.")
            .WithDescription(
                "Only events of the sources the caller can see are searched. Several values of one filter match any of them; " +
                "different filters must all match. Every invalid value is explained in errors, under its parameter name. " +
                "The response echoes the period that was searched.")
            .Produces<EventSearchResponse>()
            .ProducesValidationProblem();

        events.MapGet("/{id:guid}", GetAsync)
            .RequirePermission(EventsRead)
            .WithName("GetEvent")
            .WithSummary("One event with everything stored about it.")
            .WithDescription(
                "The exception's message and stack trace need events.read-exception-details; without it they are null and " +
                "exceptionDetailsHidden is true. An event of a source the caller can't see is 404, like one that doesn't exist.")
            .Produces<EventDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> SearchAsync(
        [Description("Start of the period, inclusive: an ISO-8601 time with a time zone (Z or ±hh:mm, + sent as %2B). Default: 24 hours before 'to'.")]
        string? from,
        [Description("End of the period, exclusive. Default: now. The period may not exceed 30 days.")]
        string? to,
        [Description("Information, Warning, Error or Critical; repeat for several.")]
        string[]? severity,
        [Description("An endpoint, normalized like reported ones (POST /api/orders/42 matches POST /api/orders/{id}).")]
        string? endpoint,
        [Description("Validation, Database, Timeout, ExternalService, Authentication, Authorization, NotFound, Conflict, RateLimited, Internal or Other; repeat for several.")]
        string[]? errorCategory,
        [Description("A source ID; repeat for several (at most 50). Each must be a source the caller can see.")]
        string[]? sourceId,
        [Description("Events of one request or activity: exact match.")]
        string? correlationId,
        [Description("Newest (default) or Longest: longest duration first, events without a duration last.")]
        string? sort,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")]
        int? page,
        [Description("Items per page: 1 to 200, default 50.")]
        int? pageSize,
        CurrentUser currentUser,
        SearchEventsHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new SearchEventsRequest
        {
            From = from,
            To = to,
            Severities = severity,
            Endpoint = endpoint,
            ErrorCategories = errorCategory,
            SourceIds = sourceId,
            CorrelationId = correlationId,
            Sort = sort,
            Page = page,
            PageSize = pageSize,
        };
        return (await handler.HandleAsync(currentUser.Required, request, cancellationToken)).ToHttp(response => TypedResults.Ok(response));
    }

    private static async Task<IResult> GetAsync(Guid id, CurrentUser currentUser, GetEventDetailsHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(currentUser.Required, id, cancellationToken)).ToHttp(details => TypedResults.Ok(details));
}
