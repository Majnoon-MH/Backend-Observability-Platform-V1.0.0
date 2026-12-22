using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservabilityPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HourlyEventCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hand-written: from here to the end, no event is added that neither the backfill nor the triggers would count.
            migrationBuilder.Sql("LOCK TABLE events IN SHARE ROW EXCLUSIVE MODE;");

            migrationBuilder.CreateTable(
                name: "event_hourly_counts",
                columns: table => new
                {
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hour = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    severity = table.Column<short>(type: "smallint", nullable: false),
                    endpoint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    event_count = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_hourly_counts", x => new { x.source_id, x.hour, x.severity, x.endpoint });
                    table.CheckConstraint("ck_event_hourly_counts_event_count", "event_count >= 1");
                    table.CheckConstraint("ck_event_hourly_counts_severity", "severity BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "fk_event_hourly_counts_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_hourly_durations",
                columns: table => new
                {
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hour = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    bucket = table.Column<short>(type: "smallint", nullable: false),
                    event_count = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_hourly_durations", x => new { x.source_id, x.hour, x.bucket });
                    table.CheckConstraint("ck_event_hourly_durations_bucket", "bucket >= 1");
                    table.CheckConstraint("ck_event_hourly_durations_event_count", "event_count >= 1");
                    table.ForeignKey(
                        name: "fk_event_hourly_durations_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // ---- Hand-written: hourly counts that can't drift from the events (D-067) ---------------------------
            // Where each duration range starts, in milliseconds: 0, then 12 steps per power of ten (each about 20%
            // more), the last one open-ended. Stored counts refer to these positions, so changing the list means
            // rebuilding event_hourly_durations in the same migration.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION event_duration_bounds() RETURNS double precision[]
                    LANGUAGE sql IMMUTABLE PARALLEL SAFE
                RETURN ARRAY[
                    0,
                    0.01, 0.012, 0.015, 0.018, 0.022, 0.027, 0.033, 0.039, 0.047, 0.056, 0.068, 0.082,
                    0.1, 0.12, 0.15, 0.18, 0.22, 0.27, 0.33, 0.39, 0.47, 0.56, 0.68, 0.82,
                    1, 1.2, 1.5, 1.8, 2.2, 2.7, 3.3, 3.9, 4.7, 5.6, 6.8, 8.2,
                    10, 12, 15, 18, 22, 27, 33, 39, 47, 56, 68, 82,
                    100, 120, 150, 180, 220, 270, 330, 390, 470, 560, 680, 820,
                    1000, 1200, 1500, 1800, 2200, 2700, 3300, 3900, 4700, 5600, 6800, 8200,
                    10000, 12000, 15000, 18000, 22000, 27000, 33000, 39000, 47000, 56000, 68000, 82000,
                    100000, 120000, 150000, 180000, 220000, 270000, 330000, 390000, 470000, 560000, 680000, 820000,
                    1000000, 1200000, 1500000, 1800000, 2200000, 2700000, 3300000, 3900000, 4700000, 5600000, 6800000, 8200000,
                    10000000, 12000000, 15000000, 18000000, 22000000, 27000000, 33000000, 39000000, 47000000, 56000000, 68000000, 82000000]::double precision[];
                """);

            // The events stored so far.
            migrationBuilder.Sql(
                """
                INSERT INTO event_hourly_counts (source_id, hour, severity, endpoint, event_count)
                SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour, severity,
                    CASE WHEN severity >= 2 THEN coalesce(endpoint, '') ELSE '' END AS endpoint, count(*)
                FROM events
                GROUP BY 1, 2, 3, 4;
                """);
            migrationBuilder.Sql(
                """
                INSERT INTO event_hourly_durations (source_id, hour, bucket, event_count)
                SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour,
                    width_bucket(duration_ms, event_duration_bounds()) AS bucket, count(*)
                FROM events
                WHERE duration_ms IS NOT NULL
                GROUP BY 1, 2, 3;
                """);

            // One run per statement, in key order, so concurrent submissions take their row locks in the same order.
            // SECURITY DEFINER: the counts change only together with events; the application role can't write them.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION count_added_events() RETURNS trigger
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS
                $$
                BEGIN
                    INSERT INTO event_hourly_counts AS c (source_id, hour, severity, endpoint, event_count)
                    SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour, severity,
                        CASE WHEN severity >= 2 THEN coalesce(endpoint, '') ELSE '' END AS endpoint, count(*)
                    FROM changed
                    GROUP BY 1, 2, 3, 4
                    ORDER BY 1, 2, 3, 4
                    ON CONFLICT (source_id, hour, severity, endpoint) DO UPDATE SET event_count = c.event_count + excluded.event_count;

                    INSERT INTO event_hourly_durations AS d (source_id, hour, bucket, event_count)
                    SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour,
                        width_bucket(duration_ms, event_duration_bounds()) AS bucket, count(*)
                    FROM changed
                    WHERE duration_ms IS NOT NULL
                    GROUP BY 1, 2, 3
                    ORDER BY 1, 2, 3
                    ON CONFLICT (source_id, hour, bucket) DO UPDATE SET event_count = d.event_count + excluded.event_count;
                    RETURN NULL;
                END;
                $$;
                """);
            migrationBuilder.Sql(
                """
                CREATE FUNCTION count_removed_events() RETURNS trigger
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS
                $$
                BEGIN
                    MERGE INTO event_hourly_counts AS c
                    USING (
                        SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour, severity,
                            CASE WHEN severity >= 2 THEN coalesce(endpoint, '') ELSE '' END AS endpoint, count(*) AS removed
                        FROM changed
                        GROUP BY 1, 2, 3, 4) AS r
                    ON c.source_id = r.source_id AND c.hour = r.hour AND c.severity = r.severity AND c.endpoint = r.endpoint
                    WHEN MATCHED AND c.event_count = r.removed THEN DELETE
                    WHEN MATCHED THEN UPDATE SET event_count = c.event_count - r.removed;

                    MERGE INTO event_hourly_durations AS d
                    USING (
                        SELECT source_id, date_trunc('hour', occurred_at, 'UTC') AS hour,
                            width_bucket(duration_ms, event_duration_bounds()) AS bucket, count(*) AS removed
                        FROM changed
                        WHERE duration_ms IS NOT NULL
                        GROUP BY 1, 2, 3) AS r
                    ON d.source_id = r.source_id AND d.hour = r.hour AND d.bucket = r.bucket
                    WHEN MATCHED AND d.event_count = r.removed THEN DELETE
                    WHEN MATCHED THEN UPDATE SET event_count = d.event_count - r.removed;
                    RETURN NULL;
                END;
                $$;
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER events_count_added
                    AFTER INSERT ON events REFERENCING NEW TABLE AS changed
                    FOR EACH STATEMENT EXECUTE FUNCTION count_added_events();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER events_count_removed
                    AFTER DELETE ON events REFERENCING OLD TABLE AS changed
                    FOR EACH STATEMENT EXECUTE FUNCTION count_removed_events();
                """);

            // ---- Hand-written: least privilege for the application role (D-030) ----------------------------------
            migrationBuilder.Sql("GRANT SELECT ON event_hourly_counts, event_hourly_durations TO observability_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER events_count_added ON events;");
            migrationBuilder.Sql("DROP TRIGGER events_count_removed ON events;");
            migrationBuilder.Sql("DROP FUNCTION count_added_events();");
            migrationBuilder.Sql("DROP FUNCTION count_removed_events();");
            migrationBuilder.Sql("DROP FUNCTION event_duration_bounds();");

            migrationBuilder.DropTable(
                name: "event_hourly_counts");

            migrationBuilder.DropTable(
                name: "event_hourly_durations");
        }
    }
}
