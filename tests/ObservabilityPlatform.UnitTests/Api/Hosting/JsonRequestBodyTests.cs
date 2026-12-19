using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.UnitTests.Api.Hosting;

/// <summary>Reading a JSON body for ingestion (D-042, D-044): media type, size while reading, malformed JSON, depth.</summary>
public sealed class JsonRequestBodyTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("APPLICATION/JSON")]
    [InlineData("application/vnd.batch+json")]
    public async Task AJsonBody_IsParsed(string contentType)
    {
        var (document, problem) = await JsonRequestBody.ReadAsync(Request("""{ "events": [1, 2] }""", contentType), 1_024, Cancel);

        problem.ShouldBeNull();
        using (document)
        {
            document.ShouldNotBeNull().RootElement.GetProperty("events").GetArrayLength().ShouldBe(2);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    public async Task AnotherMediaType_IsRefusedWith415(string? contentType)
    {
        var (document, problem) = await JsonRequestBody.ReadAsync(Request("{}", contentType), 1_024, Cancel);

        document.ShouldBeNull();
        var details = Problem(problem, StatusCodes.Status415UnsupportedMediaType, ProblemCodes.UnsupportedMediaType);
        details.Detail.ShouldBe("Send the body as JSON, with the content type application/json.");
    }

    [Fact]
    public async Task ADeclaredLengthAboveTheLimit_IsRefusedWithoutReading()
    {
        var request = Request("{}");
        request.ContentLength = 1_025;
        request.Body = new FailingStream(new InvalidOperationException("must not be read"));

        var (_, problem) = await JsonRequestBody.ReadAsync(request, 1_024, Cancel);

        Problem(problem, StatusCodes.Status413PayloadTooLarge, ProblemCodes.PayloadTooLarge)
            .Detail.ShouldBe("The request body must not be larger than 1024 bytes.");
    }

    [Fact]
    public async Task ABodyWithoutALength_IsRefusedAsSoonAsItPassesTheLimit()
    {
        var json = "[" + string.Join(",", Enumerable.Repeat("12345678", 10_000)) + "]";

        var (document, problem) = await JsonRequestBody.ReadAsync(Request(json, declareLength: false), 50_000, Cancel);

        document.ShouldBeNull();
        Problem(problem, StatusCodes.Status413PayloadTooLarge, ProblemCodes.PayloadTooLarge);
    }

    [Fact]
    public async Task ABodyOfExactlyTheLimit_IsRead()
    {
        var json = "\"" + new string('a', 1_022) + "\"";

        var (document, problem) = await JsonRequestBody.ReadAsync(Request(json, declareLength: false), 1_024, Cancel);

        problem.ShouldBeNull();
        document.ShouldNotBeNull().Dispose();
    }

    [Fact]
    public async Task TheServersOwnLimit_IsReportedLikeOurs()
    {
        var request = Request("{}", declareLength: false);
        request.Body = new FailingStream(new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));

        var (_, problem) = await JsonRequestBody.ReadAsync(request, 1_024, Cancel);

        Problem(problem, StatusCodes.Status413PayloadTooLarge, ProblemCodes.PayloadTooLarge);
    }

    [Fact]
    public async Task OtherReadFailures_AreNotHidden()
    {
        var request = Request("{}", declareLength: false);
        request.Body = new FailingStream(new BadHttpRequestException("Unexpected end of request content.", StatusCodes.Status400BadRequest));

        await Should.ThrowAsync<BadHttpRequestException>(() => JsonRequestBody.ReadAsync(request, 1_024, Cancel));
    }

    [Theory]
    [InlineData("", "line 1, position 0")]
    [InlineData("{ \"events\": [ }", "line 1, position 14")]
    [InlineData("{\n  \"events\": tru\n}", "line 2, position 15")]
    public async Task MalformedJson_IsRefusedWith400_AndThePosition(string json, string position)
    {
        var (_, problem) = await JsonRequestBody.ReadAsync(Request(json), 1_024, Cancel);

        var details = Problem(problem, StatusCodes.Status400BadRequest, ProblemCodes.BadRequest);
        details.Title.ShouldBe("Malformed JSON");
        details.Detail.ShouldBe($"The body is not valid JSON, or is nested more than 16 levels deep ({position}).");
    }

    [Fact]
    public async Task NestingDeeperThan16Levels_IsRefused()
    {
        var sixteen = new string('[', 16) + new string(']', 16);
        var seventeen = new string('[', 17) + new string(']', 17);

        var (allowed, _) = await JsonRequestBody.ReadAsync(Request(sixteen), 1_024, Cancel);
        var (_, refused) = await JsonRequestBody.ReadAsync(Request(seventeen), 1_024, Cancel);

        allowed.ShouldNotBeNull().Dispose();
        Problem(refused, StatusCodes.Status400BadRequest, ProblemCodes.BadRequest);
    }

    [Fact]
    public async Task ARequestIsRequired()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => JsonRequestBody.ReadAsync(null!, 1_024, Cancel));
    }

    private static HttpRequest Request(string body, string? contentType = "application/json", bool declareLength = true)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var context = new DefaultHttpContext();
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = declareLength ? bytes.Length : null;
        return context.Request;
    }

    private static Microsoft.AspNetCore.Mvc.ProblemDetails Problem(IResult? result, int status, string code)
    {
        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(status);
        problem.ProblemDetails.Extensions["code"].ShouldBe(code);
        return problem.ProblemDetails;
    }

    /// <summary>A body whose reads fail, like Kestrel's when its own limit is passed.</summary>
    private sealed class FailingStream(Exception failure) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw failure;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(failure);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
