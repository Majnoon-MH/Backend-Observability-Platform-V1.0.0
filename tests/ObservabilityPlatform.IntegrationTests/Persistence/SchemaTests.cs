using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Persistence;

/// <summary>
/// The migrated schema as a whole: it holds exactly the model's tables, the idempotent script that production applies
/// (D-023) builds the same schema and can run twice, and the migrations can be rolled back and applied again.
/// </summary>
public sealed class SchemaTests(PostgresServerFixture server)
{
    private const string HistoryTable = "__EFMigrationsHistory";

    [Fact]
    public async Task MigratedDatabase_HasExactlyTheModelTables()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        await using var context = database.CreateOwnerDbContext();
        var modelTables = context.Model.GetEntityTypes()
            .Select(entityType => entityType.GetTableName())
            .OfType<string>()
            .Distinct()
            .Order(StringComparer.Ordinal);

        var tables = await Sql.QueryAsync(
            database.OwnerConnectionString,
            $"SELECT tablename FROM pg_tables WHERE schemaname = 'public' AND tablename <> '{HistoryTable}' ORDER BY tablename COLLATE \"C\"",
            cancellationToken);

        tables.ShouldBe(modelTables);
        tables.ShouldBe(
            ["audit_log", "event_hourly_counts", "event_hourly_durations", "events", "incident_status_changes", "incidents", "platform_users", "source_api_keys", "sources", "user_roles", "user_source_access"]);
    }

    [Fact]
    public async Task IdempotentScript_RunTwiceOnAnEmptyDatabase_BuildsTheMigratedSchema()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scripted = await server.CreateEmptyDatabaseAsync(cancellationToken);
        await using var migrated = await server.CreateDatabaseAsync(cancellationToken);
        await using var context = scripted.CreateOwnerDbContext();
        var script = context.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);

        await Sql.ExecuteAsync(scripted.OwnerConnectionString, script, cancellationToken);
        await Sql.ExecuteAsync(scripted.OwnerConnectionString, script, cancellationToken);

        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await Sql.DescribeSchemaAsync(scripted.OwnerConnectionString, cancellationToken))
            .ShouldBe(await Sql.DescribeSchemaAsync(migrated.OwnerConnectionString, cancellationToken));
    }

    [Fact]
    public async Task Migrations_RolledBackToEmpty_RemoveEverything_AndApplyAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var before = await Sql.DescribeSchemaAsync(database.OwnerConnectionString, cancellationToken);
        await using var context = database.CreateOwnerDbContext();
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(Migration.InitialDatabase, cancellationToken);
        var rolledBack = await Sql.DescribeSchemaAsync(database.OwnerConnectionString, cancellationToken);
        var appliedAfterRollback = await context.Database.GetAppliedMigrationsAsync(cancellationToken);
        await migrator.MigrateAsync(cancellationToken: cancellationToken);

        appliedAfterRollback.ShouldBeEmpty();
        rolledBack.ShouldNotBeEmpty();
        rolledBack.ShouldAllBe(line => line.Contains(HistoryTable, StringComparison.Ordinal));
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ShouldBe(context.Database.GetMigrations());
        (await Sql.DescribeSchemaAsync(database.OwnerConnectionString, cancellationToken)).ShouldBe(before);
    }

    [Fact]
    public async Task Schema_DescribesTheHandWrittenParts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);

        var schema = await Sql.DescribeSchemaAsync(database.OwnerConnectionString, cancellationToken);

        schema.ShouldContain("function reject_append_only_change()");
        schema.ShouldContain("function event_duration_bounds()");
        schema.ShouldContain(
            "trigger CREATE TRIGGER events_count_added AFTER INSERT ON public.events REFERENCING NEW TABLE AS changed "
            + "FOR EACH STATEMENT EXECUTE FUNCTION count_added_events()");
        schema.ShouldContain(
            "trigger CREATE TRIGGER events_count_removed AFTER DELETE ON public.events REFERENCING OLD TABLE AS changed "
            + "FOR EACH STATEMENT EXECUTE FUNCTION count_removed_events()");
        schema.ShouldContain(
            "trigger CREATE TRIGGER audit_log_append_only BEFORE DELETE OR UPDATE OR TRUNCATE ON public.audit_log "
            + "FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change()");
        schema.ShouldContain(
            "trigger CREATE TRIGGER incident_status_changes_append_only BEFORE DELETE OR UPDATE OR TRUNCATE ON public.incident_status_changes "
            + "FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change()");
        schema.ShouldContain("column sources.name_key character varying(100) not null generated lower((name)::text)");
        schema.ShouldContain("index CREATE INDEX ix_events_occurred_at_id ON public.events USING btree (occurred_at DESC, id DESC) INCLUDE (source_id)");
    }
}
