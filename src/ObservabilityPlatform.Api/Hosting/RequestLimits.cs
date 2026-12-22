using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>Bound from the <c>RequestLimits</c> section (ARCHITECTURE section 9.5, D-044).</summary>
public sealed class RequestLimitSettings
{
    public const string SectionName = "RequestLimits";
    public const long MinimumBodyBytes = 1_024;
    public const long MaximumBodyBytes = 100 * 1_024 * 1_024;
    public static readonly TimeSpan MinimumTimeout = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaximumTimeout = TimeSpan.FromMinutes(10);

    /// <summary>The largest request body, for every endpoint that doesn't declare its own limit.</summary>
    public long MaxBodyBytes { get; set; } = 64 * 1_024;

    /// <summary>The largest request body for <c>POST /api/v1/ingest/events</c>.</summary>
    public long MaxIngestionBodyBytes { get; set; } = 5 * 1_024 * 1_024;

    /// <summary>How long a request may take before it is cancelled, database work included, and answered with <c>504</c>.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class RequestLimitSettingsValidator : IValidateOptions<RequestLimitSettings>
{
    public ValidateOptionsResult Validate(string? name, RequestLimitSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        Check(nameof(RequestLimitSettings.MaxBodyBytes), options.MaxBodyBytes, failures);
        Check(nameof(RequestLimitSettings.MaxIngestionBodyBytes), options.MaxIngestionBodyBytes, failures);
        if (options.Timeout < RequestLimitSettings.MinimumTimeout || options.Timeout > RequestLimitSettings.MaximumTimeout)
        {
            failures.Add($"{RequestLimitSettings.SectionName}:{nameof(RequestLimitSettings.Timeout)} must be between " +
                         $"{RequestLimitSettings.MinimumTimeout} and {RequestLimitSettings.MaximumTimeout}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string setting, long value, List<string> failures)
    {
        if (value is < RequestLimitSettings.MinimumBodyBytes or > RequestLimitSettings.MaximumBodyBytes)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{RequestLimitSettings.SectionName}:{setting} must be between {RequestLimitSettings.MinimumBodyBytes} and {RequestLimitSettings.MaximumBodyBytes} bytes."));
        }
    }
}

internal static class RequestLimitsSetup
{
    public static IServiceCollection AddPlatformRequestLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RequestLimitSettings>()
            .Bind(configuration.GetSection(RequestLimitSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RequestLimitSettings>, RequestLimitSettingsValidator>();

        services.AddRequestTimeouts();
        services.AddOptions<RequestTimeoutOptions>().Configure<IOptions<RequestLimitSettings>>((options, limits) =>
            options.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = limits.Value.Timeout,
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                WriteTimeoutResponse = WriteTimeoutAsync,
            });
        return services;
    }

    /// <summary>The answer to a request that took too long; also used when the database gives up first.</summary>
    public static ProblemDetails TimedOut() => new()
    {
        Status = StatusCodes.Status504GatewayTimeout,
        Title = "The request took too long",
        Detail = "The request was cancelled because it took too long. Try again, or ask for less, such as a shorter period.",
        Extensions = { ["code"] = ProblemCodes.Timeout },
    };

    private static Task WriteTimeoutAsync(HttpContext context) =>
        context.RequestServices.GetRequiredService<IProblemDetailsService>()
            .WriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = TimedOut() }).AsTask();
}

/// <summary>Endpoint metadata: the largest request body this endpoint accepts, instead of the default.</summary>
public sealed record RequestBodyLimit(long MaxBytes);

/// <summary>
/// Applies the matched endpoint's body limit (or the default) to every request (D-044). A declared
/// <c>Content-Length</c> above it is refused with <c>413</c> before authentication or any reading; on Kestrel the limit
/// also applies while the body is read, so a chunked body can't exceed it either. Hosts without that feature (the
/// in-process test server) rely on the endpoints that read bodies themselves, which check the limit as they read.
/// </summary>
internal sealed class RequestBodyLimitMiddleware(RequestDelegate next, IOptions<RequestLimitSettings> settings)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var limit = LimitFor(context, settings.Value);
        if (context.Request.ContentLength > limit)
        {
            await WriteTooLargeAsync(context, limit);
            return;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = limit;
        }

        await next(context);
    }

    public static long LimitFor(HttpContext context, RequestLimitSettings settings)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(settings);
        return context.GetEndpoint()?.Metadata.GetMetadata<RequestBodyLimit>()?.MaxBytes ?? settings.MaxBodyBytes;
    }

    public static async Task WriteTooLargeAsync(HttpContext context, long limit)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = TooLarge(limit),
        });
    }

    public static ProblemDetails TooLarge(long limit) => new()
    {
        Status = StatusCodes.Status413PayloadTooLarge,
        Title = "Request body too large",
        Detail = string.Create(CultureInfo.InvariantCulture, $"The request body must not be larger than {limit} bytes."),
        Extensions = { ["code"] = ProblemCodes.PayloadTooLarge },
    };
}
