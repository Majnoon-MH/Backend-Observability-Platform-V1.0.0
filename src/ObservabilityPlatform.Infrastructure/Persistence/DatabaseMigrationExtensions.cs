using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ObservabilityPlatform.Infrastructure.Persistence;

public static partial class DatabaseMigrationExtensions
{
    /// <summary>
    /// Applies pending EF Core migrations when <see cref="DatabaseOptions.ApplyMigrationsOnStartup"/> is set.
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

        await using var scope = services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseMigrationExtensions));
        LogApplyingMigrations(logger);

        var context = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await context.Database.MigrateAsync(cancellationToken);
        return true;
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Applying database migrations on startup.")]
    private static partial void LogApplyingMigrations(ILogger logger);
}
