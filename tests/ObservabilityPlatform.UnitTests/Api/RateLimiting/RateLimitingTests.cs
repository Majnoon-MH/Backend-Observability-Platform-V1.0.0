using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using ObservabilityPlatform.Api.RateLimiting;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.UnitTests.Api.RateLimiting;

/// <summary>The token buckets per source and per person (spec S6, D-045, D-063). <c>PeopleRateLimitTests</c> covers people end to end.</summary>
public sealed class RateLimitingTests
{
    [Fact]
    public void TheDefaults_AreValid()
    {
        var settings = new RateLimitSettings();

        settings.Ingestion.TokenLimit.ShouldBe(40);
        settings.Ingestion.TokensPerPeriod.ShouldBe(20);
        settings.Ingestion.ReplenishmentPeriod.ShouldBe(TimeSpan.FromSeconds(1));
        settings.People.TokenLimit.ShouldBe(40);
        settings.People.TokensPerPeriod.ShouldBe(10);
        settings.People.ReplenishmentPeriod.ShouldBe(TimeSpan.FromSeconds(1));
        new RateLimitSettingsValidator().Validate(null, settings).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void EveryBrokenSetting_IsReported()
    {
        var settings = new RateLimitSettings
        {
            Ingestion = new TokenBucketSettings { ReplenishmentPeriod = TimeSpan.FromDays(2) },
            People = new TokenBucketSettings { TokenLimit = 1, TokensPerPeriod = 0, ReplenishmentPeriod = TimeSpan.FromDays(1) },
        };

        var result = new RateLimitSettingsValidator().Validate(null, settings);

        result.Failures.ShouldBe(
        [
            "RateLimits:Ingestion:TokenLimit must be at least 1.",
            "RateLimits:Ingestion:TokensPerPeriod must be at least 1.",
            "RateLimits:Ingestion:ReplenishmentPeriod must be more than 00:00:00 and at most 1.00:00:00.",
            "RateLimits:People:TokensPerPeriod must be at least 1.",
        ]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TheReplenishmentPeriod_MustBePositive(int seconds)
    {
        var settings = new RateLimitSettings
        {
            Ingestion = new TokenBucketSettings { TokenLimit = 1, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromSeconds(seconds) },
        };

        new RateLimitSettingsValidator().Validate(null, settings).Failures.ShouldHaveSingleItem();
    }

    [Fact]
    public void BothBuckets_AreRequired()
    {
        var result = new RateLimitSettingsValidator().Validate(null, new RateLimitSettings { Ingestion = null!, People = null! });

        result.Failures.ShouldBe(["RateLimits:Ingestion is required.", "RateLimits:People is required."]);
        Should.Throw<ArgumentNullException>(() => new RateLimitSettingsValidator().Validate(null, null!));
    }

    [Fact]
    public void EachSource_HasItsOwnBucket()
    {
        var bucket = new TokenBucketSettings { TokenLimit = 2, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromSeconds(10) };

        var first = RateLimitingSetup.PerSource(SourceRequest("0193f4a0-0000-7000-8000-00000000000a"), bucket);
        var second = RateLimitingSetup.PerSource(SourceRequest("0193f4a0-0000-7000-8000-00000000000b"), bucket);

        first.PartitionKey.ShouldBe("0193f4a0-0000-7000-8000-00000000000a");
        second.PartitionKey.ShouldBe("0193f4a0-0000-7000-8000-00000000000b");
        using var limiter = first.Factory(first.PartitionKey);
        using (var lease = limiter.AttemptAcquire())
        {
            lease.IsAcquired.ShouldBeTrue();
        }

        using (var lease = limiter.AttemptAcquire())
        {
            lease.IsAcquired.ShouldBeTrue();
        }

        using var refused = limiter.AttemptAcquire();
        refused.IsAcquired.ShouldBeFalse();
        RateLimitingSetup.RetryAfterSeconds(refused).ShouldBe(10);
    }

    [Fact]
    public void ARequestWithoutASourceOrPerson_IsNotLimitedHere()
    {
        var bucket = new TokenBucketSettings { TokenLimit = 1, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromHours(1) };

        IsNotLimited(RateLimitingSetup.PerSource(new DefaultHttpContext(), bucket));
        IsNotLimited(RateLimitingSetup.PerPerson(new DefaultHttpContext(), bucket));
    }

    private static void IsNotLimited(RateLimitPartition<string> partition)
    {
        partition.PartitionKey.ShouldBeEmpty();
        using var limiter = partition.Factory(partition.PartitionKey);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var lease = limiter.AttemptAcquire();
            lease.IsAcquired.ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(0.0, 1)]
    [InlineData(0.2, 1)]
    [InlineData(1.0, 1)]
    [InlineData(2.1, 3)]
    [InlineData(59.0, 59)]
    public void RetryAfter_IsWholeSeconds_AtLeastOne(double? seconds, int expected)
    {
        using var lease = new RefusedLease(seconds is null ? null : TimeSpan.FromSeconds(seconds.Value));

        RateLimitingSetup.RetryAfterSeconds(lease).ShouldBe(expected);
    }

    [Fact]
    public void ARefusal_IsRecordedForTheKeysSource()
    {
        var sourceId = Guid.Parse("0193f4a0-0000-7000-8000-00000000000c");
        static DefaultHttpContext User(params Claim[] claims) => new() { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "ApiKey")) };

        RateLimitingSetup.ActorFor(User(new Claim(PlatformClaimTypes.SourceId, sourceId.ToString()), new Claim(PlatformClaimTypes.SourceName, "Orders API")))
            .ShouldBe(AuditActor.ForSource(sourceId, "Orders API"));
        RateLimitingSetup.ActorFor(User(new Claim(PlatformClaimTypes.SourceId, sourceId.ToString())))
            .ShouldBe(AuditActor.ForSource(sourceId, sourceId.ToString()));
        RateLimitingSetup.ActorFor(User(new Claim(PlatformClaimTypes.SourceId, "not-a-guid"))).ShouldBe(AuditActor.Anonymous);
        RateLimitingSetup.ActorFor(new DefaultHttpContext()).ShouldBe(AuditActor.Anonymous);
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.ActorFor(null!));
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        var bucket = new RateLimitSettings().Ingestion;
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.PerSource(null!, bucket));
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.PerSource(new DefaultHttpContext(), null!));
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.PerPerson(null!, bucket));
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.PerPerson(new DefaultHttpContext(), null!));
        Should.Throw<ArgumentNullException>(() => RateLimitingSetup.RetryAfterSeconds(null!));
    }

    private static DefaultHttpContext SourceRequest(string sourceId) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(PlatformClaimTypes.SourceId, sourceId)], "ApiKey")),
    };

    private sealed class RefusedLease(TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (retryAfter is { } value && metadataName == MetadataName.RetryAfter.Name)
            {
                metadata = value;
                return true;
            }

            metadata = null;
            return false;
        }
    }
}
