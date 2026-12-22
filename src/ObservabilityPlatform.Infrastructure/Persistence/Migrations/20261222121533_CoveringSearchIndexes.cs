using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservabilityPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoveringSearchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_endpoint_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_occurred_at_id",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_severity_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_source_id_occurred_at",
                table: "events");

            migrationBuilder.CreateIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events",
                columns: new[] { "duration_sort", "occurred_at", "id" },
                descending: new bool[0])
                .Annotation("Npgsql:IndexInclude", new[] { "source_id", "severity", "error_category" });

            migrationBuilder.CreateIndex(
                name: "ix_events_endpoint_occurred_at",
                table: "events",
                columns: new[] { "endpoint", "occurred_at" },
                descending: new[] { false, true },
                filter: "endpoint IS NOT NULL")
                .Annotation("Npgsql:IndexInclude", new[] { "id", "source_id", "duration_sort", "severity", "error_category" });

            migrationBuilder.CreateIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events",
                columns: new[] { "error_category", "occurred_at" },
                descending: new[] { false, true },
                filter: "error_category IS NOT NULL")
                .Annotation("Npgsql:IndexInclude", new[] { "id", "source_id", "duration_sort", "severity" });

            migrationBuilder.CreateIndex(
                name: "ix_events_occurred_at_id",
                table: "events",
                columns: new[] { "occurred_at", "id" },
                descending: new bool[0])
                .Annotation("Npgsql:IndexInclude", new[] { "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_events_severity_occurred_at",
                table: "events",
                columns: new[] { "severity", "occurred_at" },
                descending: new[] { false, true },
                filter: "severity >= 1")
                .Annotation("Npgsql:IndexInclude", new[] { "id", "source_id", "duration_sort", "error_category" });

            migrationBuilder.CreateIndex(
                name: "ix_events_source_id_occurred_at_id",
                table: "events",
                columns: new[] { "source_id", "occurred_at", "id" },
                descending: new[] { false, true, true });

            // Hand-written: index-only scans read the table for pages that no vacuum has seen. By default a vacuum waits
            // until a fifth of the table is new; for a table that only grows, that is most of the days people look at.
            migrationBuilder.Sql("ALTER TABLE events SET (autovacuum_vacuum_insert_scale_factor = 0.02);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE events RESET (autovacuum_vacuum_insert_scale_factor);");

            migrationBuilder.DropIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_endpoint_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_occurred_at_id",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_severity_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_source_id_occurred_at_id",
                table: "events");

            migrationBuilder.CreateIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events",
                columns: new[] { "duration_sort", "occurred_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_events_endpoint_occurred_at",
                table: "events",
                columns: new[] { "endpoint", "occurred_at" },
                descending: new[] { false, true },
                filter: "endpoint IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events",
                columns: new[] { "error_category", "occurred_at" },
                descending: new[] { false, true },
                filter: "error_category IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_occurred_at_id",
                table: "events",
                columns: new[] { "occurred_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_events_severity_occurred_at",
                table: "events",
                columns: new[] { "severity", "occurred_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_events_source_id_occurred_at",
                table: "events",
                columns: new[] { "source_id", "occurred_at" },
                descending: new[] { false, true });
        }
    }
}
