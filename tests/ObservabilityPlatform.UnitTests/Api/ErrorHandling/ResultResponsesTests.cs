using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.UnitTests.Api.ErrorHandling;

public sealed class ResultResponsesTests
{
    [Fact]
    public void ASuccess_UsesTheSuccessResponse()
    {
        var response = Result.Success(42).ToHttp(value => TypedResults.Ok(value));

        response.ShouldBeOfType<Ok<int>>().Value.ShouldBe(42);
        Should.Throw<ArgumentNullException>(() => ((Result<int>)null!).ToHttp(value => TypedResults.Ok(value)));
        Should.Throw<ArgumentNullException>(() => Result.Success(1).ToHttp(null!));
    }

    [Fact]
    public void AValidationFailure_ListsTheMessagesPerField()
    {
        var error = DomainError.Validation(
        [
            DomainError.Validation("The name is required.", "name"),
            DomainError.Validation("Too long.", "description"),
            DomainError.Validation("Also wrong.", "name"),
            DomainError.Validation("Something general."),
        ]);

        var problem = ResultResponses.Problem(error).ShouldBeOfType<ValidationProblem>().ProblemDetails;

        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
        problem.Detail.ShouldBe(DomainError.SeveralInvalidValuesMessage);
        problem.Errors["name"].ShouldBe(["The name is required.", "Also wrong."]);
        problem.Errors["description"].ShouldBe(["Too long."]);
        problem.Errors.Count.ShouldBe(2);
        problem.Extensions["code"].ShouldBe("validation-failed");
    }

    [Fact]
    public void ASingleValidationFailure_IsAlsoTheDetail()
    {
        var problem = ResultResponses.Problem(DomainError.Validation("The page must be 1 or more.", "page"))
            .ShouldBeOfType<ValidationProblem>().ProblemDetails;

        problem.Detail.ShouldBe("The page must be 1 or more.");
        problem.Errors["page"].ShouldBe(["The page must be 1 or more."]);
    }

    [Theory]
    [InlineData(DomainErrorCodes.NotFound, 404)]
    [InlineData(DomainErrorCodes.Conflict, 409)]
    [InlineData(DomainErrorCodes.ConcurrencyConflict, 409)]
    [InlineData(DomainErrorCodes.InvalidStatusTransition, 409)]
    public void OtherFailures_MapToTheirStatus_WithTheirCodeAndMessage(string code, int status)
    {
        var problem = ResultResponses.Problem(new DomainError(code, "What happened.")).ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(status);
        problem.ProblemDetails.Detail.ShouldBe("What happened.");
        problem.ProblemDetails.Extensions["code"].ShouldBe(code);
    }

    [Fact]
    public void AnUnknownCode_IsAProgrammingError()
    {
        Should.Throw<InvalidOperationException>(() => ResultResponses.Problem(new DomainError("made-up", "x")));
        Should.Throw<ArgumentNullException>(() => ResultResponses.Problem(null!));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    [InlineData("Disabled", SourceStatus.Disabled)]
    [InlineData(" revoked ", SourceStatus.Revoked)]
    [InlineData("ACTIVE", SourceStatus.Active)]
    public void QueryEnums_AreParsedByNameIgnoringCase(string? value, SourceStatus? expected)
    {
        ResultResponses.TryParseQueryEnum<SourceStatus>(value, "status", out var parsed, out var problem).ShouldBeTrue();

        parsed.ShouldBe(expected);
        problem.ShouldBeNull();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("Active,Disabled")]
    [InlineData("Paused")]
    public void QueryEnums_RefuseNumbersCombinationsAndUnknownNames(string value)
    {
        ResultResponses.TryParseQueryEnum<SourceStatus>(value, "status", out var parsed, out var problem).ShouldBeFalse();

        parsed.ShouldBeNull();
        var errors = problem.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors;
        errors["status"].ShouldBe(["The status must be one of: Active, Disabled, Revoked."]);
    }
}
