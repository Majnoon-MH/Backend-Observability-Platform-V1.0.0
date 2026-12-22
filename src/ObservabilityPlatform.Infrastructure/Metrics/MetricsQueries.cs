using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using Npgsql;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Metrics;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Metrics;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Metrics;

/// <summary>
/// The summary metrics (spec F6, D-018, D-067, ARCHITECTURE 7.6). The whole hours of a period come from hourly counts
/// that database triggers keep exact, the rest from the events themselves, so a month of ten million events reads
/// thousands of rows instead of all of them. Everything runs in one read-only REPEATABLE READ transaction, so the
/// numbers describe the same snapshot. Results are kept in <see cref="HybridCache"/> for
/// <see cref="MetricsOptions.CacheSeconds"/>, keyed by the exact period, the person's scope and the chosen sources, so
/// people with different scopes never share a result.
/// </summary>
internal sealed class MetricsQueries(PlatformDbContext dbContext, HybridCache cache, TimeProvider timeProvider, IOptions<MetricsOptions> options)
    : IMetricsQueries
{
    /// <summary>The events outside the whole hours: less than an hour at each end, or all of a period without a whole hour.</summary>
    private const string EdgesSql = """
        WITH edges AS (
            SELECT severity, endpoint, duration_ms FROM events WHERE occurred_at >= @from AND occurred_at < @first_hour{0}
            UNION ALL
            SELECT severity, endpoint, duration_ms FROM events WHERE occurred_at >= @end_hour AND occurred_at < @to{0})

        """;

    internal const string SeveritySql = EdgesSql + """
        SELECT severity, sum(event_count)::bigint
        FROM (
            SELECT severity, event_count FROM event_hourly_counts WHERE hour >= @first_hour AND hour < @end_hour{0}
            UNION ALL
            SELECT severity, 1 FROM edges) AS counts
        GROUP BY severity
        """;

    // Error and Critical only; ties go to the endpoint that sorts first byte by byte, so the order is the same everywhere.
    internal const string TopEndpointsSql = EdgesSql + """
        SELECT endpoint, sum(event_count)::bigint AS errors
        FROM (
            SELECT endpoint, event_count
            FROM event_hourly_counts
            WHERE hour >= @first_hour AND hour < @end_hour{0} AND severity >= 2 AND endpoint <> ''
            UNION ALL
            SELECT endpoint, 1 FROM edges WHERE severity >= 2 AND endpoint IS NOT NULL) AS counts
        GROUP BY endpoint
        ORDER BY errors DESC, endpoint COLLATE "C"
        LIMIT 10
        """;

    internal const string DurationRangesSql = EdgesSql + """
        SELECT (event_duration_bounds())[bucket], coalesce((event_duration_bounds())[bucket + 1], 'Infinity'), sum(event_count)::bigint
        FROM (
            SELECT bucket, event_count FROM event_hourly_durations WHERE hour >= @first_hour AND hour < @end_hour{0}
            UNION ALL
            SELECT width_bucket(duration_ms, event_duration_bounds()), 1 FROM edges WHERE duration_ms IS NOT NULL) AS counts
        GROUP BY bucket
        ORDER BY bucket
        """;

    // The exact durations around the percentile, within the one or two ranges that hold it (a few percent of the
    // events). duration_sort is duration_ms when there is one (D-050), and its index has every column used here.
    internal const string PercentileSql = """
        SELECT duration_sort
        FROM events
        WHERE occurred_at >= @from AND occurred_at < @to{0} AND duration_sort >= @lowest AND duration_sort < @below
        ORDER BY duration_sort
        OFFSET @skip LIMIT @take
        """;

    public async Task<MetricsSummary> SummaryAsync(MetricsCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(scope);
        var key = CacheKey(criteria, scope);
        var entryOptions = new HybridCacheEntryOptions
        {
            Expiration = TimeSpan.FromSeconds(options.Value.CacheSeconds),
            LocalCacheExpiration = TimeSpan.FromSeconds(options.Value.CacheSeconds),
        };

        if (criteria.Refresh)
        {
            var fresh = await ComputeAsync(criteria, scope, cancellationToken);
            await cache.SetAsync(key, fresh, entryOptions, cancellationToken: cancellationToken);
            return fresh;
        }

        var computed = false;
        var summary = await cache.GetOrCreateAsync(
            key,
            async token =>
            {
                computed = true;
                return await ComputeAsync(criteria, scope, token);
            },
            entryOptions,
            cancellationToken: cancellationToken);
        return computed ? summary : summary with { FromCache = true };
    }

    /// <summary>The exact period, then a hash of the scope and of the chosen sources (sorted), never just "the user".</summary>
    internal static string CacheKey(MetricsCriteria criteria, SourceScope scope) => string.Create(
        CultureInfo.InvariantCulture,
        $"metrics-summary:v1:{criteria.Period.From.UtcTicks}:{criteria.Period.To.UtcTicks}:{HashOf(scope.AllSources ? null : scope.SourceIds)}:{HashOf(criteria.SourceIds.Count == 0 ? null : criteria.SourceIds)}");

    private static string HashOf(IEnumerable<Guid>? sourceIds) =>
        sourceIds is null
            ? "all"
            : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(',', sourceIds.Order()))))[..32];

    /// <summary>
    /// The whole hours (UTC) inside a period: from <c>First</c> up to <c>End</c>. Without any, both are the end of the
    /// period, so the events before <c>First</c> are the whole period and nothing follows <c>End</c>.
    /// </summary>
    internal static (DateTimeOffset First, DateTimeOffset End) WholeHours(Period period)
    {
        var first = new DateTimeOffset((period.From.UtcTicks + TimeSpan.TicksPerHour - 1) / TimeSpan.TicksPerHour * TimeSpan.TicksPerHour, TimeSpan.Zero);
        var end = new DateTimeOffset(period.To.UtcTicks / TimeSpan.TicksPerHour * TimeSpan.TicksPerHour, TimeSpan.Zero);
        return first < end ? (first, end) : (period.To, period.To);
    }

    private async Task<MetricsSummary> ComputeAsync(MetricsCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        var period = new Period(criteria.Period.From, criteria.Period.To);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using var batch = new NpgsqlBatch(
            (NpgsqlConnection)dbContext.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction());
        batch.BatchCommands.Add(new NpgsqlBatchCommand("SET TRANSACTION READ ONLY"));
        batch.BatchCommands.Add(Command(SeveritySql, period, criteria, scope));
        batch.BatchCommands.Add(Command(TopEndpointsSql, period, criteria, scope));
        batch.BatchCommands.Add(Command(DurationRangesSql, period, criteria, scope));

        var bySeverity = Severities.All.ToDictionary(severity => severity.ToString(), _ => 0L, StringComparer.Ordinal);
        var topEndpoints = new List<FailingEndpoint>();
        var durations = new List<DurationRange>();
        await using (var reader = await batch.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                bySeverity[((Severity)reader.GetInt16(0)).ToString()] = reader.GetInt64(1);
            }

            await reader.NextResultAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                topEndpoints.Add(new FailingEndpoint(reader.GetString(0), reader.GetInt64(1)));
            }

            await reader.NextResultAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                durations.Add(new DurationRange(reader.GetDouble(0), reader.GetDouble(1), reader.GetInt64(2)));
            }
        }

        double? p95 = null;
        if (durations.Count > 0)
        {
            var position = PercentilePosition.Locate(durations, 0.95);
            batch.BatchCommands.Clear();
            var command = Command(PercentileSql, period, criteria, scope);
            command.Parameters.Add(new NpgsqlParameter<double>("lowest", position.From));
            command.Parameters.Add(new NpgsqlParameter<double>("below", position.Below));
            command.Parameters.Add(new NpgsqlParameter<long>("skip", position.Skip));
            command.Parameters.Add(new NpgsqlParameter<int>("take", position.Take));
            batch.BatchCommands.Add(command);
            var around = new List<double>(position.Take);
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                around.Add(reader.GetDouble(0));
            }

            p95 = position.Interpolate(around);
        }

        await transaction.CommitAsync(cancellationToken);
        return new MetricsSummary(
            period, timeProvider.GetUtcNow(), FromCache: false, bySeverity, topEndpoints, new RequestDuration(p95, durations.Sum(range => range.Count)));
    }

    /// <summary>The statement with the period, limited to the person's scope and the chosen sources.</summary>
    private static NpgsqlBatchCommand Command(string sql, Period period, MetricsCriteria criteria, SourceScope scope)
    {
        var sources = new StringBuilder();
        var command = new NpgsqlBatchCommand();
        if (!scope.AllSources)
        {
            sources.Append(" AND source_id = ANY(@scope)");
            command.Parameters.Add(new NpgsqlParameter<Guid[]>("scope", [.. scope.SourceIds]));
        }

        if (criteria.SourceIds.Count > 0)
        {
            sources.Append(" AND source_id = ANY(@sources)");
            command.Parameters.Add(new NpgsqlParameter<Guid[]>("sources", [.. criteria.SourceIds]));
        }

        var (firstHour, endHour) = WholeHours(period);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("from", period.From));
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("to", period.To));
        if (sql.Contains("@first_hour", StringComparison.Ordinal))
        {
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("first_hour", firstHour));
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("end_hour", endHour));
        }

        command.CommandText = string.Format(CultureInfo.InvariantCulture, sql, sources);
        return command;
    }
}
