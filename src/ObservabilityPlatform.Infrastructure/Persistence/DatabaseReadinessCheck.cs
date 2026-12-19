using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Readiness (<c>/health/ready</c>): the database answers and its schema is current. A database that is unreachable
/// makes the query throw, which the health check service reports as Unhealthy; a pending migration, including an
/// empty database, is Unhealthy too, so traffic never reaches an API whose schema is missing.
/// </summary>
internal sealed class DatabaseReadinessCheck(PlatformDbContext dbContext) : IHealthCheck
{
    public const string Name = "database";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
        return pending.Any()
            ? HealthCheckResult.Unhealthy("The database schema is not up to date.")
            : HealthCheckResult.Healthy();
    }
}
