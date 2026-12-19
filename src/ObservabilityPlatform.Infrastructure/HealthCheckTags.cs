namespace ObservabilityPlatform.Infrastructure;

/// <summary>Tags that decide which health endpoint runs a check (ARCHITECTURE section 10).</summary>
public static class HealthCheckTags
{
    /// <summary>Checks that must pass before the API can serve traffic (<c>/health/ready</c>).</summary>
    public const string Ready = "ready";
}
