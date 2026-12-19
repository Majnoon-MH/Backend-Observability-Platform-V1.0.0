using Microsoft.EntityFrameworkCore;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// The platform's EF Core context. Entity configurations (IEntityTypeConfiguration) in this assembly
/// are applied automatically; the first ones arrive in Step 2.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlatformDbContext).Assembly);
    }
}
