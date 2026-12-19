using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Security;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Audit;

/// <summary>
/// Writes what the in-memory collectors gathered: aggregated security events (one audit row per minute and group) and
/// API-key last-use times. Each write uses its own scope and transaction; on failure the data goes back to the
/// collector and the next flush tries again.
/// </summary>
public sealed partial class BackgroundAuditFlusher(
    IServiceScopeFactory scopeFactory,
    SecurityEventAggregator securityEvents,
    ApiKeyUsageTracker keyUsage,
    ILogger<BackgroundAuditFlusher> logger)
{
    /// <summary>Flushes finished minutes, or everything when <paramref name="includeCurrentMinute"/> is true (shutdown, tests).</summary>
    public async Task FlushAsync(bool includeCurrentMinute, CancellationToken cancellationToken)
    {
        await FlushKeyUsageAsync(cancellationToken);
        await FlushSecurityEventsAsync(includeCurrentMinute, cancellationToken);
    }

    private async Task FlushKeyUsageAsync(CancellationToken cancellationToken)
    {
        var pending = keyUsage.TakePending();
        if (pending.Count == 0)
        {
            return;
        }

        var written = false;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IApiKeyUsageWriter>().WriteAsync(pending, cancellationToken);
            keyUsage.MarkWritten(pending);
            written = true;
        }
        finally
        {
            if (!written)
            {
                keyUsage.Restore(pending);
            }
        }
    }

    private async Task FlushSecurityEventsAsync(bool includeCurrentMinute, CancellationToken cancellationToken)
    {
        var pending = securityEvents.TakeCompleted(includeCurrentMinute);
        if (pending.Count == 0)
        {
            return;
        }

        var written = false;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            dbContext.AuditLog.AddRange(pending.Select(entry => AuditEntry.Record(Guid.CreateVersion7(), entry.OccurredAt, entry.Draft)));
            await dbContext.SaveChangesAsync(cancellationToken);
            written = true;
            var occurrences = pending.Sum(entry => entry.Draft.OccurrenceCount);
            LogSecurityEventsWritten(logger, pending.Count, occurrences);
        }
        finally
        {
            if (!written)
            {
                securityEvents.Restore(pending);
            }
        }
    }

    [LoggerMessage(EventId = 110, Level = LogLevel.Debug, Message = "Wrote {Rows} security audit rows covering {Occurrences} refused requests.")]
    private static partial void LogSecurityEventsWritten(ILogger logger, int rows, int occurrences);
}

/// <summary>Runs <see cref="BackgroundAuditFlusher"/> every <see cref="Interval"/>, and once more for everything when the host stops.</summary>
internal sealed partial class BackgroundAuditFlushService(
    BackgroundAuditFlusher flusher,
    TimeProvider timeProvider,
    ILogger<BackgroundAuditFlushService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await FlushSafelyAsync(includeCurrentMinute: true, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await FlushSafelyAsync(includeCurrentMinute: false, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping; StopAsync writes what is left.
        }
    }

    private async Task FlushSafelyAsync(bool includeCurrentMinute, CancellationToken cancellationToken)
    {
        try
        {
            await flusher.FlushAsync(includeCurrentMinute, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The data stays in memory and the next run tries again; a failed run must not stop the loop.
            LogFlushFailed(logger, exception);
        }
    }

    [LoggerMessage(EventId = 111, Level = LogLevel.Warning, Message = "Writing security audit rows or key usage failed; retrying on the next run.")]
    private static partial void LogFlushFailed(ILogger logger, Exception exception);
}
