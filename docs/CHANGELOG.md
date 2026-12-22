# Changelog

What each version brings and what an operator must know before installing it. Newest first. Versions follow [Semantic Versioning](https://semver.org): the API contract ([api/openapi.json](api/openapi.json)) changes incompatibly only with a new major version.

## 1.0.0 (2026-12-22)

The first release: the complete MVP of [Features.md](Features.md). All 22 acceptance outcomes have a passing test ([TESTING.md §7](TESTING.md#7-acceptance-traceability-featuresmd-11)).

**What it does**

- **Collects events** from backend applications in batches of up to 500, each application with its own API key. Resending is harmless, and one bad event doesn't refuse the rest. Recognized secrets are removed and e-mail addresses masked before anything is stored.
- **Finds events** by period, severity, endpoint, source, error category or correlation ID, newest or longest first, with the details of each.
- **Groups repeated exceptions into incidents** and gives them a review workflow with notes and history.
- **Summarizes** a period: counts by severity, the endpoints that fail most, the 95th percentile of durations.
- **Controls access** by role and by source. People sign in through Keycloak; administrative changes need a second factor.
- **Records** every administrative change, and refused requests counted per minute, in an audit log that nobody can change through the application.

**Installing it**

- Follow [OPERATIONS.md §6](OPERATIONS.md#6-production-on-one-server-d-065): Docker Compose on one Linux VM with a TLS proxy, Keycloak and PostgreSQL 18.
- The API doesn't start with an unencrypted database connection unless `Database__RequireTls=false` is set, which the delivered stack does because its database is on an internal network of the same host.
- **Confirm the retention periods with legal before production:** events 90 days, incidents 400 days, audit records 7 years ([DATA-RETENTION.md](DATA-RETENTION.md)). Nothing is deleted automatically; an operator runs the cleanup script.

- Measured with 10 million events in 30 days on a small machine (2 CPUs, 3 GB): 95% of the searches and 30-day summaries answered within half a second, more than 5,000 events per second received ([ARCHITECTURE.md §11](ARCHITECTURE.md#11-initial-non-functional-targets)).

**Known limits** ([ARCHITECTURE.md §12](ARCHITECTURE.md#12-known-limitations-and-scaling-path))

- One API instance: rate limits and the summary cache are in memory.
- Failed sign-ins are visible only in Keycloak.
- There is no web interface yet; it is a separate project that builds on [hand-off.md](hand-off.md).
