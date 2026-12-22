using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Testing.Api;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>
/// The API plus test-only paths: some fail on purpose, to exercise the real error pipeline; one is protected by the
/// API-key policy and shows what the scheme says about the caller; one declares no policy, to prove deny-by-default.
/// </summary>
public sealed class FunctionalApiFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    : PlatformApiFactory(connectionString, settings)
{
    public const string TestPathPrefix = "/_test";
    public const string ThrowPath = "/_test/throw";
    public const string BadRequestPath = "/_test/bad-request";
    public const string TooLargePath = "/_test/too-large";
    public const string SourceIdentityPath = "/_test/source-identity";
    public const string UndeclaredPolicyPath = "/_test/undeclared-policy";

    /// <summary>The in-memory server has no connections: this request header says which address one comes from.</summary>
    public const string RemoteAddressHeader = "X-Test-Remote-Address";

    /// <summary>Put into every failure; it must never reach a response.</summary>
    public const string SecretInException = "canary-7f3a Password=hunter2";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestPathsStartupFilter>());
    }

    private sealed class TestPathsStartupFilter : IStartupFilter
    {
        // Added after the application's pipeline: unmatched requests fall through to these, inside the application's
        // exception handler, correlation, security-header and status-code middleware. The endpoints get their own
        // routing and authorization, with the application's policies.
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[RemoteAddressHeader], out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return continuation(context);
            });
            next(app);
            app.Map(ThrowPath, branch => branch.Run(_ => throw new InvalidOperationException(SecretInException)));
            app.Map(BadRequestPath, branch => branch.Run(_ => throw new BadHttpRequestException(SecretInException, StatusCodes.Status400BadRequest)));
            app.Map(TooLargePath, branch => branch.Run(_ => throw new BadHttpRequestException(SecretInException, StatusCodes.Status413PayloadTooLarge)));
            app.UseRouting();
            app.UseAuthorization();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGet(SourceIdentityPath, (ClaimsPrincipal caller) => TypedResults.Ok(new SourceIdentity(
                        caller.FindFirstValue(PlatformClaimTypes.SourceId),
                        caller.FindFirstValue(PlatformClaimTypes.SourceName),
                        caller.FindFirstValue(PlatformClaimTypes.ApiKeyId),
                        caller.Identity?.AuthenticationType)))
                    .RequireSourceApiKey()
                    .ExcludeFromDescription();
                endpoints.MapGet(UndeclaredPolicyPath, () => "This endpoint declares no access policy.").ExcludeFromDescription();
            });
        };
    }
}

/// <summary>What the API-key scheme says about the caller.</summary>
public sealed record SourceIdentity(string? SourceId, string? SourceName, string? ApiKeyId, string? AuthenticationType);
