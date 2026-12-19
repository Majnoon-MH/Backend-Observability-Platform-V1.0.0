using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Api.Middleware;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.UnitTests.Api.ErrorHandling;

public sealed class ProblemDetailsEnricherTests
{
    [Fact]
    public void Enrich_SetsTypeUrnCodeTraceIdAndCorrelationId()
    {
        var context = CreateContext(new ProblemDetails { Status = 404 });
        context.HttpContext.Items[CorrelationIds.HttpContextItemKey] = "corr-1";
        context.HttpContext.TraceIdentifier = "trace-1";

        ProblemDetailsEnricher.Enrich(context);

        var problem = context.ProblemDetails;
        problem.Type.ShouldBe("urn:observability:problem:not-found");
        problem.Status.ShouldBe(404);
        problem.Extensions[ProblemDetailsEnricher.CodeKey].ShouldBe(ProblemCodes.NotFound);
        problem.Extensions[ProblemDetailsEnricher.TraceIdKey].ShouldBe("trace-1");
        problem.Extensions[ProblemDetailsEnricher.CorrelationIdKey].ShouldBe("corr-1");
    }

    [Fact]
    public void Enrich_ExplicitCode_IsKept()
    {
        var problem = new ProblemDetails { Status = 403 };
        problem.Extensions[ProblemDetailsEnricher.CodeKey] = ProblemCodes.MfaRequired;
        var context = CreateContext(problem);

        ProblemDetailsEnricher.Enrich(context);

        problem.Type.ShouldBe(ProblemCodes.TypeFor(ProblemCodes.MfaRequired));
        problem.Extensions[ProblemDetailsEnricher.CodeKey].ShouldBe(ProblemCodes.MfaRequired);
    }

    [Theory]
    [InlineData("")]
    [InlineData(42)]
    public void Enrich_UnusableExplicitCode_FallsBackToTheStatusCode(object code)
    {
        var problem = new ProblemDetails { Status = 409 };
        problem.Extensions[ProblemDetailsEnricher.CodeKey] = code;

        ProblemDetailsEnricher.Enrich(CreateContext(problem));

        problem.Extensions[ProblemDetailsEnricher.CodeKey].ShouldBe(ProblemCodes.Conflict);
    }

    [Fact]
    public void Enrich_ValidationProblem_UsesValidationFailed()
    {
        var problem = new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["name"] = ["Required."] })
        {
            Status = 400,
        };

        ProblemDetailsEnricher.Enrich(CreateContext(problem));

        problem.Extensions[ProblemDetailsEnricher.CodeKey].ShouldBe(ProblemCodes.ValidationFailed);
        problem.Type.ShouldBe(ProblemCodes.TypeFor(ProblemCodes.ValidationFailed));
    }

    [Fact]
    public void Enrich_NoStatusOnProblem_UsesTheResponseStatus()
    {
        var context = CreateContext(new ProblemDetails());
        context.HttpContext.Response.StatusCode = 503;

        ProblemDetailsEnricher.Enrich(context);

        context.ProblemDetails.Status.ShouldBe(503);
        context.ProblemDetails.Extensions[ProblemDetailsEnricher.CodeKey].ShouldBe(ProblemCodes.ServiceUnavailable);
    }

    [Fact]
    public void Enrich_NoCorrelationId_OmitsTheMember()
    {
        var context = CreateContext(new ProblemDetails { Status = 500 });

        ProblemDetailsEnricher.Enrich(context);

        context.ProblemDetails.Extensions.ContainsKey(ProblemDetailsEnricher.CorrelationIdKey).ShouldBeFalse();
    }

    [Fact]
    public void Enrich_WithCurrentActivity_UsesTheActivityId()
    {
        using var activity = new Activity("request").Start();
        var context = CreateContext(new ProblemDetails { Status = 500 });

        ProblemDetailsEnricher.Enrich(context);

        context.ProblemDetails.Extensions[ProblemDetailsEnricher.TraceIdKey].ShouldBe(activity.Id);
    }

    private static ProblemDetailsContext CreateContext(ProblemDetails problem) =>
        new() { HttpContext = new DefaultHttpContext(), ProblemDetails = problem };
}
