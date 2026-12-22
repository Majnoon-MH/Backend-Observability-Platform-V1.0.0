using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Errors;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Api.RateLimiting;

/// <summary>Bound from the <c>RateLimits</c> section (ARCHITECTURE section 9.5, D-045, D-063).</summary>
public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimits";

    /// <summary>Per source (API key's source): 20 requests per second on average, bursts of up to 40.</summary>
    public TokenBucketSettings Ingestion { get; set; } = new() { TokenLimit = 40, TokensPerPeriod = 20, ReplenishmentPeriod = TimeSpan.FromSeconds(1) };

    /// <summary>Per signed-in person, over every endpoint for people: 10 requests per second on average, bursts of up to 40.</summary>
    public TokenBucketSettings People { get; set; } = new() { TokenLimit = 40, TokensPerPeriod = 10, ReplenishmentPeriod = TimeSpan.FromSeconds(1) };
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
        Check(nameof(RateLimitSettings.Ingestion), options.Ingestion, failures);
        Check(nameof(RateLimitSettings.People), options.People, failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string name, TokenBucketSettings? bucket, List<string> failures)
    {
        var section = $"{RateLimitSettings.SectionName}:{name}";
        if (bucket is null)
        {
            failures.Add($"{section} is required.");
            return;
        }

        if (bucket.TokenLimit < 1)
        {
            failures.Add($"{section}:{nameof(TokenBucketSettings.TokenLimit)} must be at least 1.");
        }

        if (bucket.TokensPerPeriod < 1)
        {
            failures.Add($"{section}:{nameof(TokenBucketSettings.TokensPerPeriod)} must be at least 1.");
        }

        if (bucket.ReplenishmentPeriod <= TimeSpan.Zero || bucket.ReplenishmentPeriod > MaxReplenishmentPeriod)
        {
            failures.Add($"{section}:{nameof(TokenBucketSettings.ReplenishmentPeriod)} must be more than 00:00:00 and at most 1.00:00:00.");
        }
    }
}

/// <summary>
/// Rate limiting (spec S6, D-045, D-063). Each source has its own token bucket for ingestion, keyed by the source of the
/// authenticated API key, and each signed-in person has one for every endpoint for people (<see cref="EndpointAccess"/>
/// adds it with the access policy, so no endpoint can forget it). Limits apply after authorization, so refused requests
/// (<c>401</c>, <c>403</c>) take no token. A limited request gets <c>429</c> with <c>Retry-After</c> and is recorded as
/// an aggregated <c>security.rate_limited</c> security event.
/// </summary>
internal static class RateLimitingSetup
{
    public const string IngestionPolicy = "ingestion-per-source";
    public const string PeoplePolicy = "people-per-user";

    public static IServiceCollection AddPlatformRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitSettings>()
            .Bind(configuration.GetSection(RateLimitSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitSettings>, RateLimitSettingsValidator>();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitSettings>>((options, settings) =>
        {
            var (ingestion, people) = (settings.Value.Ingestion, settings.Value.People);
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejectedAsync;
            options.AddPolicy(IngestionPolicy, context => PerSource(context, ingestion));
            options.AddPolicy(PeoplePolicy, context => PerPerson(context, people));
        });
        return services;
    }

    /// <summary>One bucket per source. A request without a source (refused by authorization anyway) isn't limited here.</summary>
    public static RateLimitPartition<string> PerSource(HttpContext context, TokenBucketSettings bucket)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bucket);
        return BucketFor(context.User.FindFirstValue(PlatformClaimTypes.SourceId), bucket);
    }

    /// <summary>One bucket per signed-in person, whatever their token or address. Without a person there is nothing to limit.</summary>
    public static RateLimitPartition<string> PerPerson(HttpContext context, TokenBucketSettings bucket)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bucket);
        return BucketFor(PersonBehind(context)?.Id.ToString(), bucket);
    }

    /// <summary>Whole seconds, at least 1: <c>Retry-After</c> takes an integer.</summary>
    public static int RetryAfterSeconds(RateLimitLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 1;
    }

    /// <summary>Who was limited: the signed-in person, or the source of the API key.</summary>
    public static AuditActor ActorFor(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (PersonBehind(context) is { } person)
        {
            return AuditActor.ForUser(person.Reference);
        }

        var sourceId = context.User.FindFirstValue(PlatformClaimTypes.SourceId);
        if (!Guid.TryParse(sourceId, out var id))
        {
            return AuditActor.Anonymous;
        }

        var name = context.User.FindFirstValue(PlatformClaimTypes.SourceName);
        return AuditActor.ForSource(id, string.IsNullOrWhiteSpace(name) ? sourceId! : name);
    }

    private static SignedInUser? PersonBehind(HttpContext context) => context.RequestServices?.GetService<CurrentUser>()?.User;

    private static RateLimitPartition<string> BucketFor(string? key, TokenBucketSettings bucket) =>
        key is null
            ? RateLimitPartition.GetNoLimiter(string.Empty)
            : RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = bucket.TokenLimit,
                TokensPerPeriod = bucket.TokensPerPeriod,
                ReplenishmentPeriod = bucket.ReplenishmentPeriod,
                QueueLimit = 0,
                AutoReplenishment = true,
            });

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var seconds = RetryAfterSeconds(context.Lease);
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        var actor = ActorFor(http);
        http.RequestServices.GetRequiredService<SecurityEventRecorder>()
            .RateLimited(actor, PlatformAuthorizationResultHandler.DescribeEndpoint(http));

        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{(actor.Type == ActorType.User ? "You" : "This source")} sent too many requests. Retry after {seconds} {(seconds == 1 ? "second" : "seconds")}."),
                Extensions = { ["code"] = ProblemCodes.RateLimited },
            },
        });
    }
}
