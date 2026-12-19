using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// The platform's EF Core context (ARCHITECTURE section 6). Entity configurations in this assembly are applied
/// automatically, and <see cref="SnakeCaseNamingConvention"/> names every column, key and index.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public DbSet<Source> Sources => Set<Source>();

    public DbSet<SourceApiKey> SourceApiKeys => Set<SourceApiKey>();

    public DbSet<Event> Events => Set<Event>();

    public DbSet<Incident> Incidents => Set<Incident>();

    public DbSet<IncidentStatusChange> IncidentStatusChanges => Set<IncidentStatusChange>();

    public DbSet<PlatformUser> PlatformUsers => Set<PlatformUser>();

    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Conventions.Add(_ => new SnakeCaseNamingConvention());
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlatformDbContext).Assembly);
    }
}
