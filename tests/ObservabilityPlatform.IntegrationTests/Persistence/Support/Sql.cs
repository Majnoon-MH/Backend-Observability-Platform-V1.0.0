using Npgsql;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>Raw SQL against a test database, for what EF Core can't express: catalog queries, DDL and forbidden writes.</summary>
internal static class Sql
{
    public static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Runs a query and returns its first column as text, one entry per row, in the query's order.</summary>
    public static async Task<List<string>> QueryAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(reader.IsDBNull(0) ? "<null>" : Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        }

        return rows;
    }

    /// <summary>
    /// Describes the public schema as sorted text lines (columns, constraints, indexes, triggers, functions and the
    /// application role's grants), so two databases can be compared for the same schema.
    /// </summary>
    public static async Task<List<string>> DescribeSchemaAsync(string connectionString, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        foreach (var query in SchemaQueries)
        {
            lines.AddRange(await QueryAsync(connectionString, query, cancellationToken));
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static readonly string[] SchemaQueries =
    [
        """
        SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type
               || coalesce('(' || character_maximum_length || ')', '')
               || CASE WHEN is_nullable = 'NO' THEN ' not null' ELSE '' END
               || coalesce(' default ' || column_default, '')
               || coalesce(' generated ' || generation_expression, '')
        FROM information_schema.columns
        WHERE table_schema = 'public'
        """,
        """
        SELECT 'constraint ' || conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
        FROM pg_constraint
        WHERE connamespace = 'public'::regnamespace
        """,
        "SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'public'",
        "SELECT 'trigger ' || pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal",
        """
        SELECT 'function ' || proname || '(' || pg_get_function_identity_arguments(oid) || ')'
        FROM pg_proc
        WHERE pronamespace = 'public'::regnamespace
        """,
        """
        SELECT 'grant ' || c.relname || ' ' || acl.privilege_type
        FROM pg_class c CROSS JOIN LATERAL aclexplode(c.relacl) acl
        WHERE c.relnamespace = 'public'::regnamespace AND acl.grantee = 'observability_app'::regrole
        """,
        """
        SELECT 'grant ' || c.relname || '.' || a.attname || ' ' || acl.privilege_type
        FROM pg_attribute a
        JOIN pg_class c ON c.oid = a.attrelid
        CROSS JOIN LATERAL aclexplode(a.attacl) acl
        WHERE c.relnamespace = 'public'::regnamespace AND acl.grantee = 'observability_app'::regrole
        """,
    ];
}
