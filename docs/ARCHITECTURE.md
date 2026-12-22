# Architecture

> **Status: design, implemented step by step.** Built in Step 1: the solution structure and dependency rule (§4), the error format, correlation ID and security headers (§8), and the cross-cutting baseline in §10 (validated options, logging, OpenTelemetry, health, global exception handler). Everything else is still design. Each section names the roadmap step that builds it. Decisions referenced as `D-xxx` are explained in [DECISIONS.md](DECISIONS.md), and product rules come from [Features.md](Features.md) (`F1`…`F8`, `S1`…`S10`, `P1`…`P6`).

## 1. Quality goals that drive the design

| Quality goal (spec) | Design response |
|---|---|
| Never lose valid events, never duplicate them (F1, Goal 7) | Per-event validation; commit before acknowledging; idempotent inserts (D-010, D-011) |
| Security and privacy by default (S1–S10) | OIDC + permission catalog + record-level scope (D-001, D-013); sanitize before storing (D-016); append-only audit (D-017) |
| Fast investigation (F3) | Indexed time-range queries, read projections, bounded paging (D-009, D-019) |
| Reduce noise (F4) | Deterministic fingerprints; concurrency-safe incident upserts (D-014, D-015) |
| Focused and understandable (Goal 8) | One deployable, four layers, few dependencies (D-006, D-020) |
| Verifiable | Ports and adapters, `TimeProvider`, real PostgreSQL in tests, coverage gates (D-021) |

## 2. System context

```mermaid
flowchart LR
    apps["Backend applications<br/>(Ingestion Clients)"] -- "HTTPS + API key<br/>POST /api/v1/ingest/events" --> api
    people["People<br/>Operator, Auditor,<br/>Administrator, Super Admin"] -- "OIDC sign-in + MFA" --> idp["Keycloak<br/>(OIDC provider)"]
    people -- "front-end (P1, separate agent)<br/>HTTPS + Bearer JWT" --> api["Observability Platform API<br/>ASP.NET Core / .NET 10"]
    api -- "token signature keys (JWKS)" --> idp
    api -- "SQL over TLS" --> db[("PostgreSQL 18")]
```

- **Ingestion Clients** are approved backend applications. They authenticate with a per-source API key (D-012) and can only submit events.
- **People** sign in at Keycloak and call the API with short-lived JWTs. The platform decides what they may do: roles, permissions, source scope, and disabled status (D-001, D-013).
- The web dashboard (P1) is built by a separate agent against this API (see `hand-off.md`, written after ROADMAP approval).

## 3. Deployment view

```mermaid
flowchart TB
    subgraph host["Self-hosted environment (Docker Compose)"]
        proxy["proxy container (Traefik)<br/>TLS, limit per client address"]
        api["api container<br/>non-root, chiseled runtime"]
        kc["keycloak container<br/>realm: observability"]
        pg[("postgres container<br/>databases: observability, keycloak")]
    end
    proxy --> api
    proxy --> kc
    api -- "signing keys, HTTPS" --> proxy
    api --> pg
    kc --> pg
```

- **Production** is the same set of containers on one Linux VM behind Traefik, the only published service (D-065, `properties/docker/production/`, [OPERATIONS §6](OPERATIONS.md)). PostgreSQL is on an internal network.
- In development and tests, Compose (`properties/docker/compose.yaml`) runs PostgreSQL, Keycloak (with a realm import) and the API. Test suites start their own containers with Testcontainers.
- **Two database roles (D-030).** The API connects as `observability_app` (`ConnectionStrings:Platform`), which has only the table privileges in §6.3: no DDL, no `DELETE` outside the role and scope link tables, and only `INSERT, SELECT` on the append-only tables. Migrations run as the schema owner `observability` (`ConnectionStrings:PlatformMigrations`, used once at startup and not pooled), or in production as the idempotent script applied by an operator (D-023, [OPERATIONS.md](OPERATIONS.md)). Only these two roles may connect to the platform database.
- **The API holds no state.** All state is in PostgreSQL. Rate-limit counters and caches are in memory, so one instance is the MVP assumption (§12).

## 4. Solution structure

```text
src/
  ObservabilityPlatform.Domain/          entities, value objects, domain rules (no dependencies)
  ObservabilityPlatform.Application/     use cases per feature, ports, validation, sanitization
  ObservabilityPlatform.Infrastructure/  EF Core, SQL, migrations, key hashing, caching, adapters
  ObservabilityPlatform.Contracts/       HTTP request/response models (no dependencies)
  ObservabilityPlatform.Api/             host: endpoints, authN/Z, middleware, OpenAPI
tests/
  ObservabilityPlatform.Testing/         shared test kit: builders, containers, test token issuer
  ObservabilityPlatform.UnitTests/       + architecture tests
  ObservabilityPlatform.IntegrationTests/
  ObservabilityPlatform.FunctionalTests/
  ObservabilityPlatform.E2ETests/
  ObservabilityPlatform.SmokeTests/
properties/docker/
  Dockerfile                             API image (build context = repository root)
  compose.yaml                           API + PostgreSQL + Keycloak for development
  production/                            the production stack: Traefik, API, Keycloak, PostgreSQL, backup (D-065)
```

**Dependency rule** (checked by architecture tests):

```mermaid
flowchart LR
    Api --> Infrastructure
    Api --> Application
    Api --> Contracts
    Infrastructure --> Application
    Application --> Domain
    Application --> Contracts
```

- `Domain` depends on nothing. `Contracts` depends on nothing.
- `Application` defines **ports** (interfaces) such as `IEventWriter`, `IIncidentRepository`, `IAuditTrail`, `IUnitOfWork` and `ICurrentActor`. `Infrastructure` implements them.
- Query handlers may return `Contracts` DTOs directly (CQRS-lite, D-009). Domain types never leak into `Contracts`.
- **Feature slices.** Inside `Application` and `Api`, folders are named after features (`Ingestion`, `Events`, `Incidents`, `Metrics`, `Administration`, `Audit`, `Identity`), with one folder per use case: command or query, handler, validator. Handlers are plain classes injected into Minimal API endpoints. There is no mediator library (D-020).

## 5. Domain model

| Concept (spec) | Model | Key rules |
|---|---|---|
| Event | `Event` (immutable once stored) | Belongs to exactly one source; identified by `(sourceId, eventId)`; severity required; optional request and exception parts |
| Severity | enum `Information`, `Warning`, `Error`, `Critical` | Ordered; "error" means `Error` or `Critical` |
| Error category | enum `Validation`, `Database`, `Timeout`, `ExternalService`, `Authentication`, `Authorization`, `NotFound`, `Conflict`, `RateLimited`, `Internal`, `Other` | Unknown input values are stored as `Other` with a warning in the per-event result |
| Endpoint | value object `"METHOD /path/template"` or operation name | Normalized (§7.3), at most 300 characters |
| Correlation ID | value object | At most 128 characters; exact-match search |
| Incident | aggregate `Incident` | Key `(sourceId, environment, fingerprint)`; `firstSeen ≤ lastSeen`; `occurrenceCount ≥ 1`; severity is the highest observed; status machine below |
| Incident signature | value object `Fingerprint` | SHA-256 of normalized type, location and endpoint (D-014) |
| Review status | enum `New`, `Reviewed`, `Muted`, `Reopened` | Transition table (D-002); every change creates an `IncidentStatusChange` and an audit entry |
| Application / Source | aggregate `Source` with `SourceApiKey` children | Statuses `Active` ⇄ `Disabled` → `Revoked` (terminal) |
| User | aggregate `PlatformUser` | `(issuer, subject)` identity; roles; source scope; `Active` or `Disabled` |
| Audit history | `AuditEntry` (immutable) | Append-only; category `Incident`, `Administration` or `Security` |
| Summary metric | read model only | Always tied to an explicit period |

```mermaid
stateDiagram-v2
    [*] --> New: first occurrence
    New --> Reviewed
    New --> Muted
    Reviewed --> Muted
    Reviewed --> Reopened
    Muted --> Reviewed
    Muted --> Reopened
    Reopened --> Reviewed
    Reopened --> Muted
```

**Text rules.** Free text from outside (event message and attribute values, exception type, message, stack trace and location, operation names, notes, profile and audit text) is made *storable* when it enters the domain: U+0000, which PostgreSQL can't store, and lone UTF-16 surrogates, which its driver refuses, each become U+FFFD. The length doesn't change, so one bad character never fails a whole batch. Identifying text (event ID, correlation ID, environment, source name, OIDC issuer and subject) is validated strictly instead. Values cut to a maximum length never split a surrogate pair. Event attributes are a flat object of strings (at most 32 keys of `[A-Za-z0-9_.-]{1,64}`, values up to 1,000 characters; D-032).

When an incident that has been reviewed receives a new occurrence, its status **doesn't change** (D-002). Instead, `occurrencesSinceReview` grows when the occurrence's `occurredAt` is after `lastReviewedAt`.

```mermaid
stateDiagram-v2
    [*] --> Active: registered by an Administrator
    Active --> Disabled
    Disabled --> Active
    Active --> Revoked
    Disabled --> Revoked
    Revoked --> [*]
```

## 6. Data model (PostgreSQL)

All timestamps are `timestamptz` (UTC). Primary keys are UUIDv7, generated by the application. Enums are stored as `smallint`. The schema is the initial migration `InitialSchema` (Step 2) plus `EventSearchIndexes` (Step 5); the event indexes were checked with `EXPLAIN ANALYZE` on 1,000,000 events (§6.1, D-050).

### 6.1 Tables

| Table | Purpose | Key columns and constraints |
|---|---|---|
| `sources` | Approved applications | `id`, `name`, `name_key` (generated `lower(name)`, **unique**: names are unique ignoring case), `description`, `status`, `created_at/by`, `status_changed_at/by` |
| `source_api_keys` | Credentials per source | `id`, `source_id` FK, `key_id` (unique, public part), `secret_hash` (exactly 32 bytes), `label`, `created_at/by`, `expires_at`, `revoked_at/by` (both set or both null), `last_used_at` |
| `events` | Stored occurrences | `id`, `source_id` FK, `client_event_id`, **`UNIQUE (source_id, client_event_id)`**, `occurred_at`, `received_at`, `severity`, `environment` (`''` when none), `endpoint`, `http_status` (100–599), `duration_ms` (finite, ≥ 0), `message`, `error_category`, `exception_type`, `exception_message`, `exception_stack`, `exception_location`, `fingerprint` (set exactly when there is an exception), `incident_id` FK (only with a fingerprint), `correlation_id`, `attributes jsonb`, `redaction_count`, `duration_sort` (stored generated `COALESCE(duration_ms, -1)`: the `Longest` sort key, D-050) |
| `event_hourly_counts` | Events per source, hour (UTC), severity and, for Error and Critical, endpoint (D-067). Written only by triggers on `events` | PK `(source_id, hour, severity, endpoint)`, `endpoint` (`''` when there is none or it isn't split), `event_count ≥ 1` |
| `event_hourly_durations` | Events per source, hour and range of duration (D-067). Written only by triggers on `events` | PK `(source_id, hour, bucket)`, `bucket` (position in `event_duration_bounds()`), `event_count ≥ 1` |
| `incidents` | Grouped failures | `id`, `source_id` FK, `environment`, `fingerprint`, **`UNIQUE (source_id, environment, fingerprint)`**, `title`, `exception_type`, `location`, `endpoint`, `severity`, `first_seen_at ≤ last_seen_at`, `occurrence_count ≥ 1`, `status`, `status_version ≥ 1` (concurrency token), `status_changed_at/by`, `last_reviewed_at`, `0 ≤ occurrences_since_review ≤ occurrence_count` |
| `incident_status_changes` | Status history shown in the product (append-only, §6.4) | `id`, `incident_id` FK, `from_status ≠ to_status`, `changed_at`, `changed_by_user_id`, `changed_by_display`, `note` |
| `platform_users` | People known to the platform | `id`, `issuer`, `subject`, **`UNIQUE (issuer, subject)`**, `email`, `display_name`, `status`, `all_sources`, `created_at`, `last_seen_at`, `status_changed_at/by` |
| `user_roles` | Role assignments | PK `(user_id, role)` |
| `user_source_access` | Explicit source scope | PK `(user_id, source_id)`, `source_id` FK |
| `audit_log` | Append-only audit and security record (§6.4) | `id`, `occurred_at`, `category`, `action`, `actor_type` (`User`, `Source`, `System`, `Anonymous`), `actor_id`, `actor_display`, `target_type`, `target_id`, `before jsonb`, `after jsonb`, `note`, `outcome`, `correlation_id`, `client_ip inet`, `occurrence_count ≥ 1` (security failures aggregated per minute, §9.6) |

**Indexes** (events tuned in Step 5, D-050; the others are checked in the step that first queries them):
- `events` (since Step 10, D-068, each filter index also holds the other filters and the sort keys as `INCLUDE` columns, so combined filters never read events that don't match):
  - time: `(occurred_at DESC, id DESC) INCLUDE (source_id)` and `(source_id, occurred_at DESC, id DESC)`;
  - filters: `(endpoint, occurred_at DESC) WHERE endpoint IS NOT NULL`, `(error_category, occurred_at DESC) WHERE error_category IS NOT NULL`, `(severity, occurred_at DESC) WHERE severity >= 1` (listing Information, most of the events, is fast through the time index);
  - longest first: `(duration_sort DESC, occurred_at DESC, id DESC)`;
  - `(correlation_id) WHERE correlation_id IS NOT NULL`, `(incident_id, occurred_at DESC) WHERE incident_id IS NOT NULL`.
- `incidents`: `(last_seen_at DESC)`, `(status, last_seen_at DESC)`, `(source_id, last_seen_at DESC)`.
- `incident_status_changes`: `(incident_id, changed_at DESC)`.
- `audit_log`: `(occurred_at DESC)`, `(category, occurred_at DESC)`, `(target_type, target_id, occurred_at DESC) WHERE target_id IS NOT NULL`, `(actor_id, occurred_at DESC) WHERE actor_id IS NOT NULL`.
- Foreign keys that no other index covers: `source_api_keys (source_id)`, `user_source_access (source_id)`.

**Measured event searches (Step 5, D-050).** `EXPLAIN (ANALYZE, BUFFERS)` on the Compose database with 1,002,003 seeded events over 30 days (`seed.ps1`, D-049; `events` 613 MB with indexes), PostgreSQL 18 in Docker Desktop (2 CPUs, 2.8 GiB), warm cache, one run each, so the times are indicative. "Before" is the Step 2 schema with uncapped counts; "after" adds the Step 5 indexes and the capped count (D-051).

| Search | Before | After | Plan after |
|---|---|---|---|
| Default page (24 h, newest) | 1.7 ms | 1.3 ms | `ix_events_occurred_at_id` |
| Default count (24 h) | 6.8 ms | 13.9 ms | index-only `ix_events_severity_occurred_at` (skip scan), capped |
| Errors and criticals, page (24 h / 30 days) | 0.2 ms / – | 1.0 ms / 0.2 ms | `ix_events_occurred_at_id` |
| Errors and criticals, count (24 h / 30 days) | 9.6 ms / **781 ms** (sequential scan) | 8.6 ms / 11.6 ms | index-only `ix_events_severity_occurred_at`, capped (43 ms uncapped) |
| Criticals only over 30 days, page / count | – | 5.0 ms / 16.3 ms | `ix_events_occurred_at_id` / index-only severity index |
| Database errors over 30 days, page / count | – | 0.9 ms / 29.7 ms | `ix_events_occurred_at_id` / index-only `ix_events_error_category_occurred_at` |
| Newest page / count (30 days) | 0.07 ms / **466 ms** | 0.08 ms / 7.0 ms | index-only `ix_events_occurred_at_id` / severity index, capped |
| Busy endpoint (7 % of events) over 30 days, page / count | 0.19 ms / 15.5 ms | 0.20 ms / 32.2 ms | `ix_events_occurred_at_id` / index-only `ix_events_endpoint_occurred_at` |
| Correlation ID over 30 days | 0.19 ms | 1.2 ms | `ix_events_correlation_id` |
| One source, page (24 h) / two sources, count (30 days) | 0.14 ms / – | 0.13 ms / 16.6 ms | `ix_events_occurred_at_id` / index-only `ix_events_source_id_occurred_at` |
| Longest first (24 h / 30 days) | 19.9 ms / **2,887 ms** (sequential scan + sort) | 3.8 ms / 0.08 ms | index-only `ix_events_duration_sort_occurred_at_id` |
| Deepest page (offset 9,950, 30 days) | 2.0 ms | 4.5 ms | index-only `ix_events_occurred_at_id` |
| Details by ID (with the source name) | < 1 ms | 0.23 ms | `pk_events` |

**Measured again at 10,000,000 events in 30 days (Step 10, D-068),** over HTTP with `performance.ps1` and with combined filters, same PC. Before, single filters took 13 to 275 ms, but combinations read every candidate event: a category and a source 1.5 to 2.3 s (p95 8 s), an endpoint with a source that never uses it and "longest first" for a category of fast requests more than 30 s (`504`). After: every single filter and combination 25 to 290 ms at the median. The slowest case left is about 1.4 s: the last events of two sources that had been silent for the whole period. The database didn't grow (8.1 GB before, 7.8 GB after), because the severity index no longer lists Information events.

Applying `EventSearchIndexes` to this database took 71 s: adding the stored column rewrites `events` under an exclusive lock (OPERATIONS §1.2). The plan tests (`EventSearchPlanTests`, TESTING §2.1) keep these plans from regressing on a smaller seed.

### 6.2 Naming and constraints

- Every name is lowercase snake_case, set by one convention (`SnakeCaseNamingConvention`): `pk_<table>`, `fk_<table>_<principal>_<columns>`, `ix_<table>_<columns>`, `ux_<table>_<columns>` (unique) and `ck_<table>_<rule>`. A unit test checks every name in the model.
- Every enum column has a `BETWEEN` check over its values, and every domain rule that fits in a row is also a check constraint (listed in §6.1). An integration test gives each check constraint a violating row, and fails when a constraint has no case.
- Foreign keys are `ON DELETE RESTRICT` and exist only for structural links (to `sources`, `incidents`, `platform_users`). The `*_by_user_id` columns have **no** foreign key: history and audit keep who acted, with the display name copied at the time, whatever happens to the user record later.
- SQLSTATEs the application maps (Step 3 onwards, by constraint name): `23505` unique violation, `23514` check violation, `23503` missing referenced row, `23001` delete of a referenced row (`RESTRICT`), `42501` missing privilege.

### 6.3 Database roles and privileges (D-030)

| Table | `observability_app` |
|---|---|
| `sources`, `source_api_keys`, `incidents`, `platform_users` | `SELECT, INSERT, UPDATE` |
| `events` | `SELECT, INSERT`, plus `UPDATE (incident_id)` to link a new event to its incident |
| `incident_status_changes`, `audit_log` | `SELECT, INSERT` (append-only) |
| `event_hourly_counts`, `event_hourly_durations` | `SELECT`. The trigger functions write them as the owner (`SECURITY DEFINER`) |
| `user_roles`, `user_source_access` | `SELECT, INSERT, DELETE` (role and scope changes replace rows) |
| `__EFMigrationsHistory` | `SELECT` (the readiness check compares applied migrations) |

- The schema owner `observability` owns every object and applies migrations. The grants are part of the migrations, so every new table must be granted in the migration that creates it: an integration test compares the privileges on **every** table with this matrix.
- The role `observability_app` must exist before the first migration runs (the migration fails without it). Docker Compose creates both roles and their database in `properties/docker/postgres/init/01-create-databases.sh`, which the E2E tier also runs. Production setup is in [OPERATIONS.md](OPERATIONS.md).
- Integration and functional tests connect as `observability_app` too, so a missing grant fails a test before it reaches a deployment.

### 6.4 Append-only tables (D-017)

`audit_log` and `incident_status_changes` can't be changed or emptied by the application, and not by accident with any role:
- The application role has no `UPDATE`, `DELETE` or `TRUNCATE` privilege on them (error `42501`).
- Statement-level triggers (`BEFORE UPDATE OR DELETE OR TRUNCATE ... FOR EACH STATEMENT`) call `reject_append_only_change()`, which raises `<table> is append-only: <operation> is not allowed` for every role, the owner included, even when no row matches.
- **Limit:** like any owner of a table, the owner role (and a superuser) can still disable or drop these triggers with DDL (`ALTER TABLE … DISABLE TRIGGER`). Deliberate tampering is prevented by keeping the owner's credentials out of the running application in production (D-030: migrations are applied with the script) and by reviewing every migration that touches these tables. Operators can log DDL to keep a trace (OPERATIONS.md §1.1). Retention cleanup (P3) will run through a separate, audited maintenance path.

## 7. Key flows

### 7.1 Event ingestion (F1, S4, S6, Workflow A)

```mermaid
sequenceDiagram
    autonumber
    participant App as Backend app
    participant API as Platform API
    participant DB as PostgreSQL
    App->>API: POST /api/v1/ingest/events with Authorization ApiKey, up to 500 events
    API->>API: Authenticate key (lookup by keyId, constant-time hash check, source Active, key valid)
    API->>API: Per-source rate limit and size limits (429 or 413 on breach)
    API->>API: Validate each event, sanitize, normalize endpoint, fingerprint exceptions
    API->>DB: BEGIN
    API->>DB: INSERT events sorted by eventId ON CONFLICT DO NOTHING RETURNING new ids
    DB->>DB: Trigger adds the new events to the hourly counts, sorted by key
    API->>DB: UPSERT incidents for NEW exception events only, sorted by key, then link those events (one statement)
    API->>DB: COMMIT
    API-->>App: 200 OK with counts and one result per submitted event
```

**Rules**
- The batch is checked as a whole first. An empty batch, more than 500 events, malformed JSON, a body that isn't JSON or an oversized body rejects the **whole request** (`400`, `415` or `413`). After that, every event is judged on its own, and one invalid event never affects the others (F1, D-042).
- Idempotency (D-011): a duplicate, whether already stored or repeated inside the batch, is reported as `Duplicate` and counts as accepted.
- Only **newly stored** events change incident counters and the hourly counts behind the summary (D-067, §7.6), so retries never inflate counts.
- Deadlock safety (D-015): events are inserted in `eventId` order, then the hourly counts and the incidents are upserted, each in key order. The whole transaction is retried on PostgreSQL deadlock or serialization errors (`40P01`, `40001`), which is safe because it is idempotent.
- The source identity comes **only** from the authenticated key. A `source`, `sourceId` or `sourceName` field in the payload is ignored with an `ignored` warning (F7: "One source must not be able to act as another").
- **Incidents (since CP-06, D-054):** one statement per submission, `EventStore.UpsertIncidentsSql`: a CTE of one row per incident key with what this submission adds (count, first and last occurrence, highest severity, title and parts from `IncidentSignature`), `INSERT … ON CONFLICT (source_id, environment, fingerprint) DO UPDATE` in key order (`occurrences_since_review` adds the occurrences after `last_reviewed_at`), and an `UPDATE events SET incident_id` of the new exception events from its `RETURNING`. Exception events stored between CP-04 and CP-06 have no incident (no backfill).

**Contract** (final since CP-04; D-042):

```jsonc
// Request
{
  "events": [
    {
      "eventId": "9f1c2b7e-0d4a-4c8e-9a51-2f0e7c1d3b6a",
      "occurredAt": "2026-12-19T10:15:30.123Z",
      "severity": "Error",
      "environment": "production",
      "endpoint": "POST /api/orders",
      "httpStatus": 500,
      "durationMs": 812.4,
      "message": "Order creation failed",
      "errorCategory": "Database",
      "correlationId": "c0a8012e-7f3b-4d2a",
      "exception": {
        "type": "Npgsql.PostgresException",
        "message": "23505: duplicate key value violates unique constraint",
        "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42",
        "location": "Orders.OrderService.CreateAsync"
      },
      "attributes": { "release": "2026.12.3", "region": "eu-1" }
    }
  ]
}

// Response (200)
{
  "received": 3,
  "accepted": 2,
  "duplicates": 1,
  "rejected": 1,
  "results": [
    { "index": 0, "eventId": "9f1c…", "status": "Accepted",
      "warnings": [ { "field": "message", "code": "redacted", "message": "1 value that looked like a secret or personal data was replaced." } ] },
    { "index": 1, "eventId": "77ab…", "status": "Duplicate" },
    { "index": 2, "eventId": null, "status": "Rejected",
      "errors": [ { "field": "eventId", "code": "required", "message": "eventId is required." } ] }
  ]
}
```

- `status` is `Accepted`, `Duplicate` or `Rejected`; `errors` and `warnings` are left out when empty. `eventId` is echoed when it was valid.
- Error codes: `required`, `invalid-type`, `invalid-value`. Warning codes: `redacted` (a value was replaced), `ignored` (a `source*` field), `not-allowed` (attribute not on the allowlist, dropped), `unrecognized` (unknown `errorCategory`, stored as `Other`). `field` is the JSON path, such as `exception.message` or `attributes.db_password`.
- Field names match ignoring case; a field given twice is an error; other unknown fields are ignored. `occurredAt` needs an explicit offset (`Z` or `±hh:mm`).

### 7.2 Incident fingerprint (F4, D-014)

```text
normalizedType     = exception.type without assembly qualification (", Assembly, Version=..."), generic
                     arity (List`1 -> List), generic arguments ([[...]], <...>), whitespace and "|";
                     at most 256 characters; "-" when nothing is left
normalizedLocation = exception.location, or else the first "at ..." frame of exception.stackTrace, with
                     parameter lists, line numbers, file paths, IL offsets, addresses, generic arguments
                     and compiler-generated names removed (<CreateAsync>d__12.MoveNext -> CreateAsync,
                     <Main>b__0_1 -> Main, <Outer>g__Local|0_0 -> Outer.Local); "-" when absent
normalizedEndpoint = normalized endpoint (7.3), or "-" when absent
fingerprint        = lowercase hex SHA-256( UTF-8( normalizedType + "|" + normalizedLocation + "|" + normalizedEndpoint ) )
incident key       = (source_id, environment or "", fingerprint)
title              = "<short type> at <location> (<endpoint>)", missing parts left out, at most 500 characters
```

- The location is normalized to a fixed point, so normalizing twice gives the same value (property-tested), and changing only line numbers or file paths never changes the fingerprint. Input is cut to 1,024 characters before the work and the result is at most 300, which bounds the cost per event (S6).
- .NET, Java and Node.js frames are understood. For other stack formats, sources should send `exception.location`.

### 7.3 Endpoint normalization

- `"post /api/Orders/123?x=1"` becomes `"POST /api/orders/{id}"`; `"GET https://shop.example/api/Orders/42 HTTP/1.1"` becomes `"GET /api/orders/{id}"`.
- **A request** is a path (`/…`) or an absolute `http(s)` URL, optionally after one word of letters (up to 20) taken as the method and uppercased. Extension methods such as `PROPFIND` are accepted, and anything after the path (like `HTTP/1.1`) is ignored. A URL keeps only its path.
- **Anything else is an operation name**, kept as reported with whitespace collapsed, for example `job:send-invoices`. A URL-like name (`amqp://…`) loses its query and fragment, which often carry credentials.
- In a path, the query string and fragment are removed, repeated and trailing slashes are collapsed, and literal segments are lowercased.
- Segments that look like identifiers become `{id}`: all digits, UUIDs, ULIDs, hex strings of 16+ characters, values containing `@`, and long opaque tokens (20+ URL-safe characters mixing letters and digits). Existing placeholders (`{name}`, `{id:int}`, `{*slug}`, `:name`) are kept.
- Only these are rejected: an empty value, more than 2,048 characters, control characters, or more than 300 characters after normalization. Normalization is idempotent (property-tested).
- This keeps endpoint cardinality low, which matters for incident grouping and "top failing endpoints", and strips IDs and tokens out of URLs (S4).

### 7.4 Incident status change (F5, Workflow C)

1. `POST /api/v1/incidents/{id}/status-changes` with body `{ "status": "Reviewed", "note": "…", "expectedVersion": 3 }`.
2. Requires permission `incidents.change-status`. The incident is loaded **within the caller's source scope**; if it is out of scope, the response is `404`.
3. A missing or unknown `status`, or a missing `expectedVersion`, is `400` before anything is read. The domain then checks the note (at most 1,000 characters), the version (`409 concurrency-conflict` when stale) and the transition table (`409 invalid-status-transition`, also for `New` and for the current status).
4. In one transaction (`IUnitOfWork`), the incident is updated (`status`, `status_version + 1`, `status_changed_*`, and for Reviewed also `last_reviewed_at` with the since-review counter reset), and an `incident_status_changes` row and an `audit_log` entry (`incident.status_changed`, before/after status and version, the note) are inserted. The update is guarded by `status_version` (EF concurrency token), so a second person with the same version gets `409 concurrency-conflict`; ingestion never changes `status_version`, so it never conflicts with a review. A review always writes the reset counter, even when the loaded copy said 0 (D-054).
5. The answer is the updated incident (`IncidentDetails`, with `allowedNextStatuses`).

### 7.5 Event search (F3, D-048, D-051)

1. `EventSearchCriteria.Parse` reads the query parameters and collects **every** problem, each under its parameter (`400 validation-failed`): times need an offset, the period defaults to the last 24 hours and may not exceed 30 days, names are case-insensitive, repeated parameters give several values, at most 50 `sourceId`s, the endpoint is normalized as on ingestion (§7.3), `sort` is `Newest` or `Longest`, paging follows D-019.
2. `SourceFilter` checks the requested sources against the caller's scope (§9.3). An out-of-scope source and an unknown one get the same message, so nothing tells them apart.
3. `EventQueries` builds one filter: the caller's **source scope is always applied** (`WithinScope`), even without a `sourceId` filter; then the half-open period, then each given filter (values of one filter with `= ANY(…)`, filters combined with `AND`).
4. The count reads at most 10,000 matching rows (`count(*)` over `LIMIT 10001`); beyond that `totalCount` is 10,000 and `totalCountCapped` is `true`. The page query orders by `occurred_at DESC, id DESC` (`Newest`) or `duration_sort DESC, occurred_at DESC, id DESC` (`Longest`: events without a duration last), then skips and takes; the source name comes from a correlated subquery.
5. The response echoes the effective period in UTC, including applied defaults, so the period is always visible.

`GET /events/{id}` loads the event within the scope (`404` otherwise) and maps it to `EventDetails`: without `events.read-exception-details`, the exception's message and stack trace are left out and `exceptionDetailsHidden` is `true`.

### 7.6 Summary metrics (F6, D-018, D-057, D-058)

- `MetricsCriteria.Parse` checks the period (default: the 24 hours ending at the **next whole minute**, so requests within a minute share a result; at most 30 days) and the chosen sources; `SourceFilter` checks those against the person's scope.
- **Hourly counts (D-067).** Triggers on `events` count every inserted and deleted event in the same transaction, per source and hour (UTC): by severity and failing endpoint in `event_hourly_counts`, by range of duration in `event_hourly_durations`. Ten million events became about 100,000 rows (15 MB). They can't drift: ingestion, the seed and the retention cleanup all go through the triggers, and the application role can't write the tables.
- `MetricsQueries` splits the period: whole hours come from the counts, the rest (less than an hour at each end) from the events. Everything runs in **one read-only `REPEATABLE READ` transaction** with the same filter (period, scope, chosen sources), so the numbers describe one snapshot: counts by severity; the top 10 endpoints by Error + Critical count (`ORDER BY errors DESC, endpoint COLLATE "C"`); events per range of duration.
- **The 95th percentile is exact**, not an estimate from the ranges: the ranges say between which two values it lies and how many events to skip (`PercentilePosition`), and only that part of the duration index is read, usually 2 to 3% of the events. The result equals PostgreSQL's `percentile_cont(0.95)`.
- `eventsBySeverity` includes every severity, zero-filled. `topFailingEndpoints` lists at most 10 endpoints. `requestDuration.p95Ms` is `null` when no event in the period has a duration.
- The result is kept in `HybridCache` for `Metrics:CacheSeconds` (default 30 s), keyed by the exact period, a hash of the scope and a hash of the chosen sources. `refresh=true` recomputes it and replaces the entry. The response always includes `period`, `generatedAt` (when it was computed) and `fromCache`.
- Wording (F6): names and descriptions describe reported events and never claim availability or health.
- **Measured (Step 10, 10,000,000 events within 30 days, Docker Desktop with 2 CPUs and 3 GB):** a 30-day summary takes 56 ms with warm caches and 0.7 s with cold ones; one source 42 ms and 0.4 s; 24 hours 27 ms and 0.8 s. Counting the events themselves, the version before, took 2.2 s at 1M events and more than a minute at 10M, mostly waiting for the disk, so the request timed out. The results were compared with plain counting at full size and were equal to the last digit.

## 8. API surface (planned, `/api/v1`)

| Area | Method and path | Auth / permission | Step |
|---|---|---|---|
| Ingestion | `POST /ingest/events` | API key (`events.ingest`) | 4 |
| Identity | `GET /me`: profile, roles, permissions, source scope | any signed-in user | 3 |
| Identity | `GET /me/sources`: the sources in the caller's scope (ID, name, status), by name, paged (D-053) | any signed-in user | 5 |
| Events | `GET /events` (filters, sort, paging) | `events.read` | 5 |
| Events | `GET /events/{id}`: exception details only with `events.read-exception-details` | `events.read` | 5 |
| Incidents | `GET /incidents`, `GET /incidents/{id}`, `GET /incidents/{id}/events` | `incidents.read` | 6 |
| Incidents | `GET /incidents/{id}/history` | `incidents.read-history` | 6 |
| Incidents | `POST /incidents/{id}/status-changes` | `incidents.change-status` | 6 |
| Metrics | `GET /metrics/summary` (`from`, `to`, `sourceId`, `refresh`; D-057) | `metrics.read` | 7 |
| Sources | `GET/POST /admin/sources` (list: `status`, `page`, `pageSize`), `GET /admin/sources/{id}`, `POST /admin/sources/{id}/disable`, `/enable`, `/revoke` | `sources.read` / `sources.manage` + MFA | 3 |
| Source keys | `POST /admin/sources/{id}/keys` (secret returned once), `POST /admin/sources/{sourceId}/keys/{id}/revoke` (the key's `id`, not its public `keyId`) | `sources.manage` + MFA | 3 |
| Users | `GET /admin/users`, `GET /admin/users/{id}`, `PUT /admin/users/{id}/roles`, `PUT /admin/users/{id}/source-access`, `POST /admin/users/{id}/disable`, `/enable` | `users.read` / `users.manage` (+ `users.manage-privileged` for admin roles) + MFA | 8 |
| Audit | `GET /audit` (`from`, `to`, `category`, `action`, `actorId`, `targetType`, `targetId`, paging; D-061) | `audit.read` | 8 |
| Security | `GET /security/activity` (`from`, `to`, `action`, paging: totals per kind, busiest callers and addresses, entries; D-061) | `security-events.read` | 8 |
| Health | `GET /health/live`, `GET /health/ready` (outside `/api/v1`, anonymous, no details) | none | 1 |
| Docs | `GET /openapi/v1.json`, `/scalar` (Development only, unless configured) | none | 1 |

**Conventions** (binding for the front-end, finalized in `hand-off.md`)
- JSON uses camelCase. Enums are PascalCase strings, case-insensitive on input. Timestamps are ISO-8601 UTC, durations are in milliseconds (`durationMs`), and IDs are UUID strings.
- **Errors** are RFC 9457 ProblemDetails with `type` = `urn:observability:problem:<code>`, the same value in an extension member `code`, plus `title`, `status`, a safe `detail`, `traceId`, `correlationId`, and, for validation failures, `errors: { field: [messages] }`. Codes: `validation-failed`, `bad-request`, `unauthorized`, `forbidden`, `mfa-required`, `account-disabled`, `not-found`, `method-not-allowed`, `conflict`, `concurrency-conflict`, `invalid-status-transition`, `payload-too-large`, `unsupported-media-type`, `rate-limited`, `internal-error`, `service-unavailable`, `timeout`.
- **Paging:** `page` (1-based) and `pageSize` (1–200, default 50) produce `{ items, page, pageSize, totalCount, totalPages }`, with a depth cap of 10,000 (D-019). Event search also returns `totalCountCapped`: its count stops at 10,000 (D-051).
- **Periods:** `from` and `to` (half-open `[from, to)`). Defaults and maximums are per endpoint, and responses echo `period`.
- **Rate limits:** `429` with `Retry-After`. **Correlation:** `X-Correlation-ID` is echoed on responses, and `traceId` appears in errors.
- **Schemes are not interchangeable.** User endpoints accept only `Bearer` JWTs, and ingestion accepts only `ApiKey`.

## 9. Security architecture

### 9.1 Authentication
- **People (D-001, D-041):** JWT bearer validation against the Keycloak realm checks issuer (`Authentication:Authority`), audience (`observability-api`), signature (JWKS, read from the authority or from an internal `MetadataAddress`) and lifetime (clock skew of 30 s or less). Access tokens are short-lived (5 min, set in Keycloak). On the first valid request, a `platform_users` row is provisioned **without roles**, so access is denied by default; profile changes and the last-seen time are saved at most once a minute. A token without a subject, or a rejected token, gets `401 unauthorized` with a plain `WWW-Authenticate: Bearer`. Disabled users get `403 account-disabled` on every request, even with a valid token. Sign-out is the OIDC end-session flow at Keycloak, combined with the short token lifetime.
- **Sources (D-012):** `Authorization: ApiKey obs_<keyId>_<secret>` (key ID: 16 letters or digits; secret: 43 base64url characters, 256 bits). The key is looked up by `keyId` on every request (no cache, so a revocation applies at once), then `SHA-256(secret)` is compared in constant time. Malformed, unknown, wrong-secret, revoked and expired keys and disabled or revoked sources all return the **same** `401` with `WWW-Authenticate: ApiKey` (no enumeration); only the security record says which. `last_used_at` is written at most once a minute per key (D-040).
- **Two schemes, never interchangeable:** there is no default scheme. People's policies authenticate only `Bearer`, and the source policy only `ApiKey`, so an API key on `/me` is `401` and a person's token on ingestion is `401`.
- **Bootstrap (D-039):** the first SuperAdministrator is the subject in `Bootstrap:SuperAdministratorSubject` (the API trusts one issuer), granted on sign-in only while no active SuperAdministrator exists and audited as `bootstrap.super_administrator_applied`. `Bootstrap:Users` gives listed subjects their initial roles and source scope when they are first provisioned.

### 9.2 Permission catalog (D-013)

| Permission | Operator | Auditor | Administrator | SuperAdministrator | Source |
|---|:-:|:-:|:-:|:-:|:-:|
| `events.ingest` | | | | | ✓ |
| `events.read` | ✓ | ✓ | | ✓ | |
| `events.read-exception-details` | ✓ | (D-036) | | ✓ | |
| `incidents.read` | ✓ | ✓ | | ✓ | |
| `incidents.read-history` | ✓ | ✓ | | ✓ | |
| `incidents.change-status` | ✓ | | | ✓ | |
| `metrics.read` | ✓ | ✓ | | ✓ | |
| `audit.read` | | ✓ | ✓ | ✓ | |
| `security-events.read` | | ✓ | ✓ | ✓ | |
| `sources.read` | | | ✓ | ✓ | |
| `sources.manage` 🔐 | | | ✓ | ✓ | |
| `users.read` | | | ✓ | ✓ | |
| `users.manage` 🔐 | | | ✓ | ✓ | |
| `users.manage-privileged` 🔐 | | | | ✓ | |
| `settings.security.manage` 🔐 | | | | ✓ | |

- Roles are additive. A person who both administers and investigates holds both roles, which keeps least privilege intact (S2).
- 🔐 marks permissions that also need an **MFA-authenticated token** (S3, D-037): the token's `amr` contains one of `Authentication:Mfa:AcceptedAmrValues` (default `otp`, `mfa`, `hwk`), or its `acr` is one of `AcceptedAcrValues` (default none). Keycloak requires OTP from every member of the `platform-admins` group and records it in `amr`, so the check happens in two places. Without it, the answer is `403 mfa-required`.
- **Order of checks:** a disabled account (`403 account-disabled`), then a missing permission (`403 forbidden`), then a missing second factor (`403 mfa-required`). Each refusal is a security record (§9.6).
- **Deny by default (D-038):** every endpoint declares its policy (`RequirePermission`, `RequireSignedInUser`, `RequireSourceApiKey` or `AllowAnonymous`). The fallback policy refuses any endpoint that doesn't, while requests that match no route still get `404`/`405`. A functional test fails if an endpoint has no policy or is missing from the authorization matrix.
- **Privilege rules (D-060, `PrivilegeRules`):** nobody changes their own roles, source access or status. Only a SuperAdministrator (`users.manage-privileged`) grants or removes `Administrator` or `SuperAdministrator`, or changes anything about someone who holds one of them. Refusals are `403 forbidden` with the reason.
- **The last SuperAdministrator (D-060):** a change that takes an active SuperAdministrator away first takes a transaction-level advisory lock, then counts the others; with none left it is `409 conflict`. Two simultaneous demotions are therefore handled one after the other, and `UnitOfWork.SaveChangesAsync` commits the transaction that holds the lock. An integration test runs that race.

### 9.3 Record-level access (S2, rule 8)
- Every user has a **source scope**: all sources, or an explicit list. Every event, incident and metrics query and every incident command filters by it.
- An out-of-scope or nonexistent ID returns `404` (no existence oracle). A `sourceId` filter value outside the scope returns `400` with the same message used for unknown sources.
- **Implementation (Step 5):** `SignedInUser.Scope` gives a `SourceScope` (all sources, or a set of IDs). In Infrastructure, `WithinScope(scope, row => row.SourceId)` adds `source_id = ANY(@ids)` to any query, or nothing for all sources; `SourceFilter` checks requested `sourceId` values (a lookup only for people with all sources). Event, incident and metrics queries all go through these; IDOR tests (functional) prove that a person limited to some sources can't search, open or probe the others.

### 9.4 Sensitive data (S4, D-016)
- **Before storing (D-043):** attribute policy (count and size limits, scalar values only, sensitive names keep the attribute with the value `[REDACTED:attribute]`, optional allowlist), endpoint normalization (which strips query strings), then secret redaction in every free-text field. Detectors, in priority order: PEM private keys, JWTs, platform `obs_` keys, access-key formats (AWS, GitHub, Slack, Google, Stripe, OpenAI/Anthropic, npm), `Authorization`/`Cookie` headers, bearer and basic credentials, URL passwords, `password=`-style assignments, Luhn-valid card numbers, e-mail local parts (masked as `***`). Replacements are `[REDACTED:<kind>]`; redaction is idempotent; `events.redaction_count` counts replaced values.
- **At read time:** `exception.message` and `exception.stackTrace` are returned only with `events.read-exception-details`. Errors shown to callers never contain internal details.

### 9.5 Abuse protection (S6)

| Limit | Default (configurable) |
|---|---|
| Events per batch | 500 (spec) |
| Request body: ingestion / other endpoints | 5 MiB / 64 KiB, checked on `Content-Length` and while reading (D-044) |
| JSON max depth | 16 |
| `message`, `exception.message` | 4,000 characters each |
| `exception.stackTrace` | 32,000 characters |
| `attributes` | at most 32 keys; key ≤ 64 chars `[A-Za-z0-9_.-]`; value ≤ 1,000 chars; strings, numbers and booleans, stored as text (D-032) |
| `eventId` / `correlationId` / `environment` | ≤ 64 chars `[A-Za-z0-9._:-]` / ≤ 128 visible ASCII chars / ≤ 32 chars `[a-z0-9._-]` (lowercased) |
| `endpoint` | ≤ 2,048 chars as sent, ≤ 300 after normalization (§7.3) |
| `occurredAt` window | at most 5 min in the future, at most 7 days in the past (`Ingestion:MaxFutureSkew`, `Ingestion:MaxAge`) |
| Ingestion rate per source | token bucket: 20 requests/s, burst 40, after authentication (D-045) |
| Request rate per person | token bucket over all endpoints for people: 10 requests/s, burst 40, after authorization (D-063) |
| Duration of a request | 30 s, its database query included, then `504 timeout` (`RequestLimits:Timeout`, D-063) |
| Paging depth | `page × pageSize ≤ 10,000` |

### 9.6 Audit and security events (F8, S9)
- **Audited actions** (`audit_log.action`): `incident.status_changed`, `source.registered`, `source.disabled`, `source.enabled`, `source.revoked`, `source.key_created`, `source.key_revoked`, `user.provisioned`, `user.roles_changed`, `user.source_access_changed`, `user.disabled`, `user.enabled`, `bootstrap.super_administrator_applied`, `retention.cleanup` (written by the cleanup script, D-062), `security.authentication_failed`, `security.access_denied`, `security.mfa_required`, `security.rate_limited`.
- Security failures are **aggregated in memory** per minute and per group (action, actor or presented key ID, target endpoint, reason, client IP) before they are written, so a flood of bad credentials can't become a flood of database writes (D-040). One row per group carries `occurrence_count`, the first time and the first correlation ID. At most 5,000 groups a minute are kept; the rest of that minute go into one anonymous overflow row per action. A hosted service writes finished minutes every 10 s and everything at shutdown, and keeps the data in memory if a write fails.
- Reasons are fixed texts: tokens: `expired token`, `token not yet valid`, `wrong audience`, `wrong issuer`, `invalid signature`, `malformed token`, `invalid token`, `token could not be validated`, `token without a valid subject`; API keys: `malformed API key`, `unknown API key`, `wrong API key secret`, `revoked API key`, `expired API key`, `source disabled`, `source revoked`; denials: `missing permission <p>`, `<p> needs a multi-factor sign-in`, `account disabled`, `endpoint without access policy`; rate limiting: `rate limit exceeded` (actor: the source or the person). The target of a denial is the endpoint as `METHOD /route/template`.
- Audit and security records never contain tokens, API keys, secrets or raw payloads. Tests enforce this.
- **Reading them (D-061):** `GET /audit` filters on indexed columns (period, category, actor, target) and pages newest first, with the total capped at 10,000. `GET /security/activity` adds `occurrence_count` over the period into totals per action and the ten busiest actors and client addresses. Neither can change anything, and the application role has no `UPDATE` or `DELETE` on `audit_log` anyway (§6.4).
- Sign-in failures at the identity provider stay in Keycloak's event log (D-059).

### 9.7 Confidentiality and integrity (S7)
- TLS terminates at the operator's reverse proxy. `X-Forwarded-For` and `X-Forwarded-Proto` count only when they come from a proxy in `ReverseProxy:KnownProxies` or `KnownNetworks`; then security records show the real client, and HTTPS clients get `Strict-Transport-Security` (D-063).
- The API refuses to start when a database connection string doesn't ask for TLS, unless `Database:RequireTls` is `false` (Development, Compose and tests).
- Every response has `X-Content-Type-Options`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Cross-Origin-Resource-Policy: same-origin`, a Content-Security-Policy that allows nothing, and `no-store`; the documentation pages keep scripts and caching. There is no `Server` header.
- Secrets come from environment variables or a secret store, never from the repository. `.env` files are git-ignored, and `*.example` files are committed.
- Only hashes of API keys are stored. Guidance on encrypting backups and restricting access to them is in [OPERATIONS.md §7](OPERATIONS.md).
- **Retention (D-062):** periods and the controlled cleanup are in [DATA-RETENTION.md](DATA-RETENTION.md). **Threats:** [THREAT-MODEL.md](THREAT-MODEL.md) maps each one to its mitigation and test.

## 10. Cross-cutting concerns
- **Configuration:** strongly typed options per area, validated on start (`ValidateOnStart`). Environment variables override files.
- **Logging and telemetry (D-022):** JSON console logs and OpenTelemetry (optional OTLP). Every request has a correlation ID. Payloads, tokens and keys are never logged. Warnings and errors must be actionable: EF Core logs handled database conflicts and the capped count's unordered limit at Debug, while unhandled failures are logged at Error by the global exception handler (IS-032, IS-033).
- **Health:** `/health/live` (process up) and `/health/ready` (database reachable since Step 1; "no pending migration" is added in Step 2, together with the first migration). Anonymous callers get only `Healthy` or `Unhealthy`.
- **Time and IDs (D-024):** `TimeProvider` everywhere and `Guid.CreateVersion7()`.
- **Errors (D-025):** `Result<T>` for expected outcomes; a global exception handler returns a generic 500.
- **Caching:** `HybridCache` for metrics only. Authentication lookups aren't cached in the MVP; revocation takes effect immediately.
- **Background work:** none in the MVP, except in-memory flushers for security-event aggregation and API-key `last_used_at`.

## 11. Initial non-functional targets

Set before the first line of code, measured at the end (2026-12-22, `performance.ps1`, TESTING §9): 10,000,000 events within 30 days, everything on the main dev PC (Docker limited to 2 CPUs and 3 GB, SATA SSD), one request at a time.

| Target | Measured |
|---|---|
| Ingesting a batch of 500 events: p95 < 500 ms | median 80 ms, p95 140 ms |
| Event search over 30 days with indexed filters: p95 < 1 s | p95 33 to 43 ms for single filters, 352 ms for category and source |
| Summary over 30 days: < 3 s uncached | median 390 ms, slowest 2.3 s, with 120,000 events in the running hour |
| Summary over 30 days: < 50 ms cached | median 14 ms, p95 18 ms |
| One instance sustains at least 1,000 events/s | 5,386 events/s over one connection |

These numbers describe that PC and that data, not a guarantee for another server.

## 12. Known limitations and scaling path

| Limitation (MVP) | Path when needed |
|---|---|
| One API instance (in-memory rate limits and cache) | Redis-backed rate limiting and HybridCache L2 |
| One `events` table | Monthly time partitions; retention by dropping partitions (P3) |
| Synchronous ingestion | Durable queue (outbox or broker) between receive and store |
| Submissions of one source for the same hour wait for each other's commit, because they add to the same counts (D-067) | Batches of up to 500 events; several sources never wait for each other |
| Offset paging | Keyset paging |
| Fingerprints can merge different root causes (spec F4) | Users inspect individual events; a smarter signature later |
| Sign-in failures visible only in Keycloak | P-005: pull them in through the Keycloak Admin API |
