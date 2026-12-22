using ObservabilityPlatform.Api.ErrorHandling;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.UnitTests.Api.ErrorHandling;

public sealed class ProblemCodeMapTests
{
    [Theory]
    [InlineData(400, ProblemCodes.BadRequest)]
    [InlineData(401, ProblemCodes.Unauthorized)]
    [InlineData(403, ProblemCodes.Forbidden)]
    [InlineData(404, ProblemCodes.NotFound)]
    [InlineData(405, ProblemCodes.MethodNotAllowed)]
    [InlineData(409, ProblemCodes.Conflict)]
    [InlineData(413, ProblemCodes.PayloadTooLarge)]
    [InlineData(415, ProblemCodes.UnsupportedMediaType)]
    [InlineData(422, ProblemCodes.BadRequest)]
    [InlineData(429, ProblemCodes.RateLimited)]
    [InlineData(500, ProblemCodes.InternalError)]
    [InlineData(502, ProblemCodes.InternalError)]
    [InlineData(503, ProblemCodes.ServiceUnavailable)]
    [InlineData(504, ProblemCodes.Timeout)]
    [InlineData(505, ProblemCodes.InternalError)]
    public void ForStatus_ReturnsTheDefaultCode(int status, string expectedCode) =>
        ProblemCodeMap.ForStatus(status).ShouldBe(expectedCode);
}
