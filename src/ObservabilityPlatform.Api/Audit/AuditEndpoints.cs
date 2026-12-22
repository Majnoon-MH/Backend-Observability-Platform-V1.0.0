using System.ComponentModel;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Audit;
using ObservabilityPlatform.Contracts.Audit;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.Api.Audit;

/// <summary>
/// The audit log (spec F8, <c>audit.read</c>) and the security view of refused requests (spec S9, S10,
/// <c>security-events.read</c>), D-061. Both are read-only: nothing in the API can change or delete audit records.
/// </summary>
internal static class AuditEndpoints
{
    public static RouteGroupBuilder MapAuditEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/audit", SearchAsync)
            .RequirePermission(AuditRead)
            .WithName("SearchAudit")
            .WithTags("Audit")
            .WithSummary("Audit entries of a period, newest first: who did what to which record, with before and after.")
            .Produces<AuditSearchResponse>()
            .ProducesValidationProblem();

        api.MapGet("/security/activity", ActivityAsync)
            .RequirePermission(SecurityEventsRead)
            .WithName("GetSecurityActivity")
            .WithTags("Audit")
            .WithSummary("Refused requests of a period: totals per kind, the callers and addresses with the most, and the entries.")
            .WithDescription(
                "Failed authentications, denials, missing second factors and rate limiting, counted per minute (so totals count requests). " +
                "Sign-in failures at Keycloak are in Keycloak's own event log (D-059).")
            .Produces<SecurityActivityResponse>()
            .ProducesValidationProblem();
        return api;
    }

    private static async Task<IResult> SearchAsync(
        [Description("Start of the period, inclusive (ISO-8601 with a time zone; + sent as %2B). Default: 24 hours before 'to'.")] string? from,
        [Description("End of the period, exclusive. Default: now. At most 30 days.")] string? to,
        [Description("Incident, Administration or Security; repeat for several.")] string[]? category,
        [Description("An action such as incident.status_changed or user.roles_changed; repeat for several.")] string[]? action,
        [Description("The actor's ID as recorded: a user's or source's ID, or the key ID a refused caller presented.")] string? actorId,
        [Description("incident, source, source_key, user or endpoint.")] string? targetType,
        [Description("The target's ID; needs targetType.")] string? targetId,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")] int? page,
        [Description("Items per page: 1 to 200, default 50.")] int? pageSize,
        SearchAuditHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new SearchAuditRequest
        {
            From = from,
            To = to,
            Categories = category,
            Actions = action,
            ActorId = actorId,
            TargetType = targetType,
            TargetId = targetId,
            Page = page,
            PageSize = pageSize,
        };
        return (await handler.HandleAsync(request, cancellationToken)).ToHttp(result => TypedResults.Ok(result));
    }

    private static async Task<IResult> ActivityAsync(
        [Description("Start of the period, inclusive (ISO-8601 with a time zone; + sent as %2B). Default: 24 hours before 'to'.")] string? from,
        [Description("End of the period, exclusive. Default: now. At most 30 days.")] string? to,
        [Description("security.authentication_failed, security.access_denied, security.mfa_required or security.rate_limited; repeat for several.")]
        string[]? action,
        [Description("1-based page number. page × pageSize may not exceed 10,000.")] int? page,
        [Description("Items per page: 1 to 200, default 50.")] int? pageSize,
        SecurityActivityHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new SecurityActivityRequest { From = from, To = to, Actions = action, Page = page, PageSize = pageSize };
        return (await handler.HandleAsync(request, cancellationToken)).ToHttp(result => TypedResults.Ok(result));
    }
}
