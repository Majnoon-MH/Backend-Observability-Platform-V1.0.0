using Microsoft.EntityFrameworkCore;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>One place that configures the context, for dependency injection, migrations, tests and <c>dotnet ef</c>.</summary>
public static class PlatformDbContextFactory
{
    public static void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        builder.UseNpgsql(connectionString);
    }

    /// <summary>A context outside dependency injection; the caller disposes it.</summary>
    public static PlatformDbContext Create(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<PlatformDbContext>();
        Configure(builder, connectionString);
        return new PlatformDbContext(builder.Options);
    }
}
