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
        proxy["TLS reverse proxy<br/>(provided by the operator)"]
        api["api container<br/>non-root, chiseled runtime"]
        kc["keycloak container<br/>realm: observability"]
        pg[("postgres container<br/>databases: observability, keycloak")]
    end
    proxy --> api
    proxy --> kc
    api --> pg
    kc --> pg
```

- In development and tests, Compose (`properties/docker/compose.yaml`) runs PostgreSQL, Keycloak (with a realm import) and the API. Test suites start their own containers with Testcontainers.
- The application connects as a database role with restricted privileges (DML only, and `INSERT, SELECT` on `audit_log`). Migrations run under a separate owner role.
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

All timestamps are `timestamptz` (UTC). Primary keys are UUIDv7. Enums are stored as `smallint`. The tables are built in Step 2, and indexes are verified with `EXPLAIN` in Step 5.

| Table | Purpose | Key columns and constraints |
|---|---|---|
| `sources` | Approved applications | `id`, `name` (unique, case-insensitive), `description`, `status`, `created_at/by`, `status_changed_at/by` |
| `source_api_keys` | Credentials per source | `id`, `source_id` FK, `key_id` (unique, public part), `secret_hash` (32 bytes), `label`, `created_at/by`, `expires_at`, `revoked_at/by`, `last_used_at` |
| `events` | Stored occurrences | `id`, `source_id` FK, `client_event_id`, **`UNIQUE (source_id, client_event_id)`**, `occurred_at`, `received_at`, `severity`, `environment`, `endpoint`, `http_status`, `duration_ms`, `message`, `error_category`, `exception_type`, `exception_message`, `exception_stack`, `exception_location`, `fingerprint`, `incident_id` FK (nullable), `correlation_id`, `attributes jsonb`, `redaction_count` |
| `incidents` | Grouped failures | `id`, `source_id` FK, `environment`, `fingerprint`, **`UNIQUE (source_id, environment, fingerprint)`**, `title`, `exception_type`, `location`, `endpoint`, `severity`, `first_seen_at`, `last_seen_at`, `occurrence_count`, `status`, `status_version`, `status_changed_at/by`, `last_reviewed_at`, `occurrences_since_review` |
| `incident_status_changes` | Status history shown in the product | `id`, `incident_id` FK, `from_status`, `to_status`, `changed_at`, `changed_by_user_id`, `changed_by_display`, `note` |
| `platform_users` | People known to the platform | `id`, `issuer`, `subject`, **`UNIQUE (issuer, subject)`**, `email`, `display_name`, `status`, `all_sources`, `created_at`, `last_seen_at`, `status_changed_at/by` |
| `user_roles` | Role assignments | PK `(user_id, role)` |
| `user_source_access` | Explicit source scope | PK `(user_id, source_id)` |
| `audit_log` | Append-only audit and security record | `id`, `occurred_at`, `category`, `action`, `actor_type` (`User`, `Source`, `System`, `Anonymous`), `actor_id`, `actor_display`, `target_type`, `target_id`, `before jsonb`, `after jsonb`, `note`, `outcome`, `correlation_id`, `client_ip` |

**Initial indexes** (to be tuned in Step 5):
- `events`: `(occurred_at DESC, id DESC)`, `(source_id, occurred_at DESC)`, `(endpoint, occurred_at DESC) WHERE endpoint IS NOT NULL`, `(correlation_id) WHERE correlation_id IS NOT NULL`, `(incident_id, occurred_at DESC) WHERE incident_id IS NOT NULL`.
- `incidents`: `(last_seen_at DESC)`, `(status, last_seen_at DESC)`, `(source_id, last_seen_at DESC)`.
- `audit_log`: `(occurred_at DESC)`, `(category, occurred_at DESC)`, `(target_type, target_id, occurred_at DESC)`, `(actor_id, occurred_at DESC)`.

**How audit_log stays append-only (D-017):** Triggers on `audit_log` raise an error on `UPDATE`, `DELETE` and `TRUNCATE`. The application role is granted only `INSERT, SELECT` on the table. Retention cleanup (P3) will run through a separate, audited maintenance path.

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
    API->>DB: UPSERT incidents for NEW exception events only, sorted by key, RETURNING ids
    API->>DB: Link new events to incidents and update occurrencesSinceReview
    API->>DB: COMMIT
    API-->>App: 200 OK with counts and one result per submitted event
```

**Rules**
- The batch is checked as a whole first. An empty batch, more than 500 events, malformed JSON or an oversized body rejects the **whole request** (`400` or `413`). After that, every event is judged on its own, and one invalid event never affects the others (F1).
- Idempotency (D-011): a duplicate, whether already stored or repeated inside the batch, is reported as `duplicate` and counts as accepted.
- Only **newly stored** events change incident counters, so retries never inflate counts.
- Deadlock safety (D-015): events are inserted in `eventId` order and incidents are upserted in key order. The whole transaction is retried on PostgreSQL deadlock or serialization errors (`40P01`, `40001`), which is safe because it is idempotent.
- The source identity comes **only** from the authenticated key. A `source` field in the payload, if present, is ignored (F7: "One source must not be able to act as another").

**Contract sketch** (finalized in Step 4):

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
    { "index": 0, "eventId": "9f1c…", "status": "accepted", "warnings": [] },
    { "index": 1, "eventId": "77ab…", "status": "duplicate" },
    { "index": 2, "eventId": null, "status": "rejected",
      "errors": [ { "field": "eventId", "code": "required", "message": "eventId is required." } ] }
  ]
}
```

### 7.2 Incident fingerprint (F4, D-014)

```text
normalizedType     = exception.type, trimmed; generic arity removed (List`1 -> List)
normalizedLocation = exception.location, or else the first frame of exception.stackTrace, with
                     line numbers, file paths, IL offsets, generic arguments, addresses and
                     compiler-generated names removed (<CreateAsync>d__12.MoveNext -> CreateAsync)
normalizedEndpoint = normalized endpoint (7.3), or "-" when absent
fingerprint        = SHA-256( UTF-8( normalizedType + "|" + normalizedLocation + "|" + normalizedEndpoint ) )
incident key       = (source_id, environment or "", fingerprint)
```

### 7.3 Endpoint normalization

- `"post /api/Orders/123?x=1"` becomes `"POST /api/orders/{id}"`.
- The HTTP method is uppercased and must be a known method. Values without a method are treated as operation names, for example `job:send-invoices`.
- The query string and fragment are removed, repeated or trailing slashes are collapsed, and literal path segments are lowercased.
- Segments that look like identifiers become `{id}`: integers, UUIDs, ULIDs, hex strings of 16+ characters, and long opaque tokens. Existing `{param}` placeholders are kept as they are.
- This keeps endpoint cardinality low, which matters for incident grouping and "top failing endpoints", and strips IDs and tokens out of URLs (S4).

### 7.4 Incident status change (F5, Workflow C)

1. `POST /api/v1/incidents/{id}/status-changes` with body `{ "status": "Reviewed", "note": "…", "expectedVersion": 3 }`.
2. Requires permission `incidents.change-status`. The incident is loaded **within the caller's source scope**; if it is out of scope, the response is `404`.
3. The domain applies the transition table. A disallowed transition returns `409` with type `invalid-status-transition`.
4. In one transaction, the incident is updated (`status`, `status_version + 1`, `status_changed_*`, and for Reviewed also `last_reviewed_at` with the since-review counter reset), and an `incident_status_changes` row and an `audit_log` entry are inserted. A stale `expectedVersion` returns `409 concurrency-conflict`.

### 7.5 Event search (F3)

- The query is built from validated filters. The caller's **source scope is always applied**, even when no `sourceId` filter is given.
- A count query and a page query share the same filter. Sort is `newest` (default: `occurred_at DESC, id DESC`) or `longest` (`duration_ms DESC NULLS LAST, occurred_at DESC`).
- The response echoes the effective period, including the defaults that were applied, so the period is always visible.

### 7.6 Summary metrics (F6, D-018)

- A period is validated (default last 24 h, max 30 days), then three aggregate queries run in a single read transaction, so they all see the same snapshot.
- `eventsBySeverity` includes every severity, zero-filled. `topFailingEndpoints` lists at most 10 endpoints ranked by `Error + Critical` count, with ties broken by endpoint name. `requestDuration` reports `p95Ms` and `sampleSize` over events with a duration.
- The result is cached for a short time per `(period, scope)`. `refresh=true` recomputes it. The response always includes `period`, `generatedAt` and `fromCache`.

## 8. API surface (planned, `/api/v1`)

| Area | Method and path | Auth / permission | Step |
|---|---|---|---|
| Ingestion | `POST /ingest/events` | API key (`events.ingest`) | 4 |
| Identity | `GET /me`: profile, roles, permissions, source scope | any signed-in user | 3 |
| Events | `GET /events` (filters, sort, paging) | `events.read` | 5 |
| Events | `GET /events/{id}`: exception details only with `events.read-exception-details` | `events.read` | 5 |
| Incidents | `GET /incidents`, `GET /incidents/{id}`, `GET /incidents/{id}/events` | `incidents.read` | 6 |
| Incidents | `GET /incidents/{id}/history` | `incidents.read-history` | 6 |
| Incidents | `POST /incidents/{id}/status-changes` | `incidents.change-status` | 6 |
| Metrics | `GET /metrics/summary` | `metrics.read` | 7 |
| Sources | `GET/POST /admin/sources`, `GET /admin/sources/{id}`, `POST /admin/sources/{id}/disable`, `/enable`, `/revoke` | `sources.read` / `sources.manage` + MFA | 3 |
| Source keys | `POST /admin/sources/{id}/keys` (secret returned once), `POST /admin/sources/{id}/keys/{keyId}/revoke` | `sources.manage` + MFA | 3 |
| Users | `GET /admin/users`, `GET /admin/users/{id}`, `PUT /admin/users/{id}/roles`, `PUT /admin/users/{id}/source-access`, `POST /admin/users/{id}/disable`, `/enable` | `users.read` / `users.manage` (+ `users.manage-privileged` for admin roles) + MFA | 8 |
| Audit | `GET /audit` (filters: category, action, actor, target, period) | `audit.read` | 8 |
| Security | `GET /security/activity` (failed authentications, denials, repeated-failure aggregation) | `security-events.read` | 8 |
| Health | `GET /health/live`, `GET /health/ready` (outside `/api/v1`, anonymous, no details) | none | 1 |
| Docs | `GET /openapi/v1.json`, `/scalar` (Development only, unless configured) | none | 1 |

**Conventions** (binding for the front-end, finalized in `hand-off.md`)
- JSON uses camelCase. Enums are PascalCase strings, case-insensitive on input. Timestamps are ISO-8601 UTC, durations are in milliseconds (`durationMs`), and IDs are UUID strings.
- **Errors** are RFC 9457 ProblemDetails with `type` = `urn:observability:problem:<code>`, the same value in an extension member `code`, plus `title`, `status`, a safe `detail`, `traceId`, `correlationId`, and, for validation failures, `errors: { field: [messages] }`. Codes: `validation-failed`, `bad-request`, `unauthorized`, `forbidden`, `mfa-required`, `account-disabled`, `not-found`, `method-not-allowed`, `conflict`, `concurrency-conflict`, `invalid-status-transition`, `payload-too-large`, `unsupported-media-type`, `rate-limited`, `internal-error`, `service-unavailable`.
- **Paging:** `page` (1-based) and `pageSize` (1–200, default 50) produce `{ items, page, pageSize, totalCount, totalPages }`, with a depth cap of 10,000 (D-019).
- **Periods:** `from` and `to` (half-open `[from, to)`). Defaults and maximums are per endpoint, and responses echo `period`.
- **Rate limits:** `429` with `Retry-After`. **Correlation:** `X-Correlation-ID` is echoed on responses, and `traceId` appears in errors.
- **Schemes are not interchangeable.** User endpoints accept only `Bearer` JWTs, and ingestion accepts only `ApiKey`.

## 9. Security architecture

### 9.1 Authentication
- **People (D-001):** JWT bearer validation against the Keycloak realm checks issuer, audience (`observability-api`), signature (JWKS) and lifetime (clock skew of 30 s or less). Access tokens are short-lived (5 min, set in Keycloak). On the first valid request, a `platform_users` row is provisioned **without roles**, so access is denied by default. Disabled users get `403 account-disabled` on every request, even with a valid token. Sign-out is the OIDC end-session flow at Keycloak, combined with the short token lifetime.
- **Sources (D-012):** `Authorization: ApiKey obs_<keyId>_<secret>`. The key is looked up by `keyId`, then `SHA-256(secret)` is compared in constant time. Revoked, expired, disabled and unknown keys all return the **same** `401` (no enumeration). `last_used_at` is updated at most once a minute.
- **Bootstrap:** the first SuperAdministrator is identified by `Bootstrap:SuperAdministratorSubject` (issuer + subject) in configuration and is audited when applied.

### 9.2 Permission catalog (D-013)

| Permission | Operator | Auditor | Administrator | SuperAdministrator | Source |
|---|:-:|:-:|:-:|:-:|:-:|
| `events.ingest` | | | | | ✓ |
| `events.read` | ✓ | ✓ | | ✓ | |
| `events.read-exception-details` | ✓ | (P-002) | | ✓ | |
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
- 🔐 marks permissions that also need an **MFA-authenticated token**: the `acr` or `amr` claim must meet the configured requirement (S3). Keycloak also requires OTP for members of the admin groups, so the check happens in two places.
- **Privilege rules (Step 8):** only a SuperAdministrator can grant or revoke `Administrator` or `SuperAdministrator`. Nobody can change their own roles. The last active SuperAdministrator can't be removed or disabled.

### 9.3 Record-level access (S2, rule 8)
- Every user has a **source scope**: all sources, or an explicit list. Every event, incident and metrics query and every incident command filters by it.
- An out-of-scope or nonexistent ID returns `404` (no existence oracle). A `sourceId` filter value outside the scope returns `400` with the same message used for unknown sources.

### 9.4 Sensitive data (S4, D-016)
- **Before storing:** attribute policy (count and size limits, scalar values only, denylisted key names redacted, optional allowlist), then pattern-based secret redaction in all free text, then endpoint normalization (which strips query strings).
- **At read time:** `exception.message` and `exception.stackTrace` are returned only with `events.read-exception-details`. Errors shown to callers never contain internal details.

### 9.5 Abuse protection (S6)

| Limit | Default (configurable) |
|---|---|
| Events per batch | 500 (spec) |
| Request body: ingestion / other endpoints | 5 MiB / 64 KiB |
| JSON max depth | 16 |
| `message`, `exception.message` | 4,000 characters each |
| `exception.stackTrace` | 32,000 characters |
| `attributes` | at most 32 keys; key ≤ 64 chars `[A-Za-z0-9_.-]`; value ≤ 1,000 chars; scalar values only |
| `eventId` / `correlationId` / `endpoint` / `environment` | ≤ 64 / ≤ 128 / ≤ 300 / ≤ 32 chars |
| `occurredAt` window | at most 5 min in the future, at most 7 days in the past |
| Ingestion rate per source | token bucket: 20 requests/s, burst 40 |
| Query rate per user | token bucket: 10 requests/s, burst 20 |
| Paging depth | `page × pageSize ≤ 10,000` |

### 9.6 Audit and security events (F8, S9)
- **Audited actions** (`audit_log.action`): `incident.status_changed`, `source.registered`, `source.disabled`, `source.enabled`, `source.revoked`, `source.key_created`, `source.key_revoked`, `user.provisioned`, `user.roles_changed`, `user.source_access_changed`, `user.disabled`, `user.enabled`, `bootstrap.super_administrator_applied`, `security.authentication_failed`, `security.access_denied`, `security.mfa_required`.
- Security failures are **aggregated in memory** per minute and per (actor or key prefix, IP) before they are written, so a flood of bad credentials can't become a flood of database writes.
- Audit and security records never contain tokens, API keys, secrets or raw payloads. Tests enforce this.
- Sign-in failures at the identity provider live in Keycloak's event log (see P-005).

### 9.7 Confidentiality and integrity (S7)
- TLS terminates at the operator's reverse proxy, with HSTS and forwarded headers configured. The connection to the database uses TLS outside local development.
- Secrets come from environment variables or a secret store, never from the repository. `.env` files are git-ignored, and `*.example` files are committed.
- Only hashes of API keys are stored. Guidance on encrypting backups and restricting access to them is part of `OPERATIONS.md` (Step 10).
- The STRIDE threat model is in Step 9.

## 10. Cross-cutting concerns
- **Configuration:** strongly typed options per area, validated on start (`ValidateOnStart`). Environment variables override files.
- **Logging and telemetry (D-022):** JSON console logs and OpenTelemetry (optional OTLP). Every request has a correlation ID. Payloads, tokens and keys are never logged.
- **Health:** `/health/live` (process up) and `/health/ready` (database reachable since Step 1; "no pending migration" is added in Step 2, together with the first migration). Anonymous callers get only `Healthy` or `Unhealthy`.
- **Time and IDs (D-024):** `TimeProvider` everywhere and `Guid.CreateVersion7()`.
- **Errors (D-025):** `Result<T>` for expected outcomes; a global exception handler returns a generic 500.
- **Caching:** `HybridCache` for metrics only. Authentication lookups aren't cached in the MVP; revocation takes effect immediately.
- **Background work:** none in the MVP, except in-memory flushers for security-event aggregation and API-key `last_used_at`.

## 11. Initial non-functional targets

These are targets to measure in Step 10, **not claims**:
- Ingesting a 500-event batch: p95 < 500 ms on a developer machine.
- Event search over 30 days with 10 M events and indexed filters: p95 < 1 s.
- Summary metrics over 30 days with 10 M events: < 3 s uncached, < 50 ms cached.
- A single instance sustains at least 1,000 events/s.

## 12. Known limitations and scaling path

| Limitation (MVP) | Path when needed |
|---|---|
| One API instance (in-memory rate limits and cache) | Redis-backed rate limiting and HybridCache L2 |
| One `events` table | Monthly time partitions; retention by dropping partitions (P3) |
| Synchronous ingestion | Durable queue (outbox or broker) between receive and store |
| On-demand metrics | Hourly rollup tables |
| Offset paging | Keyset paging |
| Fingerprints can merge different root causes (spec F4) | Users inspect individual events; a smarter signature later |
| Sign-in failures visible only in Keycloak | P-005: pull them in through the Keycloak Admin API |
