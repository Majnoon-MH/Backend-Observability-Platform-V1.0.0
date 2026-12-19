namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// The PostgreSQL roles the platform works with (D-030). Migrations run as the schema owner; the API runs as a member
/// of <see cref="Application"/>, which the migrations grant only what the API needs (ARCHITECTURE section 6).
/// </summary>
public static class DatabaseRoles
{
    /// <summary>
    /// The application role. It must exist before the first migration runs: create it once per server, as
    /// <c>NOLOGIN</c> with separate login roles granted to it, or as the API's login role itself.
    /// </summary>
    public const string Application = "observability_app";
}
