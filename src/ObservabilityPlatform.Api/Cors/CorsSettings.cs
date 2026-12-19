namespace ObservabilityPlatform.Api.Cors;

/// <summary>
/// Browser origins allowed to call the API (for the front-end, P1). Empty means no cross-origin access.
/// Bound from the <c>Cors</c> configuration section.
/// </summary>
public sealed class CorsSettings
{
    public const string SectionName = "Cors";

    /// <summary>Exact origins such as <c>http://localhost:5173</c>: scheme, host and optional port only.</summary>
    public IList<string> AllowedOrigins { get; } = new List<string>();
}
