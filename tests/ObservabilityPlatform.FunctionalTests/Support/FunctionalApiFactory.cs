using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Testing.Api;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>The API plus test-only paths that fail on purpose, to exercise the real error pipeline.</summary>
public sealed class FunctionalApiFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    : PlatformApiFactory(connectionString, settings)
{
    public const string ThrowPath = "/_test/throw";
    public const string BadRequestPath = "/_test/bad-request";
    public const string TooLargePath = "/_test/too-large";

    /// <summary>Put into every failure; it must never reach a response.</summary>
    public const string SecretInException = "canary-7f3a Password=hunter2";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, FaultPathsStartupFilter>());
    }

    private sealed class FaultPathsStartupFilter : IStartupFilter
    {
        // Added after the application's pipeline: unmatched requests fall through to these, inside the
        // application's exception handler, correlation and security-header middleware.
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(ThrowPath, branch => branch.Run(_ => throw new InvalidOperationException(SecretInException)));
            app.Map(BadRequestPath, branch => branch.Run(_ => throw new BadHttpRequestException(SecretInException, StatusCodes.Status400BadRequest)));
            app.Map(TooLargePath, branch => branch.Run(_ => throw new BadHttpRequestException(SecretInException, StatusCodes.Status413PayloadTooLarge)));
        };
    }
}
