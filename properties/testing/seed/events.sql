-- Synthetic events for development, demos and query-plan checks (D-049). Never run it against real data.
--
-- Optional settings, read from the session (SET them before running this file, as properties/scripts/seed.ps1 does):
--   seed.events   how many events to add (default 100000)
--   seed.days     spread over the last N days (default 30, the longest searchable period)
--   seed.skip     end that period N days ago instead of now (default 0): several runs then build one long, ordered history
--   seed.random   the random seed, between -1 and 1 (default 0.42); the same seed gives the same data
--
-- It registers three sources named "Seed ..." (once, reused on later runs) and adds new events on every run: their
-- event IDs contain the run's time, so runs never collide. Values are what the platform itself would store:
-- normalized endpoints, exception locations, and the incident fingerprint sha256(type|location|endpoint). The run's
-- exception events are then grouped into incidents with ingestion's rules (D-054): new keys open incidents (status New),
-- known keys add their occurrences, and each event is linked to its incident. Activities of 1 to 3 events share a
-- correlation ID, a few hundred milliseconds apart. Rows are inserted in time order; a second run interleaves with the
-- first, which weakens that order a little.
DO $seed$
DECLARE
    event_count integer := coalesce(nullif(current_setting('seed.events', true), '')::integer, 100000);
    day_count integer := coalesce(nullif(current_setting('seed.days', true), '')::integer, 30);
    skip_days integer := coalesce(nullif(current_setting('seed.skip', true), '')::integer, 0);
    random_seed double precision := coalesce(nullif(current_setting('seed.random', true), '')::double precision, 0.42);
    run_id text := to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYYMMDD"T"HH24MISS');
    seeder uuid := '0193f000-5eed-7000-8000-000000000000';
    source_ids uuid[];
    added bigint;
BEGIN
    IF event_count < 1 OR day_count < 1 OR skip_days < 0 THEN
        RAISE EXCEPTION 'seed.events and seed.days must be 1 or more, and seed.skip 0 or more.';
    END IF;

    PERFORM setseed(random_seed);

    INSERT INTO sources (id, name, description, status, created_at, created_by_user_id)
    VALUES
        ('0193f000-5eed-7000-8000-000000000001', 'Seed Orders API', 'Synthetic data (properties/testing/seed/events.sql).', 0, now(), seeder),
        ('0193f000-5eed-7000-8000-000000000002', 'Seed Payments API', 'Synthetic data (properties/testing/seed/events.sql).', 0, now(), seeder),
        ('0193f000-5eed-7000-8000-000000000003', 'Seed Inventory Worker', 'Synthetic data (properties/testing/seed/events.sql).', 0, now(), seeder)
    ON CONFLICT (name_key) DO NOTHING;

    SELECT array_agg(sources.id ORDER BY wanted.position) INTO source_ids
    FROM unnest(ARRAY['seed orders api', 'seed payments api', 'seed inventory worker']) WITH ORDINALITY AS wanted(name_key, position)
    JOIN sources ON sources.name_key = wanted.name_key;

    INSERT INTO events (
        id, source_id, client_event_id, occurred_at, received_at, severity, environment, endpoint, http_status,
        duration_ms, message, error_category, exception_type, exception_message, exception_stack, exception_location,
        fingerprint, incident_id, correlation_id, attributes, redaction_count)
    WITH activity AS MATERIALIZED (
        SELECT a, random() AS r_time, random() AS r_source, random() AS r_environment, random() AS r_size,
               random() AS r_correlated, random() AS r_release
        FROM generate_series(1, event_count) AS a
    ),
    draw AS MATERIALIZED (
        SELECT activity.*, step,
               random() AS r_severity, random() AS r_endpoint, random() AS r_route, random() AS r_status,
               random() AS r_category, random() AS r_duration, random() AS r_missing, random() AS r_exception,
               random() AS r_location, random() AS r_redaction, random() AS r_region, random() AS r_received
        FROM activity
        CROSS JOIN LATERAL generate_series(1, 1 + floor(activity.r_size * 3)::integer) AS step
        LIMIT event_count
    ),
    shaped AS MATERIALIZED (
        SELECT draw.*,
               CASE WHEN r_source < 0.5 THEN 1 WHEN r_source < 0.8 THEN 2 ELSE 3 END AS source_no,
               CASE WHEN r_severity < 0.80 THEN 0 WHEN r_severity < 0.92 THEN 1 WHEN r_severity < 0.99 THEN 2 ELSE 3 END AS severity,
               now() - interval '2 seconds' - (skip_days + r_time * day_count) * interval '1 day' + (step - 1) * interval '350 milliseconds' AS occurred_at,
               CASE WHEN r_environment < 0.70 THEN 'production' WHEN r_environment < 0.95 THEN 'staging' ELSE '' END AS environment
        FROM draw
    ),
    routed AS MATERIALIZED (
        SELECT shaped.*,
               CASE WHEN r_endpoint < 0.05 THEN NULL ELSE routes.list[1 + floor(r_route * cardinality(routes.list))::integer] END AS endpoint
        FROM shaped
        CROSS JOIN LATERAL (
            SELECT CASE shaped.source_no
                WHEN 1 THEN ARRAY['GET /api/orders', 'GET /api/orders/{id}', 'POST /api/orders', 'PUT /api/orders/{id}',
                                  'POST /api/orders/{id}/cancel', 'GET /api/orders/{id}/items']
                WHEN 2 THEN ARRAY['POST /api/payments', 'GET /api/payments/{id}', 'POST /api/payments/{id}/refunds',
                                  'POST /api/webhooks/psp']
                ELSE ARRAY['job:sync-stock', 'job:reserve-items', 'GET /api/stock/{id}', 'PUT /api/stock/{id}']
            END AS list) AS routes
    ),
    answered AS MATERIALIZED (
        SELECT routed.*,
               CASE WHEN endpoint IS NULL OR endpoint NOT LIKE '% /%' THEN NULL
                    WHEN severity = 0 THEN (ARRAY[200, 200, 200, 201, 204, 304])[1 + floor(r_status * 6)::integer]
                    WHEN severity = 1 THEN (ARRAY[400, 404, 404, 409, 429])[1 + floor(r_status * 5)::integer]
                    WHEN severity = 2 THEN (ARRAY[500, 500, 502, 503, 504])[1 + floor(r_status * 5)::integer]
                    ELSE (ARRAY[500, 503])[1 + floor(r_status * 2)::integer] END AS http_status
        FROM routed
    ),
    classified AS MATERIALIZED (
        -- error_category numbers: Other 0, Validation 1, Database 2, Timeout 3, ExternalService 4, NotFound 7,
        -- Conflict 8, RateLimited 9, Internal 10 (they never change: smallint in the table).
        SELECT answered.*,
               CASE WHEN severity = 0 THEN NULL
                    WHEN http_status = 400 THEN 1 WHEN http_status = 404 THEN 7 WHEN http_status = 409 THEN 8
                    WHEN http_status = 429 THEN 9 WHEN http_status IN (502, 503) THEN 4 WHEN http_status = 504 THEN 3
                    WHEN http_status = 500 THEN CASE WHEN r_category < 0.6 THEN 2 ELSE 10 END
                    WHEN severity = 1 THEN 3
                    ELSE CASE WHEN r_category < 0.5 THEN 2 WHEN r_category < 0.8 THEN 4 ELSE 10 END END AS error_category
        FROM answered
    ),
    failed AS MATERIALIZED (
        SELECT classified.*,
               CASE WHEN severity < 2 OR r_exception >= 0.7 THEN NULL
                    WHEN error_category = 2 THEN 'Npgsql.PostgresException'
                    WHEN error_category = 3 THEN 'System.TimeoutException'
                    WHEN error_category = 4 THEN 'System.Net.Http.HttpRequestException'
                    WHEN r_location < 0.5 THEN 'System.InvalidOperationException'
                    ELSE 'System.NullReferenceException' END AS exception_type,
               CASE source_no
                    WHEN 1 THEN (ARRAY['Orders.OrderService.CreateAsync', 'Orders.OrderRepository.SaveAsync',
                                       'Orders.PricingClient.GetQuoteAsync'])[1 + floor(r_location * 3)::integer]
                    WHEN 2 THEN (ARRAY['Payments.PaymentService.CaptureAsync', 'Payments.PspClient.SendAsync',
                                       'Payments.RefundService.RefundAsync'])[1 + floor(r_location * 3)::integer]
                    ELSE (ARRAY['Inventory.StockSync.RunAsync', 'Inventory.ReservationJob.ExecuteAsync'])[1 + floor(r_location * 2)::integer]
               END AS location
        FROM classified
    )
    SELECT
        uuidv7(occurred_at + (0.05 + r_received * 1.5) * interval '1 second' - now()),
        source_ids[source_no],
        format('seed-%s-%s-%s', run_id, a, step),
        occurred_at,
        occurred_at + (0.05 + r_received * 1.5) * interval '1 second',
        severity,
        environment,
        endpoint,
        http_status,
        CASE WHEN r_missing < 0.03 THEN NULL
             WHEN error_category = 3 THEN round((30000 + r_duration * 5000)::numeric, 1)::double precision
             WHEN endpoint LIKE 'job:%' THEN round(exp(random_normal(7.0, 0.5))::numeric, 1)::double precision
             WHEN severity >= 2 THEN round(exp(random_normal(5.5, 0.8))::numeric, 1)::double precision
             ELSE round(exp(random_normal(4.3, 0.7))::numeric, 1)::double precision END,
        CASE severity
            WHEN 0 THEN CASE WHEN endpoint LIKE 'job:%' THEN 'Job finished' ELSE 'Request completed' END
            ELSE (ARRAY['Request rejected', 'Request failed', 'Service unavailable'])[severity]
                 || ' (' || (ARRAY['Other', 'Validation', 'Database', 'Timeout', 'ExternalService', 'Authentication',
                                   'Authorization', 'NotFound', 'Conflict', 'RateLimited', 'Internal'])[error_category + 1] || ')'
        END || CASE WHEN r_redaction < 0.02 THEN ' for ***@example.com' ELSE '' END,
        error_category,
        exception_type,
        CASE exception_type
            WHEN 'Npgsql.PostgresException' THEN '23505: duplicate key value violates unique constraint "ux_orders_number"'
            WHEN 'System.TimeoutException' THEN 'The operation has timed out.'
            WHEN 'System.Net.Http.HttpRequestException' THEN 'Response status code does not indicate success: 503 (Service Unavailable).'
            WHEN 'System.InvalidOperationException' THEN 'Sequence contains no elements'
            WHEN 'System.NullReferenceException' THEN 'Object reference not set to an instance of an object.' END,
        CASE WHEN exception_type IS NOT NULL THEN
            '   at ' || location || '()' || E'\n' || '   at Microsoft.AspNetCore.Routing.EndpointMiddleware.Invoke(HttpContext httpContext)' END,
        CASE WHEN exception_type IS NOT NULL THEN location END,
        CASE WHEN exception_type IS NOT NULL THEN
            encode(sha256(convert_to(exception_type || '|' || location || '|' || coalesce(endpoint, '-'), 'UTF8')), 'hex') END,
        NULL,
        CASE WHEN r_correlated < 0.9 THEN format('corr-%s-%s', run_id, a) END,
        jsonb_build_object(
            'release', format('2026.12.%s', 1 + floor(r_release * 5)::integer),
            'region', (ARRAY['eu-1', 'eu-2', 'us-1'])[1 + floor(r_region * 3)::integer]),
        CASE WHEN r_redaction < 0.02 THEN 1 ELSE 0 END
    FROM failed
    -- Stored in time order, like events that arrive as they happen, so the planner sees realistic statistics.
    ORDER BY occurred_at;

    GET DIAGNOSTICS added = ROW_COUNT;

    -- This run's exception events, read once.
    CREATE TEMP TABLE seed_failures ON COMMIT DROP AS
    SELECT id, source_id, environment, fingerprint, severity, occurred_at, exception_type, exception_location, endpoint
    FROM events
    WHERE source_id = ANY(source_ids) AND client_event_id LIKE 'seed-' || run_id || '-%' AND fingerprint IS NOT NULL;

    -- Incidents as ingestion keeps them (EventStore.UpsertIncidentsSql): a title like IncidentSignature.Title, the
    -- highest severity, the seen period and the count; in key order.
    INSERT INTO incidents AS i (id, source_id, environment, fingerprint, title, exception_type, location, endpoint,
        severity, first_seen_at, last_seen_at, occurrence_count, status, status_version, occurrences_since_review)
    SELECT uuidv7(min(f.occurred_at) - now()), f.source_id, f.environment, f.fingerprint,
        left(regexp_replace(min(f.exception_type), '^.*\.', '') || coalesce(' at ' || min(f.exception_location), '')
            || coalesce(' (' || min(f.endpoint) || ')', ''), 500),
        min(f.exception_type), min(f.exception_location), min(f.endpoint), max(f.severity),
        min(f.occurred_at), max(f.occurred_at), count(*), 0, 1, 0
    FROM seed_failures AS f
    GROUP BY f.source_id, f.environment, f.fingerprint
    ORDER BY f.source_id, f.environment, f.fingerprint
    ON CONFLICT (source_id, environment, fingerprint) DO UPDATE SET
        severity = GREATEST(i.severity, excluded.severity),
        first_seen_at = LEAST(i.first_seen_at, excluded.first_seen_at),
        last_seen_at = GREATEST(i.last_seen_at, excluded.last_seen_at),
        occurrence_count = i.occurrence_count + excluded.occurrence_count;

    -- Occurrences after a review count since that review (an incident someone reviewed after an earlier run).
    UPDATE incidents AS i
    SET occurrences_since_review = i.occurrences_since_review + later.count
    FROM (
        SELECT f.source_id, f.environment, f.fingerprint, count(*) AS count
        FROM seed_failures AS f
        JOIN incidents AS reviewed ON reviewed.source_id = f.source_id AND reviewed.environment = f.environment
            AND reviewed.fingerprint = f.fingerprint
        WHERE f.occurred_at > reviewed.last_reviewed_at
        GROUP BY f.source_id, f.environment, f.fingerprint
    ) AS later
    WHERE i.source_id = later.source_id AND i.environment = later.environment AND i.fingerprint = later.fingerprint;

    UPDATE events AS e
    SET incident_id = i.id
    FROM seed_failures AS f
    JOIN incidents AS i ON i.source_id = f.source_id AND i.environment = f.environment AND i.fingerprint = f.fingerprint
    WHERE e.id = f.id;

    RAISE NOTICE 'Added % events over the last % days to the seed sources (run %), grouped into % incidents.',
        added, day_count, run_id, (SELECT count(DISTINCT (source_id, environment, fingerprint)) FROM seed_failures);
END
$seed$;
