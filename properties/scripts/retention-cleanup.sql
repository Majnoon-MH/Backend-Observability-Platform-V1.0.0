-- Controlled cleanup of records past their retention period (docs/DATA-RETENTION.md, D-062).
--
-- Run it by hand, as the database owner (the application role may not delete), in a quiet moment:
--   psql "host=<host> dbname=observability user=observability" -v ON_ERROR_STOP=1 -f properties/scripts/retention-cleanup.sql
--
-- 1. Fill in who approved the cleanup, and any legal holds, below. Change the periods only together with the policy.
-- 2. Run it as it is: it ends with ROLLBACK, so it only shows what it would remove.
-- 3. If the numbers are right and a tested backup exists, change ROLLBACK in the last line to COMMIT and run it again.

BEGIN;
SET LOCAL lock_timeout = '10s';

CREATE TEMPORARY TABLE retention_run ON COMMIT DROP AS
SELECT ''                          AS approved_by, -- the name of the person who approved this cleanup
       now() - interval '90 days'  AS events_before,
       now() - interval '400 days' AS incidents_before,
       now() - interval '7 years'  AS audit_before;

-- Legal holds: sources whose records must be kept for now, whatever their age.
CREATE TEMPORARY TABLE retention_holds (source_id uuid PRIMARY KEY, reason text NOT NULL) ON COMMIT DROP;
-- INSERT INTO retention_holds VALUES ('00000000-0000-0000-0000-000000000000', 'Case 2027-014');

DO $$
BEGIN
    IF EXISTS (SELECT FROM retention_run WHERE btrim(approved_by) = '') THEN
        RAISE EXCEPTION 'Fill in approved_by: every cleanup needs a responsible person';
    END IF;
    IF EXISTS (SELECT FROM retention_holds AS h WHERE NOT EXISTS (SELECT FROM sources AS s WHERE s.id = h.source_id)) THEN
        RAISE EXCEPTION 'A legal hold names a source that does not exist';
    END IF;
END;
$$;

CREATE TEMPORARY TABLE retention_result (records text PRIMARY KEY, removed bigint NOT NULL) ON COMMIT DROP;

-- Events. Their incident keeps its counts and dates.
WITH removed AS (
    DELETE FROM events AS e
    USING retention_run AS r
    WHERE e.occurred_at < r.events_before
      AND NOT EXISTS (SELECT FROM retention_holds AS h WHERE h.source_id = e.source_id)
    RETURNING 1)
INSERT INTO retention_result SELECT 'events', count(*) FROM removed;

-- Incidents nobody has seen for the whole period, with their review history (the audit log keeps who decided what).
-- Locking them first keeps a new occurrence from reviving one halfway.
CREATE TEMPORARY TABLE retention_incidents (id uuid PRIMARY KEY) ON COMMIT DROP;
INSERT INTO retention_incidents
SELECT i.id
FROM incidents AS i
CROSS JOIN retention_run AS r
WHERE i.last_seen_at < r.incidents_before
  AND NOT EXISTS (SELECT FROM retention_holds AS h WHERE h.source_id = i.source_id)
  AND NOT EXISTS (SELECT FROM events AS e WHERE e.incident_id = i.id)
FOR UPDATE OF i;

ALTER TABLE incident_status_changes DISABLE TRIGGER incident_status_changes_append_only;
WITH removed AS (
    DELETE FROM incident_status_changes AS c USING retention_incidents AS i WHERE c.incident_id = i.id RETURNING 1)
INSERT INTO retention_result SELECT 'incidentStatusChanges', count(*) FROM removed;
ALTER TABLE incident_status_changes ENABLE TRIGGER incident_status_changes_append_only;

WITH removed AS (
    DELETE FROM incidents AS i USING retention_incidents AS r WHERE i.id = r.id RETURNING 1)
INSERT INTO retention_result SELECT 'incidents', count(*) FROM removed;

-- Audit and security records. They don't belong to one source, so any legal hold keeps all of them.
ALTER TABLE audit_log DISABLE TRIGGER audit_log_append_only;
WITH removed AS (
    DELETE FROM audit_log AS a
    USING retention_run AS r
    WHERE a.occurred_at < r.audit_before
      AND NOT EXISTS (SELECT FROM retention_holds)
    RETURNING 1)
INSERT INTO retention_result SELECT 'auditRecords', count(*) FROM removed;
ALTER TABLE audit_log ENABLE TRIGGER audit_log_append_only;

-- The cleanup is audited in the same transaction: category Administration (1), actor System (2), outcome Success (0).
INSERT INTO audit_log (id, occurred_at, category, action, actor_type, actor_display, after, note, outcome, occurrence_count)
SELECT uuidv7(), now(), 1, 'retention.cleanup', 2, 'system',
       (SELECT jsonb_object_agg(records, removed) FROM retention_result)
           || jsonb_build_object('legalHolds', (SELECT count(*) FROM retention_holds)),
       'Approved by ' || left(btrim(approved_by), 200) || ', run as database role ' || session_user,
       0, 1
FROM retention_run;

SELECT records, removed FROM retention_result ORDER BY records;

ROLLBACK;
