namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Database settings. Connection strings are bound from <c>ConnectionStrings:Platform</c> (the application role) and
/// <c>ConnectionStrings:PlatformMigrations</c> (the schema owner, used only to apply migrations; D-030).
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string ConnectionStringName = "Platform";
    public const string MigrationsConnectionStringName = "PlatformMigrations";

    /// <summary>Npgsql connection string of the application role. Required; validated when the host starts.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Npgsql connection string of the schema owner, for applying migrations on startup. Optional: without it,
    /// migrations use <see cref="ConnectionString"/>, which works only when that role owns the schema.
    /// </summary>
    public string? MigrationsConnectionString { get; set; }

    /// <summary>
    /// Applies EF Core migrations when the API starts. Intended for Development and Docker Compose only;
    /// production applies the idempotent script instead (D-023, <c>properties/scripts/migrations-script.ps1</c>).
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }

    /// <summary>
    /// Refuses to start unless every connection string asks for an encrypted connection (spec S7, D-063). Turn it off
    /// only when the database is reached over a trusted private network, such as one Docker network on one host.
    /// </summary>
    public bool RequireTls { get; set; } = true;

    /// <summary>The connection string that migrations run with.</summary>
    public string EffectiveMigrationsConnectionString =>
        string.IsNullOrWhiteSpace(MigrationsConnectionString) ? ConnectionString : MigrationsConnectionString;
}
