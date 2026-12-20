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
/// The summary metrics (spec F6, D-018, ARCHITECTURE 7.6): three aggregates over the same filter, sent as one batch in
/// one read-only REPEATABLE READ transaction, so they describe the same snapshot. Results are kept in
/// <see cref="HybridCache"/> for <see cref="MetricsOptions.CacheSeconds"/>, keyed by the exact period, the person's
/// scope and the chosen sources, so people with different scopes never share a result.
/// </summary>
internal sealed class MetricsQueries(PlatformDbContext dbContext, HybridCache cache, TimeProvider timeProvider, IOptions<MetricsOptions> options)
    : IMetricsQueries
{
    internal const string SeveritySql = "SELECT severity, count(*) FROM events WHERE {0} GROUP BY severity";

    // Error and Critical only; ties go to the endpoint that sorts first byte by byte, so the order is the same everywhere.
    internal const string TopEndpointsSql = """
        SELECT endpoint, count(*) AS errors
        FROM events
        WHERE {0} AND severity >= 2 AND endpoint IS NOT NULL
        GROUP BY endpoint
        ORDER BY errors DESC, endpoint COLLATE "C"
        LIMIT 10
        """;

    // duration_sort is duration_ms when there is one and -1 otherwise (D-050), so "duration_sort >= 0" selects exactly the
    // events with a duration and the percentile can be read from the duration index alone, without the table (D-058).
    internal const string DurationSql =
        "SELECT percentile_cont(0.95) WITHIN GROUP (ORDER BY duration_sort), count(*) FROM events WHERE {0} AND duration_sort >= 0";

    // Enough memory to sort a month of durations without spilling to disk; only for this transaction.
    internal const string WorkMemSql = "SET LOCAL work_mem = '64MB'";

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

    private async Task<MetricsSummary> ComputeAsync(MetricsCriteria criteria, SourceScope scope, CancellationToken cancellationToken)
    {
        var filter = new StringBuilder("occurred_at >= @from AND occurred_at < @to");
        if (!scope.AllSources)
        {
            filter.Append(" AND source_id = ANY(@scope)");
        }

        if (criteria.SourceIds.Count > 0)
        {
            filter.Append(" AND source_id = ANY(@sources)");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        await using var batch = new NpgsqlBatch(connection, (NpgsqlTransaction)transaction.GetDbTransaction());
        batch.BatchCommands.Add(new NpgsqlBatchCommand("SET TRANSACTION READ ONLY"));
        batch.BatchCommands.Add(new NpgsqlBatchCommand(WorkMemSql));
        foreach (var sql in new[] { SeveritySql, TopEndpointsSql, DurationSql })
        {
            var command = new NpgsqlBatchCommand(string.Format(CultureInfo.InvariantCulture, sql, filter));
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("from", criteria.Period.From));
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("to", criteria.Period.To));
            if (!scope.AllSources)
            {
                command.Parameters.Add(new NpgsqlParameter<Guid[]>("scope", [.. scope.SourceIds]));
            }

            if (criteria.SourceIds.Count > 0)
            {
                command.Parameters.Add(new NpgsqlParameter<Guid[]>("sources", [.. criteria.SourceIds]));
            }

            batch.BatchCommands.Add(command);
        }

        var bySeverity = Severities.All.ToDictionary(severity => severity.ToString(), _ => 0L, StringComparer.Ordinal);
        var topEndpoints = new List<FailingEndpoint>();
        RequestDuration duration;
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
            await reader.ReadAsync(cancellationToken);
            duration = new RequestDuration(await reader.IsDBNullAsync(0, cancellationToken) ? null : reader.GetDouble(0), reader.GetInt64(1));
        }

        await transaction.CommitAsync(cancellationToken);
        return new MetricsSummary(
            new Period(criteria.Period.From, criteria.Period.To), timeProvider.GetUtcNow(), FromCache: false, bySeverity, topEndpoints, duration);
    }
}
