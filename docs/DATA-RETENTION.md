# Data retention

How long the platform keeps each kind of data, why, and how it is removed. Spec: Features §7 S8, acceptance outcome AC-22, decision [D-062](DECISIONS.md).

**Status.** The periods below are the platform's defaults, chosen by Claude from the recommended option of P-001. **The product owner should confirm them with whoever answers for legal and privacy questions before production.** Nothing is deleted automatically: cleanup is a controlled procedure that a person runs (§3). Scheduled cleanup is a later enhancement (spec P3).

## 1. Policy

| Data | Table | Kept for | Why this long |
|---|---|---|---|
| Events, with exception details and attributes | `events` | **90 days** after the event happened | Investigations look at recent failures; events are the largest and most sensitive data |
| Counts of events per source, hour, severity and failing endpoint | `event_hourly_counts` | As long as the events they count | Make the summary fast; database triggers subtract an event the moment it is deleted (D-067) |
| Counts of events per source, hour and range of duration | `event_hourly_durations` | As long as the events they count | The same |
| Incidents, with their counts and dates | `incidents` | **400 days** after the incident was last seen | A yearly pattern stays visible, and a returning problem finds its earlier review |
| Review history of an incident (who, when, note) | `incident_status_changes` | As long as its incident | It explains the incident; the audit log keeps every status change longer |
| Audit records and security records | `audit_log` | **7 years** | Accountability for access and administration outlives the operational data |
| Sources | `sources` | As long as the platform runs | Events, incidents and audit records refer to them; disable or revoke a source instead |
| API keys (only a hash of the secret, never the key) | `source_api_keys` | As long as their source | Shows which key was valid when; revoked and expired keys can't be used |
| People: name, e-mail address, sign-in identity | `platform_users` | As long as the platform runs | Reviews and audit records refer to them; disable the person instead (§4) |
| Roles of a person | `user_roles` | Until they are changed | Current state only; changes are in the audit log |
| Source access of a person | `user_source_access` | Until it is changed | Current state only; changes are in the audit log |

A unit test fails when the database has a table that is missing here, and when a period differs from the one in the cleanup script.

**Outside the database**

| Data | Where | Recommended |
|---|---|---|
| Application logs | The host's log system | 30 days. They hold no payloads, tokens or keys, but client addresses can appear in the logs of the reverse proxy |
| Database backups | Encrypted, access limited to the people who may restore | At most 35 days, so deleted data also leaves the backups soon |
| Accounts, sign-in events, second factors | Keycloak | Set in Keycloak: account events 90 days |
| Cached summaries | Memory of the API | 30 seconds (`Metrics:CacheSeconds`); counts only |

## 2. What the periods mean in practice

- An event is counted from `occurred_at`, which can be up to 7 days before it was received.
- When an incident's events are gone, the incident still shows its true number of occurrences and its first and last date, but its list of events is shorter or empty.
- Secrets and card numbers are removed **before** an event is stored, so retention never has to protect against them. Free text (messages, stack traces, attributes) can still contain personal data that no rule recognizes, which is the main reason for the short period.
- Metrics are computed from stored events, so they can't look back further than the events do.

## 3. Controlled cleanup

`properties/scripts/retention-cleanup.sql` removes what is past its period. It is deliberately manual:

- **Only the database owner can run it.** The application's role has no permission to delete events, incidents or history, and `audit_log` and `incident_status_changes` are append-only even for the owner. The script lifts that protection only inside its own transaction and puts it back before it commits.
- **It rehearses by default.** As delivered it ends with `ROLLBACK`: it shows the numbers and changes nothing.
- **Someone is responsible.** It refuses to run without the name of the person who approved it.
- **It is recorded.** The audit log gets a `retention.cleanup` entry, in the same transaction, with who approved it and how much was removed. It can be found with `GET /api/v1/audit?action=retention.cleanup`.

Do it once a month, in a quiet moment (writing to the audit log waits while the script runs):

1. Make sure that a backup exists and that restoring it has been tried.
2. Ask whether any legal hold applies (below).
3. In a copy of the script, fill in `approved_by` and the holds. Run it as the owner and check the numbers:
   `psql "host=<host> dbname=observability user=observability" -v ON_ERROR_STOP=1 -f retention-cleanup.sql`
4. Change `ROLLBACK` in the last line to `COMMIT`, and run it again.

The first cleanup of a large database removes many rows at once and can take minutes. If that is too long, start with a longer period in the copy and shorten it step by step.

**Legal holds.** When records must be kept for a dispute, an investigation or an authority, add the source to `retention_holds` in the script, with the reason. Its events and incidents stay, whatever their age. Audit records don't belong to one source, so any hold keeps the whole audit log. A hold on everything means: don't run the cleanup. Keep a list of the active holds outside the platform, with who asked for each and when it ends.

Integration tests run this script against PostgreSQL: the rehearsal changes nothing, each period is exact, holds work, the history tables are append-only again afterwards, and the application's role can't run it.

**Changing a period:** change it in the policy above, in the script and in DECISIONS (a new entry), together.

## 4. Requests from people

- **What is stored about someone who signs in:** name, e-mail address and sign-in identity, roles, source access, when they were last seen, and what they did (audit log, review history).
- **Correction:** name and e-mail address come from Keycloak and are updated at the next sign-in.
- **Leaving:** disable the person in the platform and in Keycloak. Their name stays in the audit log and review history for the periods above, because those records must say who acted.
- **Erasure, or personal data that was reported inside an event:** the platform has no function for it. The database owner removes or overwrites the rows by hand, after the product owner has decided that no other duty requires keeping them, and notes it with the cleanup records.
