namespace ObservabilityPlatform.Api.OpenApi;

/// <summary>Bound from the <c>OpenApi</c> section. Off by default; on in Development (D-007).</summary>
public sealed class OpenApiSettings
{
    public const string SectionName = "OpenApi";

    /// <summary>Serves <c>/openapi/v1.json</c> and the interactive reference at <c>/scalar</c>.</summary>
    public bool Enabled { get; set; }
}
