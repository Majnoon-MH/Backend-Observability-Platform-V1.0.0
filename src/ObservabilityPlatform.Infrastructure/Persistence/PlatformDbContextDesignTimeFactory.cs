using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef</c> create the context without starting the API. <c>migrations add</c> never connects,
/// so a placeholder connection string is enough; set <see cref="ConnectionVariable"/> for commands that do.
/// </summary>
public sealed class PlatformDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public const string ConnectionVariable = "OBSERVABILITY_DESIGN_TIME_CONNECTION";
    internal const string PlaceholderConnection = "Host=localhost;Database=observability_design_time";

    public PlatformDbContext CreateDbContext(string[] args) =>
        Create(Environment.GetEnvironmentVariable(ConnectionVariable));

    internal static PlatformDbContext Create(string? connectionString)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(string.IsNullOrWhiteSpace(connectionString) ? PlaceholderConnection : connectionString)
            .Options;
        return new PlatformDbContext(options);
    }
}
