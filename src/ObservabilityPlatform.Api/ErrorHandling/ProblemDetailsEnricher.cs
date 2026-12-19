using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ObservabilityPlatform.Api.Middleware;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.Api.ErrorHandling;

/// <summary>
/// Gives every ProblemDetails response the platform's wire format (D-025): a <c>type</c> URN, a <c>code</c>,
/// a <c>traceId</c> and the request's <c>correlationId</c>.
/// </summary>
internal static class ProblemDetailsEnricher
{
    public const string CodeKey = "code";
    public const string TraceIdKey = "traceId";
    public const string CorrelationIdKey = "correlationId";

    public static void Enrich(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        var httpContext = context.HttpContext;
        var status = problem.Status ?? httpContext.Response.StatusCode;

        var code = ResolveCode(problem, status);
        problem.Status = status;
        problem.Type = ProblemCodes.TypeFor(code);
        problem.Extensions[CodeKey] = code;
        problem.Extensions[TraceIdKey] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        if (CorrelationIds.TryGet(httpContext, out var correlationId))
        {
            problem.Extensions[CorrelationIdKey] = correlationId;
        }
    }

    private static string ResolveCode(ProblemDetails problem, int status)
    {
        if (problem.Extensions.TryGetValue(CodeKey, out var explicitCode) && explicitCode is string { Length: > 0 } code)
        {
            return code;
        }

        return problem is HttpValidationProblemDetails
            ? ProblemCodes.ValidationFailed
            : ProblemCodeMap.ForStatus(status);
    }
}
