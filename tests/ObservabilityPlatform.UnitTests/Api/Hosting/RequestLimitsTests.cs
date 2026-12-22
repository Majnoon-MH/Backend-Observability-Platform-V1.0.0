using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.UnitTests.Api.Hosting;

/// <summary>Request body limits (spec S6, D-044): 64 KiB by default, more where an endpoint declares it.</summary>
public sealed class RequestLimitsTests
{
    private static readonly RequestLimitSettings Settings = new();

    [Fact]
    public void TheDefaults_AreValid()
    {
        Settings.MaxBodyBytes.ShouldBe(65_536);
        Settings.MaxIngestionBodyBytes.ShouldBe(5_242_880);
        Settings.Timeout.ShouldBe(TimeSpan.FromSeconds(30));
        new RequestLimitSettingsValidator().Validate(null, Settings).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1_024, 104_857_600, 0)]
    [InlineData(1_023, 5_242_880, 1)]
    [InlineData(65_536, 104_857_601, 1)]
    [InlineData(0, -1, 2)]
    public void TheLimits_MustBeBetween1KiBAnd100MiB(long maxBody, long maxIngestion, int failures)
    {
        var result = new RequestLimitSettingsValidator().Validate(
            null, new RequestLimitSettings { MaxBodyBytes = maxBody, MaxIngestionBodyBytes = maxIngestion });

        (result.Failures?.Count() ?? 0).ShouldBe(failures);
        if (failures > 0)
        {
            result.Failures!.ShouldAllBe(failure => failure.StartsWith("RequestLimits:", StringComparison.Ordinal)
                && failure.EndsWith("must be between 1024 and 104857600 bytes.", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("00:00:01", true)]
    [InlineData("00:10:00", true)]
    [InlineData("00:00:00.999", false)]
    [InlineData("00:10:00.001", false)]
    [InlineData("-00:00:01", false)]
    public void TheTimeout_MustBeBetween1SecondAnd10Minutes(string timeout, bool valid)
    {
        var settings = new RequestLimitSettings { Timeout = TimeSpan.Parse(timeout, CultureInfo.InvariantCulture) };

        var result = new RequestLimitSettingsValidator().Validate(null, settings);

        (result.Failures ?? []).ShouldBe(valid ? [] : ["RequestLimits:Timeout must be between 00:00:01 and 00:10:00."]);
    }

    [Fact]
    public void TheValidator_RequiresSettings()
    {
        Should.Throw<ArgumentNullException>(() => new RequestLimitSettingsValidator().Validate(null, null!));
    }

    [Fact]
    public void TheLimit_IsTheEndpointsOwn_OrTheDefault()
    {
        var context = new DefaultHttpContext();

        RequestBodyLimitMiddleware.LimitFor(context, Settings).ShouldBe(65_536);
        context.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "plain"));
        RequestBodyLimitMiddleware.LimitFor(context, Settings).ShouldBe(65_536);
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new RequestBodyLimit(2_048)), "declared"));
        RequestBodyLimitMiddleware.LimitFor(context, Settings).ShouldBe(2_048);

        Should.Throw<ArgumentNullException>(() => RequestBodyLimitMiddleware.LimitFor(null!, Settings));
        Should.Throw<ArgumentNullException>(() => RequestBodyLimitMiddleware.LimitFor(context, null!));
    }

    [Fact]
    public async Task ADeclaredLengthAboveTheLimit_IsRefusedWith413_BeforeAnythingElseRuns()
    {
        var context = Context(contentLength: 65_537);
        var called = false;

        await Middleware(_ => { called = true; return Task.CompletedTask; }).InvokeAsync(context);

        called.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        var problem = await ReadProblemAsync(context);
        problem.GetProperty("title").GetString().ShouldBe("Request body too large");
        problem.GetProperty("detail").GetString().ShouldBe("The request body must not be larger than 65536 bytes.");
        problem.GetProperty("code").GetString().ShouldBe(ProblemCodes.PayloadTooLarge);
    }

    [Fact]
    public async Task OtherwiseTheLimitIsGivenToTheServer_AndTheRequestContinues()
    {
        var feature = new BodySizeFeature(isReadOnly: false);
        var context = Context(contentLength: 65_536, feature);
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new RequestBodyLimit(5_242_880)), "ingest"));
        context.Request.ContentLength = 100_000;
        var called = false;

        await Middleware(_ => { called = true; return Task.CompletedTask; }).InvokeAsync(context);

        called.ShouldBeTrue();
        feature.MaxRequestBodySize.ShouldBe(5_242_880);
    }

    [Fact]
    public async Task AServerThatAlreadyStartedReading_OrHasNoLimitFeature_IsLeftAlone()
    {
        var readOnly = new BodySizeFeature(isReadOnly: true);
        var calls = 0;
        var middleware = Middleware(_ => { calls++; return Task.CompletedTask; });

        await middleware.InvokeAsync(Context(contentLength: null, readOnly));
        await middleware.InvokeAsync(Context(contentLength: 10));

        calls.ShouldBe(2);
        readOnly.MaxRequestBodySize.ShouldBe(BodySizeFeature.ServerDefault);
    }

    [Fact]
    public async Task WritingTheRefusal_RequiresAContext()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => RequestBodyLimitMiddleware.WriteTooLargeAsync(null!, 1));
    }

    private static RequestBodyLimitMiddleware Middleware(RequestDelegate next) => new(next, Options.Create(Settings));

    private static DefaultHttpContext Context(long? contentLength, IHttpMaxRequestBodySizeFeature? feature = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddOptions().AddProblemDetails().BuildServiceProvider(),
        };
        context.Request.ContentLength = contentLength;
        context.Response.Body = new MemoryStream();
        if (feature is not null)
        {
            context.Features.Set(feature);
        }

        return context;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        return document.RootElement.Clone();
    }

    private sealed class BodySizeFeature(bool isReadOnly) : IHttpMaxRequestBodySizeFeature
    {
        public const long ServerDefault = 30_000_000;

        public bool IsReadOnly { get; } = isReadOnly;

        public long? MaxRequestBodySize { get; set; } = ServerDefault;
    }
}
