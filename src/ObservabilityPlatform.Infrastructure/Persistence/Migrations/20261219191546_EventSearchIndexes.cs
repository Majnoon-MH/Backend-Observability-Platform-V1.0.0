using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservabilityPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventSearchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "duration_sort",
                table: "events",
                type: "double precision",
                nullable: false,
                computedColumnSql: "COALESCE(duration_ms, -1)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events",
                columns: new[] { "duration_sort", "occurred_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events",
                columns: new[] { "error_category", "occurred_at" },
                descending: new[] { false, true },
                filter: "error_category IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_severity_occurred_at",
                table: "events",
                columns: new[] { "severity", "occurred_at" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_events_duration_sort_occurred_at_id",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_error_category_occurred_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_events_severity_occurred_at",
                table: "events");

            migrationBuilder.DropColumn(
                name: "duration_sort",
                table: "events");
        }
    }
}
