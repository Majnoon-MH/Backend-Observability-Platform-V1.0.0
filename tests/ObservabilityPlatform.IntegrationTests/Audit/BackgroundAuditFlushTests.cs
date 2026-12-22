using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using ObservabilityPlatform.Application.Identity.SourceKeys;
using ObservabilityPlatform.Application.Security;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Infrastructure;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.IntegrationTests.Audit;

/// <summary>
/// The background writer of security events and API-key last uses, wired as the API wires it
/// (<c>AddPlatformInfrastructure</c>), against PostgreSQL: finished minutes become one audit row per group, a failed
/// write keeps everything for the next run, and the hosted service runs on its timer and once more when stopping.
/// </summary>
public sealed class BackgroundAuditFlushTests(PostgresServerFixture server)
{
    [Fact]
    public async Task AFlush_WritesFinishedMinutesAsOneRowPerGroup_AndTheLastKeyUses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var key = await SeedKeyAsync(database);
        var collectors = new Collectors();
        await using var services = Services(database.ApplicationConnectionString, collectors);
        var flusher = services.GetRequiredService<BackgroundAuditFlusher>();

        collectors.Events.Record(Refused("192.0.2.1", "corr-1"));
        collectors.Clock.Advance(TimeSpan.FromSeconds(30));
        collectors.Events.Record(Refused("192.0.2.1", "corr-2"));
        collectors.Events.Record(Refused("192.0.2.2", "corr-3"));
        collectors.KeyUses.Record(key, collectors.Clock.GetUtcNow());
        collectors.Clock.Advance(TimeSpan.FromMinutes(1));
        collectors.Events.Record(Refused("192.0.2.3", "corr-4"));

        await flusher.FlushAsync(includeCurrentMinute: false, cancellationToken);

        var finished = await AuditRowsAsync(database);
        finished.Select(row => (row.ClientIp!.ToString(), row.OccurrenceCount)).ShouldBe(
            [("192.0.2.1", 2), ("192.0.2.2", 1)], ignoreOrder: true);
        var grouped = finished.Single(row => row.OccurrenceCount == 2);
        grouped.OccurredAt.ShouldBe(TestData.Now);
        grouped.CorrelationId.ShouldBe("corr-1");
        grouped.Outcome.ShouldBe(AuditOutcome.Failure);
        grouped.Note.ShouldBe("expired token");
        (await LastUseAsync(database, key)).ShouldBe(TestData.Now.AddSeconds(30));

        await flusher.FlushAsync(includeCurrentMinute: true, cancellationToken);
        await flusher.FlushAsync(includeCurrentMinute: true, cancellationToken);

        (await AuditRowsAsync(database)).Select(row => row.CorrelationId).ShouldBe(["corr-1", "corr-3", "corr-4"], ignoreOrder: true);
    }

    [Fact]
    public async Task AFailedFlush_KeepsEverythingInMemory_ForTheNextFlush()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var key = await SeedKeyAsync(database);
        var collectors = new Collectors();
        await using var broken = Services(MissingDatabase(database), collectors);
        await using var working = Services(database.ApplicationConnectionString, collectors);

        collectors.Events.Record(Refused("192.0.2.1", "corr-1"));
        (await Record.ExceptionAsync(() => broken.GetRequiredService<BackgroundAuditFlusher>().FlushAsync(true, cancellationToken)))
            .ShouldNotBeNull();
        collectors.Events.Record(Refused("192.0.2.1", "corr-2"));
        collectors.KeyUses.Record(key, TestData.Now.AddSeconds(5));
        (await Record.ExceptionAsync(() => broken.GetRequiredService<BackgroundAuditFlusher>().FlushAsync(true, cancellationToken)))
            .ShouldNotBeNull();

        await working.GetRequiredService<BackgroundAuditFlusher>().FlushAsync(includeCurrentMinute: true, cancellationToken);

        var row = (await AuditRowsAsync(database)).ShouldHaveSingleItem();
        row.OccurrenceCount.ShouldBe(2);
        row.CorrelationId.ShouldBe("corr-1");
        (await LastUseAsync(database, key)).ShouldBe(TestData.Now.AddSeconds(5));
    }

    [Fact]
    public async Task TheHostedService_FlushesOnItsTimer_AndEverythingWhenStopping()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var collectors = new Collectors();
        await using var services = Services(database.ApplicationConnectionString, collectors);
        var service = HostedService(services);
        await service.StartAsync(cancellationToken);

        collectors.Events.Record(Refused("192.0.2.1", "corr-1"));

        // The service starts its timer on a background thread: move the clock until a run has written the finished minute.
        await EventuallyAsync(async () =>
        {
            collectors.Clock.Advance(BackgroundAuditFlushService.Interval);
            return (await AuditRowsAsync(database)).Count == 1;
        });
        collectors.Events.Record(Refused("192.0.2.2", "corr-2"));
        await service.StopAsync(cancellationToken);

        (await AuditRowsAsync(database)).Select(row => row.CorrelationId).ShouldBe(["corr-1", "corr-2"], ignoreOrder: true);
    }

    [Fact]
    public async Task AFailedRun_IsLogged_AndTheServiceKeepsRunning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var collectors = new Collectors();
        using var logs = new CapturedLogs();
        await using var services = Services(MissingDatabase(database), collectors, logs);
        var service = HostedService(services);
        await service.StartAsync(cancellationToken);
        collectors.Events.Record(Refused("192.0.2.1", "corr-1"));

        await EventuallyAsync(() =>
        {
            collectors.Clock.Advance(BackgroundAuditFlushService.Interval);
            return Task.FromResult(FailedRuns(logs) >= 2);
        });
        await service.StopAsync(cancellationToken);

        FailedRuns(logs).ShouldBeGreaterThanOrEqualTo(3);
        logs.Lines.ShouldAllBe(line => !line.Contains("corr-1", StringComparison.Ordinal));
        collectors.Events.TakeCompleted(includeCurrentMinute: true).ShouldHaveSingleItem().Draft.CorrelationId.ShouldBe("corr-1");
    }

    private static int FailedRuns(CapturedLogs logs) =>
        logs.Lines.Count(line => line.StartsWith("Warning ", StringComparison.Ordinal) && line.Contains("[111]", StringComparison.Ordinal));

    private static BackgroundAuditFlushService HostedService(IServiceProvider services) =>
        services.GetServices<IHostedService>().OfType<BackgroundAuditFlushService>().Single();

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The background service did not get there within 10 seconds.");
    }

    private static SecurityEvent Refused(string clientIp, string correlationId) => new()
    {
        Action = AuditActions.AuthenticationFailed,
        Actor = AuditActor.Anonymous,
        Note = "expired token",
        ClientIp = IPAddress.Parse(clientIp),
        CorrelationId = correlationId,
    };

    private static async Task<Guid> SeedKeyAsync(TestDatabase database)
    {
        var source = TestData.Source(Seed.Unique("Orders"));
        var key = TestData.AddKey(source, "flush001");
        await Seed.SaveAsync(database, source, TestContext.Current.CancellationToken);
        return key.Id;
    }

    private static string MissingDatabase(TestDatabase database) =>
        new NpgsqlConnectionStringBuilder(database.ApplicationConnectionString) { Database = $"missing_{Guid.NewGuid():N}" }.ConnectionString;

    private static async Task<List<AuditEntry>> AuditRowsAsync(TestDatabase database)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.AuditLog.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<DateTimeOffset?> LastUseAsync(TestDatabase database, Guid keyId)
    {
        await using var context = database.CreateApplicationDbContext();
        return await context.SourceApiKeys.Where(key => key.Id == keyId).Select(key => key.LastUsedAt).SingleAsync(TestContext.Current.CancellationToken);
    }

    private static ServiceProvider Services(string connectionString, Collectors collectors, CapturedLogs? logs = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["ConnectionStrings:Platform"] = connectionString, ["Database:RequireTls"] = "false" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            if (logs is not null)
            {
                builder.AddProvider(logs);
            }
        });
        services.AddSingleton<TimeProvider>(collectors.Clock);
        services.AddSingleton(collectors.Events);
        services.AddSingleton(collectors.KeyUses);
        services.AddPlatformInfrastructure(configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>The singletons the API registers for the flusher, on a fake clock.</summary>
    private sealed class Collectors
    {
        public Collectors() => Events = new SecurityEventAggregator(Clock);

        public FakeTimeProvider Clock { get; } = new(TestData.Now);

        public SecurityEventAggregator Events { get; }

        public ApiKeyUsageTracker KeyUses { get; } = new();
    }
}
