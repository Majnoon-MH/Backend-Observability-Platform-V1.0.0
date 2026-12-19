using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;

namespace ObservabilityPlatform.Infrastructure.Ingestion;

/// <summary>
/// Bulk insert of validated events (ARCHITECTURE section 7.1, D-011, D-015, D-046). One statement per submission: the
/// rows come from <c>unnest</c> over one array per column, in <c>eventId</c> order, so concurrent submissions take
/// their index locks in the same order and can't deadlock each other. <c>ON CONFLICT DO NOTHING</c> skips events
/// already stored and <c>RETURNING</c> says which ones were stored. The transaction is retried on deadlock or
/// serialization failures, which is safe because it is idempotent.
/// </summary>
internal sealed class EventStore(PlatformDbContext dbContext, TransientFailureRetry retry) : IEventStore
{
    internal const string InsertSql = """
        INSERT INTO events (id, source_id, client_event_id, occurred_at, received_at, severity, environment, endpoint,
            http_status, duration_ms, message, error_category, exception_type, exception_message, exception_stack,
            exception_location, fingerprint, correlation_id, attributes, redaction_count)
        SELECT e.id, e.source_id, e.client_event_id, e.occurred_at, e.received_at, e.severity, e.environment, e.endpoint,
            e.http_status, e.duration_ms, e.message, e.error_category, e.exception_type, e.exception_message,
            e.exception_stack, e.exception_location, e.fingerprint, e.correlation_id, e.attributes::jsonb, e.redaction_count
        FROM unnest(@id, @source_id, @client_event_id, @occurred_at, @received_at, @severity, @environment, @endpoint,
                @http_status, @duration_ms, @message, @error_category, @exception_type, @exception_message,
                @exception_stack, @exception_location, @fingerprint, @correlation_id, @attributes, @redaction_count)
            WITH ORDINALITY AS e(id, source_id, client_event_id, occurred_at, received_at, severity, environment,
                endpoint, http_status, duration_ms, message, error_category, exception_type, exception_message,
                exception_stack, exception_location, fingerprint, correlation_id, attributes, redaction_count, position)
        ORDER BY e.position
        ON CONFLICT (source_id, client_event_id) DO NOTHING
        RETURNING id
        """;

    public async Task<IReadOnlySet<Guid>> StoreNewAsync(IReadOnlyList<Event> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return new HashSet<Guid>();
        }

        Event[] ordered =
        [
            .. events.OrderBy(occurrence => occurrence.SourceId).ThenBy(occurrence => occurrence.ClientEventId.Value, StringComparer.Ordinal),
        ];
        return await retry.ExecuteAsync(token => InsertAsync(ordered, token), cancellationToken);
    }

    private async Task<IReadOnlySet<Guid>> InsertAsync(Event[] events, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var stored = new HashSet<Guid>();
        await using (var command = new NpgsqlCommand(
                         InsertSql, (NpgsqlConnection)dbContext.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction()))
        {
            AddColumns(command.Parameters, events);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                stored.Add(reader.GetGuid(0));
            }
        }

        // Step 6 upserts the incidents of the newly stored exception events here, in the same transaction.
        await transaction.CommitAsync(cancellationToken);
        return stored;
    }

    private static void AddColumns(NpgsqlParameterCollection parameters, Event[] events)
    {
        TValue[] Column<TValue>(Func<Event, TValue> value) => [.. events.Select(value)];

        parameters.Add(new NpgsqlParameter<Guid[]>("id", Column(occurrence => occurrence.Id)));
        parameters.Add(new NpgsqlParameter<Guid[]>("source_id", Column(occurrence => occurrence.SourceId)));
        parameters.Add(new NpgsqlParameter<string[]>("client_event_id", Column(occurrence => occurrence.ClientEventId.Value)));
        parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("occurred_at", Column(occurrence => occurrence.OccurredAt)));
        parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("received_at", Column(occurrence => occurrence.ReceivedAt)));
        parameters.Add(new NpgsqlParameter<short[]>("severity", Column(occurrence => (short)occurrence.Severity)));
        parameters.Add(new NpgsqlParameter<string[]>("environment", Column(occurrence => occurrence.Environment.Value)));
        parameters.Add(new NpgsqlParameter<string?[]>("endpoint", Column(occurrence => occurrence.Endpoint?.Value)));
        parameters.Add(new NpgsqlParameter<short?[]>("http_status", Column(occurrence => (short?)occurrence.HttpStatus)));
        parameters.Add(new NpgsqlParameter<double?[]>("duration_ms", Column(occurrence => occurrence.DurationMs)));
        parameters.Add(new NpgsqlParameter<string?[]>("message", Column(occurrence => occurrence.Message)));
        parameters.Add(new NpgsqlParameter<short?[]>("error_category", Column(occurrence => (short?)occurrence.ErrorCategory)));
        parameters.Add(new NpgsqlParameter<string?[]>("exception_type", Column(occurrence => occurrence.Exception?.Type)));
        parameters.Add(new NpgsqlParameter<string?[]>("exception_message", Column(occurrence => occurrence.Exception?.Message)));
        parameters.Add(new NpgsqlParameter<string?[]>("exception_stack", Column(occurrence => occurrence.Exception?.StackTrace)));
        parameters.Add(new NpgsqlParameter<string?[]>("exception_location", Column(occurrence => occurrence.Exception?.Location)));
        parameters.Add(new NpgsqlParameter<string?[]>("fingerprint", Column(occurrence => occurrence.Fingerprint?.Value)));
        parameters.Add(new NpgsqlParameter<string?[]>("correlation_id", Column(occurrence => occurrence.CorrelationId?.Value)));
        parameters.Add(new NpgsqlParameter<string[]>("attributes", Column(occurrence => ModelConversions.SerializeAttributes(occurrence.Attributes))));
        parameters.Add(new NpgsqlParameter<int[]>("redaction_count", Column(occurrence => occurrence.RedactionCount)));
    }
}
