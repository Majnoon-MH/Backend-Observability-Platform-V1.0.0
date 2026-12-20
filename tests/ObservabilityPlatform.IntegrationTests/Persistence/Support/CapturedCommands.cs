using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>Records the commands EF Core sends (text and parameters), so a test can explain the exact SQL that runs.</summary>
internal sealed class CapturedCommands : DbCommandInterceptor
{
    private readonly List<CapturedCommand> _commands = [];

    public IReadOnlyList<CapturedCommand> Commands => _commands;

    public void Clear() => _commands.Clear();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Capture(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Capture(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    private void Capture(DbCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _commands.Add(new CapturedCommand(command.CommandText, [.. command.Parameters.Cast<NpgsqlParameter>().Select(parameter => parameter.Clone())]));
    }
}

internal sealed record CapturedCommand(string Sql, IReadOnlyList<NpgsqlParameter> Parameters)
{
    /// <summary>The plan PostgreSQL chooses for this command with these parameter values (not executed).</summary>
    public async Task<QueryPlan> ExplainAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var explain = new NpgsqlCommand("EXPLAIN (FORMAT JSON) " + Sql, connection);
        foreach (var parameter in Parameters)
        {
            explain.Parameters.Add(parameter.Clone());
        }

        var json = (string)(await explain.ExecuteScalarAsync(cancellationToken))!;
        using var document = JsonDocument.Parse(json);
        var nodes = new List<PlanNode>();
        Collect(document.RootElement[0].GetProperty("Plan"), nodes);
        return new QueryPlan(Sql, json, nodes);
    }

    private static void Collect(JsonElement node, List<PlanNode> nodes)
    {
        nodes.Add(new PlanNode(
            node.GetProperty("Node Type").GetString()!,
            node.TryGetProperty("Relation Name", out var relation) ? relation.GetString() : null,
            node.TryGetProperty("Index Name", out var index) ? index.GetString() : null));
        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                Collect(child, nodes);
            }
        }
    }
}

internal sealed record PlanNode(string NodeType, string? Relation, string? Index);

internal sealed record QueryPlan(string Sql, string Json, IReadOnlyList<PlanNode> Nodes)
{
    public bool ScansSequentially(string relation) =>
        Nodes.Any(node => node.NodeType == "Seq Scan" && node.Relation == relation);

    public IReadOnlyList<string> Indexes => [.. Nodes.Where(node => node.Index is not null).Select(node => node.Index!).Distinct()];

    public override string ToString() => $"{Sql}{Environment.NewLine}{Json}";
}
