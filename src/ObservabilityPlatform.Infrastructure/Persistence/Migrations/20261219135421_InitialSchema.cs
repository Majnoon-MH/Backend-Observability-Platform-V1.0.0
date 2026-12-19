using System;
using System.Net;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservabilityPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_log",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    category = table.Column<short>(type: "smallint", nullable: false),
                    action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_type = table.Column<short>(type: "smallint", nullable: false),
                    actor_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    actor_display = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    target_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    target_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    outcome = table.Column<short>(type: "smallint", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    client_ip = table.Column<IPAddress>(type: "inet", nullable: true),
                    occurrence_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                    table.CheckConstraint("ck_audit_log_actor_type", "actor_type BETWEEN 0 AND 3");
                    table.CheckConstraint("ck_audit_log_category", "category BETWEEN 0 AND 2");
                    table.CheckConstraint("ck_audit_log_occurrence_count", "occurrence_count >= 1");
                    table.CheckConstraint("ck_audit_log_outcome", "outcome BETWEEN 0 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "platform_users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    issuer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    all_sources = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status_changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_users", x => x.id);
                    table.CheckConstraint("ck_platform_users_status", "status BETWEEN 0 AND 1");
                });

            migrationBuilder.CreateTable(
                name: "sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status_changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, computedColumnSql: "lower(name)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sources", x => x.id);
                    table.CheckConstraint("ck_sources_status", "status BETWEEN 0 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                columns: table => new
                {
                    role = table.Column<short>(type: "smallint", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_roles", x => new { x.user_id, x.role });
                    table.CheckConstraint("ck_user_roles_role", "role BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "fk_user_roles_platform_users_user_id",
                        column: x => x.user_id,
                        principalTable: "platform_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "incidents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    environment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    exception_type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    endpoint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    severity = table.Column<short>(type: "smallint", nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    occurrence_count = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    status_version = table.Column<int>(type: "integer", nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status_changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    occurrences_since_review = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incidents", x => x.id);
                    table.CheckConstraint("ck_incidents_fingerprint_format", "fingerprint ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_incidents_occurrence_count", "occurrence_count >= 1");
                    table.CheckConstraint("ck_incidents_occurrences_since_review", "occurrences_since_review >= 0 AND occurrences_since_review <= occurrence_count");
                    table.CheckConstraint("ck_incidents_seen_period", "first_seen_at <= last_seen_at");
                    table.CheckConstraint("ck_incidents_severity", "severity BETWEEN 0 AND 3");
                    table.CheckConstraint("ck_incidents_status", "status BETWEEN 0 AND 3");
                    table.CheckConstraint("ck_incidents_status_version", "status_version >= 1");
                    table.ForeignKey(
                        name: "fk_incidents_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "source_api_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    secret_hash = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_source_api_keys", x => x.id);
                    table.CheckConstraint("ck_source_api_keys_revocation", "(revoked_at IS NULL) = (revoked_by_user_id IS NULL)");
                    table.CheckConstraint("ck_source_api_keys_secret_hash_length", "octet_length(secret_hash) = 32");
                    table.ForeignKey(
                        name: "fk_source_api_keys_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_source_access",
                columns: table => new
                {
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_source_access", x => new { x.user_id, x.source_id });
                    table.ForeignKey(
                        name: "fk_user_source_access_platform_users_user_id",
                        column: x => x.user_id,
                        principalTable: "platform_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_source_access_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_event_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    severity = table.Column<short>(type: "smallint", nullable: false),
                    environment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    endpoint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    http_status = table.Column<short>(type: "smallint", nullable: true),
                    duration_ms = table.Column<double>(type: "double precision", nullable: true),
                    message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    error_category = table.Column<short>(type: "smallint", nullable: true),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    attributes = table.Column<string>(type: "jsonb", nullable: false),
                    redaction_count = table.Column<int>(type: "integer", nullable: false),
                    exception_location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    exception_message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    exception_stack = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
                    exception_type = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.id);
                    table.CheckConstraint("ck_events_duration_ms", "duration_ms >= 0 AND duration_ms < 'Infinity'::double precision");
                    table.CheckConstraint("ck_events_error_category", "error_category BETWEEN 0 AND 10");
                    table.CheckConstraint("ck_events_exception_fingerprint", "(exception_type IS NULL) = (fingerprint IS NULL)");
                    table.CheckConstraint("ck_events_fingerprint_format", "fingerprint ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_events_http_status", "http_status BETWEEN 100 AND 599");
                    table.CheckConstraint("ck_events_incident_fingerprint", "incident_id IS NULL OR fingerprint IS NOT NULL");
                    table.CheckConstraint("ck_events_redaction_count", "redaction_count >= 0");
                    table.CheckConstraint("ck_events_severity", "severity BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "fk_events_incidents_incident_id",
                        column: x => x.incident_id,
                        principalTable: "incidents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_events_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "incident_status_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<short>(type: "smallint", nullable: false),
                    to_status = table.Column<short>(type: "smallint", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_by_display = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incident_status_changes", x => x.id);
                    table.CheckConstraint("ck_incident_status_changes_from_status", "from_status BETWEEN 0 AND 3");
                    table.CheckConstraint("ck_incident_status_changes_to_status", "to_status BETWEEN 0 AND 3");
                    table.CheckConstraint("ck_incident_status_changes_transition", "from_status <> to_status");
                    table.ForeignKey(
                        name: "fk_incident_status_changes_incidents_incident_id",
                        column: x => x.incident_id,
                        principalTable: "incidents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_actor_id_occurred_at",
                table: "audit_log",
                columns: new[] { "actor_id", "occurred_at" },
                descending: new[] { false, true },
                filter: "actor_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_category_occurred_at",
                table: "audit_log",
                columns: new[] { "category", "occurred_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_occurred_at",
                table: "audit_log",
                column: "occurred_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_target_type_target_id_occurred_at",
                table: "audit_log",
                columns: new[] { "target_type", "target_id", "occurred_at" },
                descending: new[] { false, false, true },
                filter: "target_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_correlation_id",
                table: "events",
                column: "correlation_id",
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_endpoint_occurred_at",
                table: "events",
                columns: new[] { "endpoint", "occurred_at" },
                descending: new[] { false, true },
                filter: "endpoint IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_incident_id_occurred_at",
                table: "events",
                columns: new[] { "incident_id", "occurred_at" },
                descending: new[] { false, true },
                filter: "incident_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_events_occurred_at_id",
                table: "events",
                columns: new[] { "occurred_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_events_source_id_occurred_at",
                table: "events",
                columns: new[] { "source_id", "occurred_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_events_source_id_client_event_id",
                table: "events",
                columns: new[] { "source_id", "client_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incident_status_changes_incident_id_changed_at",
                table: "incident_status_changes",
                columns: new[] { "incident_id", "changed_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_incidents_last_seen_at",
                table: "incidents",
                column: "last_seen_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_incidents_source_id_last_seen_at",
                table: "incidents",
                columns: new[] { "source_id", "last_seen_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_incidents_status_last_seen_at",
                table: "incidents",
                columns: new[] { "status", "last_seen_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_incidents_source_id_environment_fingerprint",
                table: "incidents",
                columns: new[] { "source_id", "environment", "fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_platform_users_issuer_subject",
                table: "platform_users",
                columns: new[] { "issuer", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_source_api_keys_source_id",
                table: "source_api_keys",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "ux_source_api_keys_key_id",
                table: "source_api_keys",
                column: "key_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_sources_name_key",
                table: "sources",
                column: "name_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_source_access_source_id",
                table: "user_source_access",
                column: "source_id");

            // ---- Hand-written: append-only tables (D-017) -------------------------------------------------------
            // Statement-level triggers reject UPDATE, DELETE and TRUNCATE for every role, the owner included, even
            // when no row matches. Kept inline (not shared constants) so this migration never changes once released.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_append_only_change() RETURNS trigger
                    LANGUAGE plpgsql AS
                $$
                BEGIN
                    RAISE EXCEPTION '% is append-only: % is not allowed', TG_TABLE_NAME, TG_OP;
                END;
                $$;
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER audit_log_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER incident_status_changes_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON incident_status_changes
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                """);

            // ---- Hand-written: least privilege for the application role (D-030) ----------------------------------
            // The role observability_app must exist before this migration runs (docs/OPERATIONS.md, compose init).
            // Every later migration that adds a table must grant it here too: an integration test checks all tables.
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA public TO observability_app;");
            migrationBuilder.Sql("GRANT SELECT ON \"__EFMigrationsHistory\" TO observability_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON sources, source_api_keys, incidents, platform_users TO observability_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT ON events, incident_status_changes, audit_log TO observability_app;");
            migrationBuilder.Sql("GRANT UPDATE (incident_id) ON events TO observability_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, DELETE ON user_roles, user_source_access TO observability_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log");

            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "incident_status_changes");

            migrationBuilder.DropTable(
                name: "source_api_keys");

            migrationBuilder.DropTable(
                name: "user_roles");

            migrationBuilder.DropTable(
                name: "user_source_access");

            migrationBuilder.DropTable(
                name: "incidents");

            migrationBuilder.DropTable(
                name: "platform_users");

            migrationBuilder.DropTable(
                name: "sources");

            // Hand-written: the triggers and table grants went with their tables.
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS reject_append_only_change();");
            migrationBuilder.Sql("REVOKE SELECT ON \"__EFMigrationsHistory\" FROM observability_app;");
            migrationBuilder.Sql("REVOKE USAGE ON SCHEMA public FROM observability_app;");
        }
    }
}
