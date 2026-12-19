using System.Security.Claims;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Api.RateLimiting;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Contracts.Ingestion;

namespace ObservabilityPlatform.Api.Ingestion;

/// <summary>
/// <c>POST /api/v1/ingest/events</c> (spec F1, S5, S6, Workflow A): reporting applications submit events with their
/// source's API key. The body is read here rather than bound, so each event is judged on its own (D-042).
/// </summary>
public static partial class IngestionEndpoints
{
    public const string EventsPath = "/ingest/events";

    public static RouteGroupBuilder MapIngestionEndpoints(this RouteGroupBuilder api, RequestLimitSettings limits)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(limits);
        api.MapPost(EventsPath, IngestAsync)
            .RequireSourceApiKey()
            .RequireRateLimiting(RateLimitingSetup.IngestionPolicy)
            .WithMetadata(new RequestBodyLimit(limits.MaxIngestionBodyBytes))
            .Accepts<IngestEventsRequest>("application/json")
            .Produces<IngestEventsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("IngestEvents")
            .WithTags("Ingestion")
            .WithSummary("Submits 1 to 500 events from a reporting application.")
            .WithDescription(
                "Authenticated with the source's API key (Authorization: ApiKey obs_<keyId>_<secret>); the source is never " +
                "taken from the body. Each event is judged on its own: valid events are stored even when others are rejected, " +
                "and an event ID that was already received is reported as Duplicate and not stored again. Secrets and personal " +
                "data are redacted before anything is stored. 400 only when the submission as a whole can't be read.");
        return api;
    }

    private static async Task<IResult> IngestAsync(
        HttpContext context,
        IngestEventsHandler handler,
        IOptions<RequestLimitSettings> limits,
        ILogger<IngestEventsHandler> logger,
        CancellationToken cancellationToken)
    {
        var sourceId = Guid.Parse(context.User.FindFirstValue(PlatformClaimTypes.SourceId)!);
        var (document, problem) = await JsonRequestBody.ReadAsync(
            context.Request, RequestBodyLimitMiddleware.LimitFor(context, limits.Value), cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        using (document)
        {
            var result = await handler.HandleAsync(sourceId, document!.RootElement, cancellationToken);
            if (result.IsSuccess)
            {
                var outcome = result.Value;
                LogIngested(logger, sourceId, outcome.Received, outcome.Accepted, outcome.Duplicates, outcome.Rejected);
            }

            return result.ToHttp(response => TypedResults.Ok(response));
        }
    }

    [LoggerMessage(EventId = 1010, Level = LogLevel.Information,
        Message = "Source {SourceId} submitted {Received} events: {Accepted} accepted ({Duplicates} of them duplicates), {Rejected} rejected.")]
    private static partial void LogIngested(ILogger logger, Guid sourceId, int received, int accepted, int duplicates, int rejected);
}
