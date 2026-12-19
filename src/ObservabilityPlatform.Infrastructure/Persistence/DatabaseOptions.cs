namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>Database settings. The connection string is bound from <c>ConnectionStrings:Platform</c>.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string ConnectionStringName = "Platform";

    /// <summary>Npgsql connection string. Required; validated when the host starts.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Applies EF Core migrations when the API starts. Intended for Development and Docker Compose only;
    /// production applies an idempotent script or migration bundle instead (D-023).
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
