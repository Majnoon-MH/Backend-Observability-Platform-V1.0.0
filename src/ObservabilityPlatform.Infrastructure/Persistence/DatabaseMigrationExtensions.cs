using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ObservabilityPlatform.Infrastructure.Persistence;

public static partial class DatabaseMigrationExtensions
{
    /// <summary>
    /// Applies pending EF Core migrations when <see cref="DatabaseOptions.ApplyMigrationsOnStartup"/> is set, with the
    /// schema owner's connection (<see cref="DatabaseOptions.EffectiveMigrationsConnectionString"/>).
    /// Returns <c>true</c> when migrations were applied (or were already current), <c>false</c> when skipped.
    /// </summary>
    public static async Task<bool> ApplyDatabaseMigrationsIfEnabledAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (!options.ApplyMigrationsOnStartup)
        {
            return false;
        }

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseMigrationExtensions));
        LogApplyingMigrations(logger);

        // The schema owner's connection is used once and not pooled, so no owner session stays open after startup.
        var connectionString = new NpgsqlConnectionStringBuilder(options.EffectiveMigrationsConnectionString) { Pooling = false }
            .ConnectionString;
        await using var context = PlatformDbContextFactory.Create(connectionString);
        await context.Database.MigrateAsync(cancellationToken);
        return true;
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Applying database migrations on startup.")]
    private static partial void LogApplyingMigrations(ILogger logger);
}
