using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Contracts.Errors;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Api.RateLimiting;

/// <summary>Bound from the <c>RateLimits</c> section (ARCHITECTURE section 9.5, D-045).</summary>
public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimits";

    /// <summary>Per source (API key's source): 20 requests per second on average, bursts of up to 40.</summary>
    public TokenBucketSettings Ingestion { get; set; } = new() { TokenLimit = 40, TokensPerPeriod = 20, ReplenishmentPeriod = TimeSpan.FromSeconds(1) };
}

/// <summary>A token bucket: each request takes a token; <see cref="TokensPerPeriod"/> come back every period, up to <see cref="TokenLimit"/>.</summary>
public sealed class TokenBucketSettings
{
    public int TokenLimit { get; set; }

    public int TokensPerPeriod { get; set; }

    public TimeSpan ReplenishmentPeriod { get; set; }
}

public sealed class RateLimitSettingsValidator : IValidateOptions<RateLimitSettings>
{
    public static readonly TimeSpan MaxReplenishmentPeriod = TimeSpan.FromDays(1);

    public ValidateOptionsResult Validate(string? name, RateLimitSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        var bucket = options.Ingestion;
        const string Prefix = RateLimitSettings.SectionName + ":" + nameof(RateLimitSettings.Ingestion) + ":";
        if (bucket is null)
        {
            failures.Add($"{Prefix.TrimEnd(':')} is required.");
            return ValidateOptionsResult.Fail(failures);
        }

        if (bucket.TokenLimit < 1)
        {
            failures.Add($"{Prefix}{nameof(TokenBucketSettings.TokenLimit)} must be at least 1.");
        }

        if (bucket.TokensPerPeriod < 1)
        {
            failures.Add($"{Prefix}{nameof(TokenBucketSettings.TokensPerPeriod)} must be at least 1.");
        }

        if (bucket.ReplenishmentPeriod <= TimeSpan.Zero || bucket.ReplenishmentPeriod > MaxReplenishmentPeriod)
        {
            failures.Add($"{Prefix}{nameof(TokenBucketSettings.ReplenishmentPeriod)} must be more than 00:00:00 and at most 1.00:00:00.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>
/// Rate limiting (spec S6, D-045). The ingestion policy gives each source its own token bucket, keyed by the source of
/// the authenticated API key; it runs after authentication, so unauthenticated requests are refused with <c>401</c>
/// before they take a token. A refusal answers <c>429</c> with <c>Retry-After</c> and is recorded as an aggregated
/// <c>security.rate_limited</c> security event.
/// </summary>
internal static class RateLimitingSetup
{
    public const string IngestionPolicy = "ingestion-per-source";

    public static IServiceCollection AddPlatformRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitSettings>()
            .Bind(configuration.GetSection(RateLimitSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitSettings>, RateLimitSettingsValidator>();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitSettings>>((options, settings) =>
        {
            var ingestion = settings.Value.Ingestion;
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejectedAsync;
            options.AddPolicy(IngestionPolicy, context => PerSource(context, ingestion));
        });
        return services;
    }

    /// <summary>One bucket per source. A request without a source (refused by authorization anyway) isn't limited here.</summary>
    public static RateLimitPartition<string> PerSource(HttpContext context, TokenBucketSettings bucket)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bucket);
        var sourceId = context.User.FindFirstValue(PlatformClaimTypes.SourceId);
        return sourceId is null
            ? RateLimitPartition.GetNoLimiter(string.Empty)
            : RateLimitPartition.GetTokenBucketLimiter(sourceId, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = bucket.TokenLimit,
                TokensPerPeriod = bucket.TokensPerPeriod,
                ReplenishmentPeriod = bucket.ReplenishmentPeriod,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    /// <summary>Whole seconds, at least 1: <c>Retry-After</c> takes an integer.</summary>
    public static int RetryAfterSeconds(RateLimitLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 1;
    }

    /// <summary>The source of the API key; anonymous for a principal without one (another policy's limiter).</summary>
    public static AuditActor ActorFor(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var sourceId = user.FindFirstValue(PlatformClaimTypes.SourceId);
        if (!Guid.TryParse(sourceId, out var id))
        {
            return AuditActor.Anonymous;
        }

        var name = user.FindFirstValue(PlatformClaimTypes.SourceName);
        return AuditActor.ForSource(id, string.IsNullOrWhiteSpace(name) ? sourceId! : name);
    }

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var seconds = RetryAfterSeconds(context.Lease);
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        http.RequestServices.GetRequiredService<SecurityEventRecorder>()
            .RateLimited(ActorFor(http.User), PlatformAuthorizationResultHandler.DescribeEndpoint(http));

        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"This source sent too many requests. Retry after {seconds} {(seconds == 1 ? "second" : "seconds")}."),
                Extensions = { ["code"] = ProblemCodes.RateLimited },
            },
        });
    }
}
