using ObservabilityPlatform.FunctionalTests.Support;

namespace ObservabilityPlatform.FunctionalTests.ErrorHandling;

/// <summary>Every error leaves the API in the same ProblemDetails format and never leaks internals (D-025, S4).</summary>
public sealed class ErrorResponseTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task UnknownRoute_Returns404Problem()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/api/v1/does-not-exist", TestContext.Current.CancellationToken);

        var problem = await response.ShouldBeProblemAsync(404, "not-found");
        problem.GetProperty("title").GetString().ShouldBe("Not Found");
    }

    [Fact]
    public async Task UnhandledException_Returns500WithoutLeakingDetails()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(FunctionalApiFactory.ThrowPath, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(500, "internal-error");
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("canary-7f3a");
        body.ShouldNotContain("hunter2");
        body.ShouldNotContain(nameof(InvalidOperationException));
        body.ShouldNotContain("   at ");
    }

    [Theory]
    [InlineData(FunctionalApiFactory.BadRequestPath, 400, "bad-request")]
    [InlineData(FunctionalApiFactory.TooLargePath, 413, "payload-too-large")]
    public async Task MalformedRequest_KeepsItsStatusWithoutLeakingDetails(string path, int status, string code)
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        await response.ShouldBeProblemAsync(status, code);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("canary-7f3a");
    }
}
