using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;

namespace ObservabilityPlatform.Infrastructure.Ingestion;

/// <summary>
/// Bulk insert of validated events (ARCHITECTURE section 7.1, D-011, D-015, D-046). One statement per submission: the
/// rows come from <c>unnest</c> over one array per column, in <c>eventId</c> order, so concurrent submissions take
/// their index locks in the same order and can't deadlock each other. <c>ON CONFLICT DO NOTHING</c> skips events
/// already stored and <c>RETURNING</c> says which ones were stored. In the same transaction, the newly stored
/// exception events are grouped into incidents (spec F4, D-054): one upsert per submission, in incident-key order, that
/// applies <see cref="Incident.RecordOccurrence"/>'s rules, then links each event to its incident. Duplicates were not
/// stored, so they never count. The transaction is retried on deadlock or serialization failures, which is safe
/// because it is idempotent.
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

    /// <summary>
    /// The incident rules of <see cref="Incident"/> in SQL: a new key opens an incident (status <c>New</c>, version 1);
    /// a known key widens the seen period, keeps the highest severity, adds the occurrences and, when the incident was
    /// reviewed, adds those that occurred after the review. The status never changes here (D-002). Integration tests
    /// compare the result with the domain model.
    /// </summary>
    internal const string UpsertIncidentsSql = """
        WITH incoming AS (
            SELECT *
            FROM unnest(@incident_id, @source_id, @environment, @fingerprint, @title, @exception_type, @location, @endpoint,
                    @severity, @first_seen_at, @last_seen_at, @occurrence_count)
                WITH ORDINALITY AS k(id, source_id, environment, fingerprint, title, exception_type, location, endpoint,
                    severity, first_seen_at, last_seen_at, occurrence_count, position)
        ),
        occurrences AS (
            SELECT *
            FROM unnest(@event_id, @event_source_id, @event_environment, @event_fingerprint, @event_occurred_at)
                AS o(event_id, source_id, environment, fingerprint, occurred_at)
        ),
        upserted AS (
            INSERT INTO incidents AS i (id, source_id, environment, fingerprint, title, exception_type, location, endpoint,
                severity, first_seen_at, last_seen_at, occurrence_count, status, status_version, occurrences_since_review)
            SELECT k.id, k.source_id, k.environment, k.fingerprint, k.title, k.exception_type, k.location, k.endpoint,
                k.severity, k.first_seen_at, k.last_seen_at, k.occurrence_count, 0, 1, 0
            FROM incoming AS k
            ORDER BY k.position
            ON CONFLICT (source_id, environment, fingerprint) DO UPDATE SET
                severity = GREATEST(i.severity, excluded.severity),
                first_seen_at = LEAST(i.first_seen_at, excluded.first_seen_at),
                last_seen_at = GREATEST(i.last_seen_at, excluded.last_seen_at),
                occurrence_count = i.occurrence_count + excluded.occurrence_count,
                occurrences_since_review = i.occurrences_since_review + (
                    SELECT count(*)
                    FROM occurrences AS o
                    WHERE i.last_reviewed_at IS NOT NULL
                        AND o.source_id = i.source_id AND o.environment = i.environment AND o.fingerprint = i.fingerprint
                        AND o.occurred_at > i.last_reviewed_at)
            RETURNING i.id, i.source_id, i.environment, i.fingerprint
        )
        UPDATE events AS e
        SET incident_id = u.id
        FROM upserted AS u
        JOIN occurrences AS o ON o.source_id = u.source_id AND o.environment = u.environment AND o.fingerprint = u.fingerprint
        WHERE e.id = o.event_id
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

        Event[] newFailures = [.. events.Where(occurrence => occurrence.Fingerprint is not null && stored.Contains(occurrence.Id))];
        if (newFailures.Length > 0)
        {
            await using var command = new NpgsqlCommand(
                UpsertIncidentsSql, (NpgsqlConnection)dbContext.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction());
            AddIncidentColumns(command.Parameters, newFailures);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return stored;
    }

    /// <summary>
    /// One row per incident key (source, environment, fingerprint) with what this submission adds to it, ordered by key
    /// so that concurrent submissions lock incidents in the same order; and one row per new exception event.
    /// </summary>
    private static void AddIncidentColumns(NpgsqlParameterCollection parameters, Event[] failures)
    {
        var keys = failures
            .GroupBy(occurrence => (occurrence.SourceId, Environment: occurrence.Environment.Value, Fingerprint: occurrence.Fingerprint!.Value))
            .OrderBy(group => group.Key.SourceId)
            .ThenBy(group => group.Key.Environment, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Fingerprint, StringComparer.Ordinal)
            .Select(group =>
            {
                var signature = group.First().Signature!;
                return new
                {
                    Id = Guid.CreateVersion7(),
                    group.Key.SourceId,
                    group.Key.Environment,
                    group.Key.Fingerprint,
                    signature.Title,
                    signature.ExceptionType,
                    Location = signature.Location == IncidentSignature.Missing ? null : signature.Location,
                    Endpoint = signature.Endpoint?.Value,
                    Severity = group.Select(occurrence => occurrence.Severity).Aggregate(Severities.Max),
                    FirstSeenAt = group.Min(occurrence => occurrence.OccurredAt),
                    LastSeenAt = group.Max(occurrence => occurrence.OccurredAt),
                    Count = (long)group.Count(),
                };
            })
            .ToArray();

        parameters.Add(new NpgsqlParameter<Guid[]>("incident_id", [.. keys.Select(key => key.Id)]));
        parameters.Add(new NpgsqlParameter<Guid[]>("source_id", [.. keys.Select(key => key.SourceId)]));
        parameters.Add(new NpgsqlParameter<string[]>("environment", [.. keys.Select(key => key.Environment)]));
        parameters.Add(new NpgsqlParameter<string[]>("fingerprint", [.. keys.Select(key => key.Fingerprint)]));
        parameters.Add(new NpgsqlParameter<string[]>("title", [.. keys.Select(key => key.Title)]));
        parameters.Add(new NpgsqlParameter<string[]>("exception_type", [.. keys.Select(key => key.ExceptionType)]));
        parameters.Add(new NpgsqlParameter<string?[]>("location", [.. keys.Select(key => key.Location)]));
        parameters.Add(new NpgsqlParameter<string?[]>("endpoint", [.. keys.Select(key => key.Endpoint)]));
        parameters.Add(new NpgsqlParameter<short[]>("severity", [.. keys.Select(key => (short)key.Severity)]));
        parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("first_seen_at", [.. keys.Select(key => key.FirstSeenAt)]));
        parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("last_seen_at", [.. keys.Select(key => key.LastSeenAt)]));
        parameters.Add(new NpgsqlParameter<long[]>("occurrence_count", [.. keys.Select(key => key.Count)]));

        parameters.Add(new NpgsqlParameter<Guid[]>("event_id", [.. failures.Select(occurrence => occurrence.Id)]));
        parameters.Add(new NpgsqlParameter<Guid[]>("event_source_id", [.. failures.Select(occurrence => occurrence.SourceId)]));
        parameters.Add(new NpgsqlParameter<string[]>("event_environment", [.. failures.Select(occurrence => occurrence.Environment.Value)]));
        parameters.Add(new NpgsqlParameter<string[]>("event_fingerprint", [.. failures.Select(occurrence => occurrence.Fingerprint!.Value)]));
        parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("event_occurred_at", [.. failures.Select(occurrence => occurrence.OccurredAt)]));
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
