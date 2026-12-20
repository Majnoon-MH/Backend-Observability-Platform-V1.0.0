namespace ObservabilityPlatform.Infrastructure.Metrics;

/// <summary>Settings of the summary metrics (section <c>Metrics</c>, D-018).</summary>
public sealed class MetricsOptions
{
    public const string SectionName = "Metrics";
    public const int MaxCacheSeconds = 3_600;

    /// <summary>How long a computed summary is reused for the same period and scope. 1 to 3,600 seconds; default 30.</summary>
    public int CacheSeconds { get; set; } = 30;

    public bool IsValid => CacheSeconds is >= 1 and <= MaxCacheSeconds;
}
