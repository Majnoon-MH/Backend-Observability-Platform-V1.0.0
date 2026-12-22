using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>Compares the stored hourly counts (D-067) with counting the events again.</summary>
internal static class HourlyCounts
{
    private const string Differences = """
        WITH counts AS (
            SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour, severity,
                CASE WHEN severity >= 2 THEN coalesce(endpoint, '') ELSE '' END AS endpoint, count(*) AS event_count
            FROM events GROUP BY 1, 2, 3, 4),
        durations AS (
            SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour,
                (SELECT count(*) FROM unnest(event_duration_bounds()) AS bound WHERE bound <= duration_ms) AS bucket, count(*) AS event_count
            FROM events WHERE duration_ms IS NOT NULL GROUP BY 1, 2, 3)
        SELECT 'count missing: ' || d::text FROM (TABLE counts EXCEPT SELECT source_id, hour, severity, endpoint, event_count FROM event_hourly_counts) AS d
        UNION ALL
        SELECT 'count wrong: ' || d::text FROM (SELECT source_id, hour, severity, endpoint, event_count FROM event_hourly_counts EXCEPT TABLE counts) AS d
        UNION ALL
        SELECT 'duration missing: ' || d::text FROM (TABLE durations EXCEPT SELECT source_id, hour, bucket, event_count FROM event_hourly_durations) AS d
        UNION ALL
        SELECT 'duration wrong: ' || d::text FROM (SELECT source_id, hour, bucket, event_count FROM event_hourly_durations EXCEPT TABLE durations) AS d
        """;

    public static async Task ShouldEqualTheEventsAsync(TestDatabase database, CancellationToken cancellationToken)
    {
        (await Sql.QueryAsync(database.OwnerConnectionString, "SELECT count(*) FROM event_hourly_counts", cancellationToken)).ShouldNotBe(["0"]);
        (await Sql.QueryAsync(database.OwnerConnectionString, Differences, cancellationToken)).ShouldBeEmpty();
    }
}
