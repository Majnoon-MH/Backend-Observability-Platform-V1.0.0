# Decision Log

Every technical and product decision for this project is recorded here, so that work can continue on any PC, by any agent, without re-discussing settled questions.

## How decisions are recorded

- **Labels.** Every option offered to the user carries one or more of these labels (they can be stacked):
  - **Recommended**: the option we would pick, weighing everything.
  - **Cleanest**: the best long-term design and the easiest to maintain.
  - **Fastest**: the quickest to deliver.
- **Decided by.** `User` means the product owner chose it. `Claude` means the agent decided it as part of the technical design; the user can veto it at any time, which creates a new decision that supersedes the old one.
- **Status.** `Accepted`, `Proposed` (waiting for the user), or `Superseded by D-xxx`.
- Decisions are never deleted. A changed decision gets a new ID and the old one is marked `Superseded`.

## Index

| ID | Decision | Chosen option | Labels | By | Status |
|---|---|---|---|---|---|
| D-001 | Human sign-in | External OIDC provider, Keycloak as reference IdP | Recommended · Cleanest | User | Accepted |
| D-002 | Incident lifecycle | Add `New`; status changes are manual only; "occurrences since review" indicator | Recommended · Cleanest · Fastest | User | Accepted |
| D-003 | Version control & cross-PC sync | Git + remote; branch per step; push at checkpoints | Recommended · Cleanest | User | Accepted (remote URL pending, IS-002) |
| D-004 | Repository layout | `properties/` holds all non-code assets; `src/`, `tests/`, `docs/` | Recommended · Cleanest | User | Accepted |
| D-005 | Runtime | .NET 10 LTS, C# 14, SDK pinned in `global.json` | Recommended · Cleanest · Fastest | Claude | Accepted |
| D-006 | Architecture style | Clean Architecture (4 layers) + feature slices; modular monolith | Recommended · Cleanest | Claude | Accepted |
| D-007 | API style | ASP.NET Core Minimal APIs, REST/JSON, `/api/v1`, OpenAPI 3.1, RFC 9457 errors | Recommended · Cleanest · Fastest | Claude | Accepted |
| D-008 | Database | PostgreSQL 18 + EF Core 10 (Npgsql) | Recommended · Cleanest · Fastest | Claude | Accepted |
| D-009 | Data access | EF Core for aggregates; hand-written SQL for hot paths; CQRS-lite | Recommended · Cleanest | Claude | Accepted |
| D-010 | Ingestion processing | Synchronous, one DB transaction per batch, no broker in MVP | Recommended · Fastest | Claude | Accepted |
| D-011 | Idempotency | Required client `eventId`, unique per source | Recommended · Cleanest | Claude | Accepted |
| D-012 | Source (application) identity | Platform-managed per-source API keys | Recommended · Fastest | Claude | Accepted |
| D-013 | Authorization model | Roles → permission catalog, deny by default, record-level source scope, MFA for privileged permissions | Recommended · Cleanest | Claude | Accepted |
| D-014 | Incident identity | (source, environment) + fingerprint of type, location, endpoint | Recommended | Claude | Accepted |
| D-015 | Concurrency control | Dedicated `status_version`; deterministic lock ordering in ingestion | Recommended · Cleanest | Claude | Accepted |
| D-016 | Sensitive data | Sanitize before storing; permission-gated exception details | Recommended · Cleanest | Claude | Accepted |
| D-017 | Audit | Append-only `audit_log`, DB-enforced, same transaction as the change | Recommended · Cleanest | Claude | Accepted |
| D-018 | Summary metrics | On-demand SQL aggregates + short cache + explicit refresh | Recommended · Fastest | Claude | Accepted |
| D-019 | Pagination | Offset paging with total count and depth cap | Fastest | Claude | Accepted |
| D-020 | Library policy | Built-ins first; no commercially-licensed libraries | Recommended · Cleanest | Claude | Accepted |
| D-021 | Testing strategy | 5 tiers + architecture tests; real PostgreSQL; coverage gates | Recommended · Cleanest | Claude | Accepted |
| D-022 | Logging & telemetry | Built-in logging (JSON) + OpenTelemetry, optional OTLP export | Recommended · Fastest | Claude | Accepted |
| D-023 | Packaging & local environment | Docker image + Docker Compose; migration bundle/script in production | Recommended · Fastest | Claude | Accepted |
| D-024 | Time & identifiers | UTC everywhere, `TimeProvider`, UUIDv7 keys | Recommended · Cleanest | Claude | Accepted |
| D-025 | Error handling | Result pattern for expected outcomes, ProblemDetails at the edge | Recommended · Cleanest | Claude | Accepted |
| D-026 | Naming | Root namespace `ObservabilityPlatform`, `.slnx` solution | Cleanest · Fastest | Claude | Accepted |
| D-027 | Docs-sync enforcement | Versioned git `pre-push` hook + written protocol | Recommended | Claude | Accepted |
| D-028 | Remote hosting and CI | Local-only for now; GitHub later; CI on GitHub Actions (resolves P-004) | Recommended · Fastest | User (GitHub, later) + Claude (Actions) | Accepted |
| D-029 | Test runner and coverage collector | Microsoft.Testing.Platform mode of `dotnet test` + coverlet.MTP (replaces VSTest + coverlet.collector, IS-005) | Recommended · Cleanest | Claude | Accepted |
| D-030 | Database roles and least privilege | Owner role for migrations, `observability_app` for the API; grants in the migrations; idempotent script in production | Recommended · Cleanest | Claude | Accepted |
| D-031 | Property-based tests | Seeded `System.Random` generators and a small `PropertyCheck` helper, no extra library | Recommended · Fastest | Claude | Accepted |
| D-032 | Event attribute values | Flat object of strings (`jsonb`); numbers and booleans sent by a source are stored as their text | Recommended · Cleanest | Claude | Accepted |
| D-033 | Text that PostgreSQL can't store | Free text: U+0000 and lone surrogates become U+FFFD; identifiers: validated strictly; cuts never split a surrogate pair | Recommended · Cleanest | Claude | Accepted |
| D-034 | Schema conventions | One snake_case naming convention; check constraints mirror the domain rules; FKs only for structural links; both history tables append-only | Recommended · Cleanest | Claude | Accepted |
| D-035 | Endpoint normalization | Lenient: any method word and absolute URLs are requests, everything else is an operation name; reject only unusable values | Recommended | Claude | Accepted |
| D-036 | Auditors and exception details | Auditors don't get `events.read-exception-details`; adding it later is one catalog line (resolves P-002) | Recommended · Cleanest | Claude | Accepted |
| D-037 | Recognizing a multi-factor sign-in | The token's `amr` claim (the realm's flows record `pwd` and `otp`); accepted `amr`/`acr` values are configurable; Keycloak requires OTP from the `platform-admins` group | Recommended · Fastest | Claude | Accepted |
| D-038 | Deny by default without hiding 404 and 405 | Fallback policy: signed in **and** the endpoint declares a policy; requests that match no route pass through, so unknown paths stay `404` and wrong methods `405` | Recommended · Cleanest | Claude | Accepted |
| D-039 | First users and their roles | Configuration bootstrap: `Bootstrap:SuperAdministratorSubject` (only while no active SuperAdministrator exists) and `Bootstrap:Users` (initial roles and scope at first sign-in only); both audited | Recommended · Fastest | Claude | Accepted |
| D-040 | Writing security events and key usage | In-memory, per-minute aggregation (at most 5,000 groups a minute plus one overflow row per action), written every 10 s and at shutdown; `last_used_at` batched the same way | Recommended | Claude | Accepted |
| D-041 | Token validation settings | JwtBearer with original claim names, no error details in challenges, clock skew ≤ 30 s, HTTPS metadata by default, optional internal `MetadataAddress` | Recommended · Cleanest | Claude | Accepted |
| D-042 | Reading submitted events | The body is parsed once and each event read on its own: every reason is collected, unknown fields ignored, `source*` fields ignored with a warning, statuses `Accepted`/`Duplicate`/`Rejected` | Recommended · Cleanest | Claude | Accepted |
| D-043 | Sanitizing events | Attribute-name policy plus ordered regex/scanner detectors on every free-text field, overlapping matches merged, emails masked, limits checked on the text as sent and the result cut after redaction | Recommended · Cleanest | Claude | Accepted |
| D-044 | Request body limits | 64 KiB default, 5 MiB for ingestion via endpoint metadata; declared lengths refused before authentication, Kestrel's limit set per request, bounded read in the ingestion endpoint | Recommended · Cleanest | Claude | Accepted |
| D-045 | Ingestion rate limiting | One token bucket per source (20/s, burst 40), after authentication; `429` + `Retry-After`; refusals recorded as `security.rate_limited` | Recommended · Fastest | Claude | Accepted |
| D-046 | Bulk event insert | One `INSERT … SELECT FROM unnest(…) ORDER BY eventId ON CONFLICT DO NOTHING RETURNING id` per submission, retried up to 3 times on `40P01`/`40001` | Recommended · Fastest | Claude | Accepted |
| D-047 | Access rules in the OpenAPI document | `Bearer` and `ApiKey` schemes; each operation names its scheme, plus `x-required-permission` and `x-requires-mfa` | Recommended · Cleanest | Claude | Accepted |
| D-048 | Event search contract | Strict ISO times with an offset; repeated parameters for several values (OR within a filter, AND across filters); exact match on the normalized endpoint and the correlation ID; every error at once under its parameter; out-of-scope and unknown `sourceId` get the same `400`; exception message and stack trace only with the details permission | Recommended · Cleanest | Claude | Accepted |
| D-049 | Development seed data | `seed.ps1` runs `properties/testing/seed/events.sql` in the Compose database: deterministic SQL-generated events for three fixed sources; the plan tests run the same script | Recommended · Fastest | Claude | Accepted |
| D-050 | Search indexes, checked with `EXPLAIN` | Add `(severity, occurred_at DESC)`, `(error_category, occurred_at DESC)` (partial) and a stored `duration_sort` column with `(duration_sort DESC, occurred_at DESC, id DESC)`; plan tests pin the indexes | Recommended | Claude | Accepted |
| D-051 | Capped total count | Count at most 10,000 matches (the paging depth); `totalCountCapped: true` beyond it | Recommended · Fastest | Claude | Accepted |
| D-052 | Smoke read-back credentials | The smoke run reads its event back with a smoke user's access token obtained just before the run (`SMOKE_ACCESS_TOKEN`), never a password grant; skipped without it | Recommended · Cleanest | Claude | Accepted |
| D-053 | Sources a person can see | `GET /api/v1/me/sources`: any signed-in person gets the sources in their own scope (ID, name, status), by name, paged; the choices for source filters without `sources.read` | Recommended · Cleanest | Claude | Accepted |
| D-054 | Incident grouping at ingestion | One SQL upsert per submission in the ingestion transaction, in incident-key order, with the domain's rules (seen period, highest severity, counts, occurrences since review); events linked in the same statement; no backfill; a review always rewrites the since-review counter | Recommended · Cleanest | Claude | Accepted |
| D-055 | Incident list and review contract | Optional filters (status, severity, source, endpoint, last-seen period without a maximum), `LastSeen`/`Occurrences` order, exact totals; details with `allowedNextStatuses` and who changed the status last; history newest first; a status change answers with the updated incident | Recommended · Cleanest | Claude | Accepted |
| D-056 | Time format on the wire | Responses write UTC as `+00:00` (System.Text.Json's format for `DateTimeOffset`); requests accept `Z` or any offset. Refines D-024's "with `Z`" | Recommended · Fastest | Claude | Accepted |
| D-057 | Summary metrics contract | `GET /metrics/summary?from&to&sourceId&refresh`; the default period ends at the next whole minute so requests share a cache entry; zero-filled `eventsBySeverity` keyed by severity name; top 10 endpoints by Error + Critical, ties byte order; `p95Ms` (`percentile_cont`) with `sampleSize`; `period`, `generatedAt`, `fromCache` | Recommended · Cleanest | Claude | Accepted |
| D-058 | Summary cache | HybridCache (in memory) for `Metrics:CacheSeconds` (default 30 s), keyed by the exact period, a hash of the scope and of the chosen sources; `refresh=true` recomputes and replaces the entry; the three aggregates run in one read-only REPEATABLE READ batch | Recommended · Fastest | Claude | Accepted |
| D-059 | Keycloak sign-in failures | They stay in Keycloak's event log; the platform's security view shows only what its API refused (resolves P-005) | Fastest | Claude | Accepted |
| D-060 | User administration rules | Roles and source access are replaced as a whole (`PUT`); only a SuperAdministrator changes admin roles or admins; nobody changes themselves; one active SuperAdministrator always stays, checked under an advisory lock; names ordered with PostgreSQL's language-neutral ICU collation | Recommended · Cleanest | Claude | Accepted |
| D-061 | Audit and security queries | `GET /audit` (period, category, action, actor, target) newest first with a capped total; `GET /security/activity` adds the per-minute counts into totals and the ten busiest callers and addresses | Recommended · Cleanest | Claude | Accepted |
| D-062 | Data retention and controlled cleanup | Events 90 days, incidents 400 days after last seen, audit and security records 7 years (resolves P-001); a manual, audited cleanup script run by the database owner, a rehearsal by default, with legal holds; nothing is deleted automatically | Recommended · Cleanest | Claude | Accepted |
| D-063 | Security hardening | Rate limit per person on every endpoint for people; 30 s request timeout (`504 timeout`); forwarded headers only from configured proxies; HSTS; required database TLS unless switched off; weekly dependency check; STRIDE threat model | Recommended · Cleanest | Claude | Accepted |
| D-064 | Mutation testing | Stryker.NET 5.2 on `Domain` and `Application` with the unit tests, score at least 80%, through `mutation.ps1`; weekly in CI, not on every push | Recommended · Fastest | Claude | Accepted |
| D-065 | Production hosting | Docker Compose on one Linux VM: Traefik (TLS, the only published service, a limit per client address), API, Keycloak, PostgreSQL 18; schema applied by script; daily backups (resolves P-003) | Recommended · Fastest | Claude | Accepted |
| D-066 | Published API contract | `docs/api/openapi.json` is the frozen `v1`; a test fails when the API serves anything else; schemas and failures are described exactly | Recommended · Cleanest | Claude | Accepted |
| D-067 | Hourly counts for the summary | Two small tables of counts per source and hour, kept exact by triggers on `events`; the 95th percentile stays exact through a histogram and the duration index (D-018's scaling path) | Recommended · Cleanest | Claude | Accepted |
| D-068 | Search indexes that hold every filter | The filter and time indexes include the other filters and the sort keys; a page is found by its IDs first; no index for Information; more frequent vacuum of new events | Recommended | Claude | Accepted |

## Pending decisions (to ask the user when the step is reached)

| ID | Question | Step | Options (labels) |
|---|---|---|---|
| ~~P-001~~ | ~~Retention periods for events, incidents, audit and security records~~ | Resolved by D-062 | 90 days / 400 days after last seen / 7 years (Recommended). The user can still overrule it; confirm with legal before production |
| ~~P-002~~ | ~~Should Auditors see full exception details (stack traces)?~~ | Resolved by D-036 | No (least privilege); the user can still overrule it |
| ~~P-003~~ | ~~Production hosting target~~ | Resolved by D-065 | Docker Compose on one Linux VM behind a TLS reverse proxy (Recommended · Fastest). Kubernetes (Cleanest at large scale, more operational work) stays possible: the API is one stateless container |
| ~~P-004~~ | ~~CI system~~ | Resolved by D-028 | GitHub Actions |
| ~~P-005~~ | ~~Show Keycloak sign-in failures inside the platform's security view?~~ | Resolved by D-059 | They stay in Keycloak for the MVP; pulling them in through the Keycloak Admin API (Cleanest) can follow in Phase 2 |
| P-006 | Browser token handling for the future front-end | Hand-off / P1 | Backend-for-Frontend with cookies, so tokens never reach browser JavaScript (Recommended · Cleanest). Front-end in the browser using PKCE with tokens kept in memory (Fastest). |
| P-007 | Where does the front-end code live? | When front-end work starts | A separate repository with its own CI; the contract is shared through OpenAPI and `hand-off.md` (Recommended · Cleanest). A `src/web/` folder in this repository (Fastest: shared docs and one history, but Node and .NET toolchains mixed in one repo). |

---

## Decisions in detail

### D-001: Human sign-in uses an external OIDC provider (Keycloak)
- **Status:** Accepted · **By:** User · **Date:** 2026-12-19 · **Labels:** Recommended · Cleanest
- **Context:** S1 and S3 require strong sign-in, MFA for admins, secure sign-out, user disabling and no account enumeration.
- **Decision:** The API is an OAuth 2.0 resource server that validates JWT access tokens from an OpenID Connect provider. Keycloak is the reference provider for development, tests and self-hosting. It owns passwords, MFA (TOTP), lockout, recovery, sign-out and sign-in event logs. The platform keeps its own user records, keyed by `issuer + subject`, along with roles, permissions, source scope, the disabled flag and the audit trail. Swapping Keycloak for Entra ID or Okta is a configuration change.
- **Rejected:** Built-in ASP.NET Core Identity (Fastest). It ships as one deployable, but we would have to write and harden every sign-in, MFA and recovery flow ourselves, and it has no SSO.
- **Consequences:** Keycloak is one more container. Functional tests use a local test token issuer, and E2E tests use a real Keycloak container with a realm import. The front-end uses standard OIDC (see P-006).

### D-002: Incident lifecycle adds `New`; status changes are manual only
- **Status:** Accepted · **By:** User · **Date:** 2026-12-19 · **Labels:** Recommended · Cleanest · Fastest
- **Context:** The spec defines three statuses (Reviewed, Muted, Reopened), but a brand-new incident has no fitting status.
- **Decision:** Statuses are `New` (initial), `Reviewed`, `Muted` and `Reopened`. Only authorized people change a status. These are the allowed transitions:

  | From \ To | Reviewed | Muted | Reopened |
  |---|---|---|---|
  | New | ✓ | ✓ | — |
  | Reviewed | — | ✓ | ✓ |
  | Muted | ✓ | — | ✓ |
  | Reopened | ✓ | ✓ | — |

  A transition to the current status is rejected, and nothing ever returns to `New`. If a reviewed incident occurs again, its status does not change; instead the incident exposes `lastReviewedAt` and `occurrencesSinceReview`. That counter counts new occurrences whose `occurredAt` is after the latest review, and it resets each time the incident is marked Reviewed.
- **Rejected:** Automatic reopening. It conflicts with "Reviewed does not mean fixed" and would keep reopening known, accepted errors. It belongs with a future `Resolved` state (P5). Keeping exactly three statuses was also rejected, because "Reopened" on a first occurrence is confusing.

### D-003: Git with a remote, one branch per roadmap step, push at checkpoints
- **Status:** Accepted · **By:** User · **Date:** 2026-12-19 · **Labels:** Recommended · Cleanest
- **Decision:** `main` holds only checkpoint merges. Each roadmap step uses a `step/NN-name` branch. Every checkpoint is merged with `--no-ff`, tagged `cp-NN`, and pushed. At the end of a session the step branch is also pushed (WIP) so another PC can resume mid-step. Full procedure: [CONVENTIONS.md](CONVENTIONS.md).
- **Open item:** The remote URL hasn't been provided yet (IS-002).
- **Update 2026-12-19 (user):** "For now do it local, we will push it to GitHub later." Until the remote exists, checkpoints are merged and tagged locally, and pushing resumes once `origin` is added (see D-028).

### D-004: Repository layout
- **Status:** Accepted · **By:** User · **Date:** 2026-12-19 · **Labels:** Recommended · Cleanest
- **Decision:** The root folders are `properties/` (all non-code assets: `build/` MSBuild props and central package versions, `docker/` compose files and Postgres/Keycloak config, `scripts/`, `testing/` coverage settings and thresholds, `git-hooks/`), `src/` (production projects), `tests/` (test projects) and `docs/` (project memory). The root keeps only files that tools require there: the solution, `global.json`, `.editorconfig`, `.gitignore`, `.gitattributes`, `README.md`, `CLAUDE.md`, and a thin `Directory.Build.props` that imports from `properties/build/`.
- **Clarification 2026-12-19:** Hidden entries that tools look for only at the root also count as tool-required: `.config/dotnet-tools.json` (the local .NET tool manifest), `.dockerignore` (Docker build context = repository root), and `.github/` (GitHub Actions, D-028).

### D-005: .NET 10 LTS
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest · Fastest
- **Decision:** Target `net10.0` with C# 14. `global.json` pins SDK `10.0.405` with `rollForward: latestFeature`, so another PC with a newer 10.0 SDK still builds. .NET 10 is the current LTS release (supported until Nov 2028) and is already installed on this PC.
- **Amendment 2026-12-19 (Step 1):** `global.json` declares **`10.0.100` as the minimum**, still with `rollForward: latestFeature`. The SDK used is the highest installed 10.0.x, which is 10.0.405 on this PC. The reason: Docker SDK images and other PCs may carry a lower 10.0 feature band, and `latestFeature` never rolls backward.
- **Rejected:** .NET 11 (STS: shorter support, no gain for this product).

### D-006: Clean Architecture with feature slices (modular monolith)
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** There are four production layers plus a contracts project: `Domain` ← `Application` ← `Infrastructure` and `Api`, with `Contracts` holding the HTTP request and response models. Inside `Application` and `Api`, code is organized by feature (`Ingestion`, `Events`, `Incidents`, `Metrics`, `Administration`, `Audit`, `Identity`), not by technical type. Architecture tests enforce the dependency rule. Everything is deployed as a single service.
- **Rejected:** Microservices (operational cost with no benefit at this scale, Goal 8). Rejected as well: a single-project vertical-slice app (Fastest, but the boundaries become blurry and are hard to enforce).

### D-007: Minimal APIs, REST/JSON, OpenAPI, ProblemDetails
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest · Fastest
- **Decision:** ASP.NET Core Minimal API endpoint groups per feature, with typed results. URL versioning (`/api/v1`). JSON in camelCase, enums as strings, timestamps as ISO-8601 UTC. An OpenAPI 3.1 document is generated by `Microsoft.AspNetCore.OpenApi`, with the Scalar UI available in Development only. Errors use RFC 9457 ProblemDetails with stable `type` identifiers. The OpenAPI document is the contract for the front-end agent.
- **Rejected:** MVC controllers (more ceremony). gRPC (not browser-friendly for the front-end).

### D-008: PostgreSQL 18 + EF Core 10
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest · Fastest
- **Decision:** PostgreSQL 18 through `Npgsql.EntityFrameworkCore.PostgreSQL`. It's free to self-host, has strong transactional guarantees for incidents and audit, and offers native `percentile_cont` for p95, `jsonb` for contextual attributes, `INSERT … ON CONFLICT` for idempotency, and first-class Testcontainers support.
- **Rejected:** SQL Server (licensing for self-hosting, weaker upsert ergonomics). Elasticsearch/OpenSearch (it's a log-exploration product, which the spec puts out of scope, and it has weaker transactional guarantees). TimescaleDB (premature optimization, license nuances).
- **Scaling path:** Time-partition `events` when volume requires it (documented in ARCHITECTURE §12).

### D-009: Data access: EF Core + hand-written SQL for hot paths (CQRS-lite)
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Commands load and save aggregates through EF Core (change tracking, concurrency tokens). Queries project directly to read models (`AsNoTracking`). Hot paths use explicit SQL through Npgsql: bulk ingestion with `INSERT … SELECT FROM unnest(...) ON CONFLICT`, incident upserts, and metric aggregates. Application-layer interfaces (ports) are implemented in Infrastructure. There is no generic repository.

### D-010: Synchronous, transactional ingestion
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Fastest
- **Decision:** A batch request is validated, sanitized and stored in one database transaction (events insert → incident upsert → event-to-incident link). The response is returned only after commit, so `accepted` means durably stored. There is no message broker in the MVP.
- **Rejected for MVP:** An in-memory queue (it loses accepted events on a crash, which breaks Goal 7). A durable broker (extra infrastructure that only pays off at high scale).
- **Scaling path:** A durable queue (outbox or broker) between the receive and store steps, once measured throughput requires it.

### D-011: Idempotency through a required client `eventId`
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Every event carries an `eventId` (1–64 chars, `[A-Za-z0-9._:-]`) that is unique per source. The database enforces `UNIQUE (source_id, client_event_id)`, and inserts use `ON CONFLICT DO NOTHING`. A repeated event is reported as `duplicate`. It counts as accepted (nothing needs to be resent) but is never stored twice. Duplicates within one batch are detected before the insert.
- **Rejected:** Content hashing when the ID is missing. Two genuinely identical events would be merged, and the retry semantics would be unclear.

### D-012: Platform-managed per-source API keys
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Fastest
- **Decision:** An Administrator registers a source and creates one or more API keys for it. Several keys per source allow rotation without downtime. The key format is `obs_<keyId>_<secret>`: a public lookup ID plus a 256-bit random secret. Only a SHA-256 hash of the secret is stored, and it is compared in constant time. The key is shown once at creation. Keys can expire or be revoked individually. A source can be `Active`, `Disabled` (reversible) or `Revoked` (permanent). Requests use the header `Authorization: ApiKey <key>`. The source identity on every event comes from the credential, never from the payload.
- **Rejected:** OAuth client-credentials through Keycloak (Cleanest for token uniformity). It splits source management between Keycloak and the platform, and Workflow D expects administrators to manage sources in the platform.

### D-013: Authorization: roles → permission catalog, deny by default, record-level scope
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** There are four roles: `Operator`, `Auditor`, `Administrator` and `SuperAdministrator`. Roles are additive, and each maps to a static, versioned permission catalog (matrix in ARCHITECTURE §9.2). Every endpoint requires a named permission policy, and a fallback policy denies anything not explicitly allowed. Each user has a source scope (all sources, or an explicit list). Every query and command filters by that scope, and out-of-scope records return `404` so their existence isn't revealed. Privileged permissions (user, source and security management) also require an MFA-authenticated token (configurable `acr`/`amr` check). New users start with no roles and no source access. The first SuperAdministrator is bootstrapped from configuration.

### D-014: Incident identity
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended
- **Decision:** An exception event belongs to the incident keyed by `(source_id, environment, fingerprint)`. The fingerprint is `SHA-256(normalized exception type | normalized main location | normalized endpoint)`. The main location is the event's explicit `exception.location` or, failing that, the first stack frame, with line numbers, generic arity, compiler-generated names and addresses stripped. Line numbers are excluded so a redeploy doesn't split incidents. Incident severity is the **highest severity observed** and never automatically decreases. The incident title is derived as `<ExceptionType> at <location> (<endpoint>)`.
- **Known limitation (spec F4):** Different root causes with identical characteristics are grouped together. Users can always inspect the individual events.

### D-015: Concurrency control
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** (1) Incident status changes use optimistic concurrency through a dedicated `status_version` column; clients send `expectedVersion` and receive `409` on conflict. We don't use PostgreSQL `xmin`, because ingestion updates the counters on the same row and would cause false conflicts. (2) Ingestion inserts events sorted by `eventId` and upserts incidents sorted by key, so concurrent batches always lock in the same order and can't deadlock. (3) The whole ingestion transaction is safe to retry thanks to idempotency, and it is retried on serialization or deadlock errors.

### D-016: Sensitive data is sanitized before it is stored
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** A sanitization pipeline runs before persistence:
  1. Contextual attributes are restricted: limited count and size, scalar values only, keys matched against a denylist of sensitive names (password, secret, token, authorization, cookie, key, …) with an optional allowlist.
  2. Pattern detectors redact secrets in free text (messages, exception messages, stack traces, attribute values): JWTs, bearer and basic credentials, private-key blocks, cloud and access-key formats, our own `obs_` API keys, connection-string passwords, Luhn-valid card numbers. Email addresses are masked.
  3. Each event records how many values were redacted (never what they were).
  At read time, exception messages and stack traces are returned only to users with `events.read-exception-details`.
- **Rejected:** Storing raw data and masking it only on display. That violates S4 ("must not be retained").

### D-017: Append-only audit log
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** A single `audit_log` table holds three categories: `Incident`, `Administration` and `Security`. Entries are written in the **same transaction** as the change they describe. The database enforces append-only: triggers reject `UPDATE`, `DELETE` and `TRUNCATE`, and the application's database role has only `INSERT, SELECT`. Incident status history is also stored in `incident_status_changes` for the product's history view, because the spec requires audit history to be retained separately from ordinary status displays. Audit and security records never contain secrets or tokens.
- **Later (optional):** Hash-chaining entries for tamper evidence.
- **Extended by D-034:** `incident_status_changes` is append-only in the same way, and the triggers fire for every role, the owner included.

### D-018: Summary metrics computed on demand, cached briefly
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Fastest
- **Decision:** `GET /api/v1/metrics/summary` runs SQL aggregates: counts by severity, the top 10 endpoints by error count (Error + Critical), and `percentile_cont(0.95)` over request durations plus the sample size. Results are cached with `HybridCache` for a short TTL, keyed by period and source scope. `refresh=true` bypasses the cache. Every response echoes the exact period, `generatedAt`, and whether it came from the cache.
- **Scaling path:** Hourly rollup tables when uncached latency exceeds the targets. *Taken in Step 10: D-067.*

### D-019: Offset pagination
- **Status:** Accepted · **By:** Claude · **Labels:** Fastest
- **Decision:** `page` and `pageSize` (default 50, max 200) plus `totalCount`/`totalPages`, which the spec needs ("total number of matching records"). Paging depth is capped at `page × pageSize ≤ 10,000` to protect the database.
- **Alternative later:** Keyset (cursor) pagination (Cleanest at scale) if deep paging becomes common.

### D-020: Library policy
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Use framework built-ins first (DI, options, logging, rate limiting, ProblemDetails, OpenAPI, HybridCache, `TimeProvider`).
  - **Approved:** Npgsql + EF Core, FluentValidation, Scalar.AspNetCore, OpenTelemetry, xUnit v3, Shouldly, NSubstitute, Bogus, Testcontainers, coverlet, ReportGenerator, ArchUnitNET, Otp.NET (tests only), Stryker.NET (tool). Test databases are isolated by cloning a migrated template database, so Respawn isn't needed.
  - **Added in Step 3:** `Microsoft.AspNetCore.Authentication.JwtBearer` (Microsoft, the framework's own JWT handler). `Microsoft.Bcl.Cryptography` is pinned only to lift a vulnerable transitive version (IS-016). The E2E tests compute TOTP codes with a 20-line RFC 6238 helper instead of Otp.NET.
  - **Banned (license changed to commercial):** MediatR ≥ 13, AutoMapper ≥ 15, FluentAssertions ≥ 8, MassTransit ≥ 9. Use plain handlers, explicit mapping and Shouldly instead.
  - Package versions are managed centrally in `properties/build/`. NuGet vulnerability auditing is on, and its warnings fail the build.

### D-021: Testing strategy
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Five test tiers (unit, integration, functional, E2E, smoke) plus architecture tests. Tests that touch persistence use real PostgreSQL through Testcontainers, never the EF in-memory provider or SQLite. Coverage gates: overall line ≥ 85% and branch ≥ 80%; critical modules line ≥ 95% and branch ≥ 90%. A script enforces the gates locally and in CI. Mutation testing runs on critical modules in Step 9. Details: [TESTING.md](TESTING.md).

### D-022: Logging and telemetry
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Fastest
- **Decision:** `Microsoft.Extensions.Logging` with the JSON console formatter. OpenTelemetry traces, metrics and logs, with optional OTLP export configured through settings. Correlation follows W3C `traceparent`, plus `X-Correlation-ID` echoed on responses. Log hygiene rule: tokens, API keys and raw event payloads are never logged; tests verify this.
- **Rejected:** Serilog (extra dependency with no requirement that the built-ins don't meet).

### D-023: Packaging and local environment
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Fastest
- **Decision:** A multi-stage Dockerfile builds a non-root image on the chiseled ASP.NET runtime. `properties/docker/compose.yaml` runs the API, PostgreSQL and Keycloak (with the realm import) for development and self-hosting. Database migrations run on startup only in Development and Compose; production applies an idempotent SQL script or EF migration bundle.
- **Refined by D-030 (Step 2):** production uses the idempotent SQL script (`properties/scripts/migrations-script.ps1`), applied as the schema owner.
- **Rejected for now:** .NET Aspire (more moving parts; Compose is universal and easy for operators).

### D-024: Time and identifiers
- **Status:** Accepted (wire format refined by D-056) · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Timestamps are stored as `timestamptz` (UTC) and exchanged as ISO-8601 with `Z`. Ranges are half-open `[from, to)`. Code gets the current time only through `TimeProvider`; tests use `FakeTimeProvider`. Primary keys are UUIDv7 (`Guid.CreateVersion7()`), which are time-ordered and keep indexes local.

### D-025: Error handling
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended · Cleanest
- **Decision:** Expected outcomes (validation failure, not found, forbidden, conflict, rate limited) travel as `Result` values and are mapped to ProblemDetails at the API edge. Exceptions are only for unexpected failures. The global exception handler returns a generic 500 ProblemDetails with a `traceId` and never returns internal details (S4).
- **Wire format:** `type` is `urn:observability:problem:<code>`, and an extension member `code` carries the same short code (for example `validation-failed`) so clients can switch on it. `traceId` and `correlationId` are always present.

### D-026: Naming
- **Status:** Accepted · **By:** Claude · **Labels:** Cleanest · Fastest
- **Decision:** Root namespace and project prefix `ObservabilityPlatform` (`ObservabilityPlatform.Domain`, …). Solution file `ObservabilityPlatform.slnx` (XML solution format, the default in the .NET 10 SDK).

### D-028: Remote hosting and CI
- **Status:** Accepted · **By:** User (hosting) and Claude (CI) · **Date:** 2026-12-19 · **Labels:** Recommended · Fastest
- **Decision:** The repository stays **local-only** for now, and the user will push it to **GitHub** later. CI is therefore **GitHub Actions** (`.github/workflows/`). The workflow is written in Step 1 but can only run, and be verified, after the first push. That verification is tracked in IS-002.

### D-027: Docs-sync enforcement
- **Status:** Accepted · **By:** Claude · **Labels:** Recommended
- **Decision:** A versioned `pre-push` hook in `properties/git-hooks/` (enabled with `git config core.hooksPath properties/git-hooks`) refuses a push whose commits change `src/`, `tests/` or `properties/` without also changing `docs/`. Agents never bypass it (`--no-verify`) unless the user explicitly asks.

### D-029: Test runner and coverage collector
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 1) · **Labels:** Recommended · Cleanest
- **Context:** xUnit v3 4.x builds test projects as Microsoft.Testing.Platform (MTP v2) applications, and MTP v2 refuses the legacy VSTest integration of `dotnet test` on the .NET 10 SDK (IS-005).
- **Decision:** `global.json` switches `dotnet test` to MTP mode (`"test": { "runner": "Microsoft.Testing.Platform" }`). Test projects reference `xunit.v3`, `Shouldly` and `coverlet.MTP` (all in `properties/build/Tests.props`), with no `Microsoft.NET.Test.Sdk`, VSTest adapter or `coverlet.collector`. `properties/scripts/coverage.ps1` passes the coverlet options (included assemblies, EF migrations excluded) on the command line, then ReportGenerator merges the Cobertura files and the script enforces the D-021 gates.
- **Commands:** `dotnet test --project tests/<Project>`; one test or class with `--filter "FullyQualifiedName~Name"`.
- **Rejected:** Forcing VSTest back on (`IsTestingPlatformApplication=false`). It would be Fastest today, but it works against the defaults of both xUnit v3 and the .NET 10 SDK and would likely break on later updates.

### D-030: Database roles and least privilege
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended · Cleanest
- **Decision:** Two roles per platform database. The schema owner (`observability` in Compose) owns every object and only applies migrations: through `ConnectionStrings:PlatformMigrations` on startup (Development, Compose), with pooling off so no owner session stays open, or as the idempotent script in production (`properties/scripts/migrations-script.ps1`). The API connects as `observability_app` (`ConnectionStrings:Platform`) with the table privileges of ARCHITECTURE §6.3, which the migrations grant. Without `PlatformMigrations`, migrations fall back to `Platform`, which only works when that role owns the schema.
- **Consequences:** The fixed role name `observability_app` must exist before the first migration; the migration fails closed without it, and it uses no `DO` blocks to create it, because creating roles is an operator task (OPERATIONS.md). Each database accepts connections only from its own roles (the Compose init script revokes `CONNECT` from `PUBLIC`). The integration and functional tiers connect as the application role, and a test compares the grants on every table with the matrix.
- **Rejected:** One role that owns the schema and runs the API (Fastest, but a bug or injection could alter the schema or erase the audit log). Creating the role inside the migration (needs `CREATEROLE` for the migration user and hides an operator decision).

### D-031: Property-based tests with seeded generators
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended · Fastest
- **Decision:** Properties (normalization is idempotent, line numbers never change a fingerprint, text is always storable, and so on) are checked with `PropertyCheck.ForAll(seed, generate, property)`: 1,000 inputs from a `System.Random` with a fixed seed, so every run is reproducible and a failure names the seed, the run and the input. Every property test has its own seed.
- **Rejected:** FsCheck or CsCheck (Cleanest shrinking of failing inputs, but another dependency and a learning curve for little gain at this size). Revisit if properties get harder to diagnose.

### D-032: Event attribute values are strings
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended · Cleanest
- **Decision:** `events.attributes` is a `jsonb` object of string values (at most 32 keys, ARCHITECTURE §9.5). At ingestion (Step 4), JSON strings are kept; numbers and booleans are accepted and stored as their JSON text (`42`, `true`); `null`, arrays and objects are rejected for that attribute. Responses always return strings.
- **Why:** One value type keeps search, display and sanitization simple, and avoids type drift between sources sending `"42"` and `42` for the same key.

### D-033: Text that PostgreSQL can't store
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended · Cleanest
- **Context:** PostgreSQL rejects U+0000 in `text` and `jsonb`, and Npgsql refuses strings with lone UTF-16 surrogates. One such character in one event would fail the whole batch's transaction.
- **Decision:** The domain makes free text *storable* when it is created (`TextRules.ToStorable`): U+0000 and lone surrogates become U+FFFD and the length stays the same. This covers event messages and attribute values, exception type, message, stack trace and location, operation names, status-change notes, profile text from tokens and audit text. Identifying values (event ID, correlation ID, environment, source name, OIDC issuer and subject, key labels and source descriptions for control characters) keep their strict validation. Every cut to a maximum length (`TextRules.Cut`/`Truncate`) keeps surrogate pairs whole.
- **Rejected:** Rejecting such events (loses real failure data for one stray character) and stripping the characters (changes lengths and hides that something was replaced).

### D-034: Schema conventions
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended · Cleanest
- **Decision:** One EF Core convention names everything in snake_case with a kind prefix (`pk_`, `fk_`, `ix_`, `ux_`, `ck_`). Every domain rule that fits in one row is repeated as a check constraint, and every enum has a `BETWEEN` check, so data written outside the application is still valid. Foreign keys are `RESTRICT` and exist only for structural links; `*_by_user_id` columns have none, because history and audit must keep who acted, with the name at the time. `incident_status_changes` is append-only like `audit_log` (extends D-017). `/health/ready` fails while a migration is pending. Details: ARCHITECTURE §6.
- **Rejected:** Foreign keys from history to users (would block ever removing or merging users, and history already copies the display name).

### D-035: Lenient endpoint normalization
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 2) · **Labels:** Recommended
- **Context:** The first design accepted only known HTTP methods. Real sources send request lines (`GET /x HTTP/1.1`), absolute URLs, extension methods (`PROPFIND`) and non-HTTP operation names.
- **Decision:** A path or absolute `http(s)` URL, optionally after one word of letters (the method), is a request and becomes `METHOD /path/template`; anything else is an operation name with whitespace collapsed (a URL-like name loses its query and fragment). Only unusable values are rejected: empty, more than 2,048 characters, control characters, or more than 300 characters after normalization. Rules: ARCHITECTURE §7.3.
- **Rejected:** Rejecting unknown methods (Cleanest data, but it drops real events at ingestion over a label).

### D-036: Auditors don't see exception details (resolves P-002)
- **Status:** Accepted · **By:** Claude (the user asked for the remaining steps to be done without questions) · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended · Cleanest
- **Decision:** `events.read-exception-details` (exception message and stack trace) stays with Operators and SuperAdministrators. Auditors see events, incidents and metrics without those fields. If an organization wants Auditors to see them, it is one line in `PermissionCatalog`, or a person can hold both roles (§9.2).
- **Why:** Stack traces can carry internal paths, data values and fragments of secrets that the sanitizer missed; Auditors need to see *that* something happened and who acted, not the internals (least privilege, S2).
- **Rejected:** All Auditors see details (Fastest, but widens exposure of the most sensitive field for no audit need).

### D-037: A multi-factor sign-in is recognized from `amr`
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended · Fastest
- **Context:** The 🔐 permissions need proof of a multi-factor sign-in (S3). Keycloak's default flows put `acr: "1"` in every token and no `amr` at all; real step-up (`acr` levels) needs per-client level-of-authentication mappings and `acr_values` handling in the front-end.
- **Decision:** The dev realm's own flows (`browser with mfa`, `direct grant with mfa`) record how the person signed in in `amr` (`pwd`, plus `otp` after a one-time code), and require OTP from every member of the `platform-admins` group. The API accepts a token as multi-factor when one of `Authentication:Mfa:AcceptedAmrValues` (default `otp`, `mfa`, `hwk`) is in `amr`, or one of `AcceptedAcrValues` (default none) is the `acr`. Another identity provider is supported by configuration only. A token without it gets `403 mfa-required` on 🔐 actions; the remedy is a second factor for that account (group membership in Keycloak), then a new sign-in.
- **Rejected:** `acr`-based step-up (Cleanest by the standard, but more moving parts in Keycloak and the front-end for the same protection; it can be switched on later through `AcceptedAcrValues` without code changes).

### D-038: Deny by default without hiding 404 and 405
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended · Cleanest
- **Decision:** The fallback authorization policy needs a signed-in person **and** an endpoint that declared its own policy (`RequirePermission`, `RequireSignedInUser`, `RequireSourceApiKey` or `AllowAnonymous`). An endpoint without one is refused (`401`/`403`) and recorded as `endpoint without access policy`. Requests that match no route are not endpoints, so they pass the fallback and still answer `404`/`405`. A functional test enumerates every endpoint and fails if one has no declared policy or is missing from the authorization matrix.
- **Rejected:** A plain "authenticated user" fallback (an endpoint that forgot its permission would be open to every signed-in person); refusing unknown routes with `401` (hides `404`/`405` from callers that are signed in, and from the error contract).

### D-039: First users get their roles from configuration
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended · Fastest
- **Decision:** `Bootstrap:SuperAdministratorSubject` names the subject (the OIDC `sub`; the API trusts one issuer) that becomes SuperAdministrator on sign-in **while no active SuperAdministrator exists**, audited as `bootstrap.super_administrator_applied`. `Bootstrap:Users` lists subjects with initial roles and source scope, applied only when that person is provisioned (first sign-in), and noted in the `user.provisioned` audit entry. Later changes go through user administration (Step 8). Invalid settings stop the API at startup. Development settings give the dev realm's users their roles; production starts with the super-administrator subject only.
- **Rejected:** A seed migration or an admin CLI (more code and an extra deployment step for a one-time action); roles from Keycloak token claims (would split role management across two systems and bypass the platform's audit).

### D-040: Security events and key usage are written by a background flusher
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended
- **Decision:** Refused requests (`security.authentication_failed`, `security.access_denied`, `security.mfa_required`) are counted in memory per minute and per group (action, actor, target, reason, client IP); one audit row per group carries the count, the first time and the first correlation ID. At most 5,000 groups a minute are kept; the rest of that minute are counted in one anonymous overflow row per action. API-key last uses are collected the same way, at most one write per key a minute. A hosted service writes finished minutes every 10 seconds and everything at shutdown; a failed write keeps the data in memory for the next run.
- **Consequences:** Memory stays bounded under a credential flood, and refusals never wait for the database. A crash loses at most the counts of the last minute or so (the audit of *changes* is unaffected: it is written in the same transaction as the change). Several API instances each write their own rows.
- **Rejected:** One audit row per refusal (a flood of bad credentials becomes a flood of writes); a queue or extra table (more moving parts for counts).

### D-041: Token validation settings
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 3) · **Labels:** Recommended · Cleanest
- **Decision:** `Authentication:Authority` is both the expected issuer and, by default, where the OIDC metadata is read; `Authentication:MetadataAddress` can point at an internal address instead (Docker Compose reads Keycloak over the Compose network while tokens carry the browser-facing issuer). `RequireHttpsMetadata` defaults to `true`; only the local stacks turn it off. Audience `observability-api`, signed tokens with an expiry, clock skew at most 30 s (startup fails otherwise). Claim names stay as issued (`MapInboundClaims = false`). Challenges are a plain `WWW-Authenticate: Bearer` without error details, and rejected tokens are recorded with a fixed reason, never the token or the exception message.

### D-042: Each submitted event is read on its own
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Cleanest
- **Decision:** The endpoint parses the body once (`JsonDocument`, depth ≤ 16) instead of model binding, so one malformed event can't fail the others. Only a body that isn't an object with an `events` array of 1–500 entries is refused as a whole (`400 validation-failed` with `errors.events`). Each event collects **every** reason it is invalid (`required`, `invalid-type`, `invalid-value`); domain rules still run on the valid fields thanks to placeholders. Field names match ignoring case; a field given twice is an error; unknown fields are ignored; `source`, `sourceId` and `sourceName` are ignored with a warning (F7). `occurredAt` needs an explicit offset and must be within the configured window. Warnings: `redacted`, `ignored`, `not-allowed`, `unrecognized` (an unknown `errorCategory` is stored as `Other`). Statuses are PascalCase like every enum (`Accepted`, `Duplicate`, `Rejected`); `errors`/`warnings` are left out when empty. The first valid copy of an `eventId` in a submission is the one stored; later copies are `Duplicate`.
- **Rejected:** Binding to typed DTOs (one bad value fails the whole request); rejecting unknown fields (breaks older senders when the contract grows).

### D-043: Sanitizing events before they are stored
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Cleanest
- **Decision:** Attribute names are compared lowercased without `_ - .`; sensitive names (containing `password`, `secret`, `apikey`, `authorization`, `cookie`, …, ending with `token`, `pwd`, `otp`, …, or exactly `key`, `pin`, `sig`, …, plus `Ingestion:SensitiveAttributeNames`) keep the attribute with the value `[REDACTED:attribute]`; an optional `Ingestion:AllowedAttributeNames` drops the others with a warning. Every free-text field (message, endpoint, correlation ID, exception type/message/stack/location, attribute values) goes through ordered detectors: private keys, JWTs, our `obs_` keys, cloud and SaaS access-key formats, `Authorization`/`Cookie` headers, bearer and basic credentials, URL passwords, `password=`-style assignments, Luhn-valid card numbers, and e-mail local parts (masked as `***`). Matches are found on the original text, overlaps merged (one count per merged span) and replaced by `[REDACTED:<kind>]`; markers are never matched again, so redaction is idempotent (property-tested). Length limits apply to the text **as sent**; a value made longer by a marker is cut back to the column limit. Regexes use `RegexOptions.NonBacktracking` (linear time, S6). The per-event `redaction_count` and a per-field warning tell the sender what happened.
- **Rejected:** Dropping events that contain secrets (loses the evidence of the failure); a third-party scanner (licence and footprint for a well-bounded list).

### D-044: Request body limits
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Cleanest
- **Decision:** `RequestLimits:MaxBodyBytes` (64 KiB) applies to every endpoint; an endpoint can declare its own with `RequestBodyLimit` metadata (ingestion: `RequestLimits:MaxIngestionBodyBytes`, 5 MiB). A middleware right after CORS refuses a larger `Content-Length` with `413 payload-too-large` before authentication, and otherwise sets Kestrel's per-request `MaxRequestBodySize`, so bodies without a length (chunked) are stopped while they are read. The ingestion endpoint also counts bytes as it reads, so the limit holds on hosts without that feature (the in-process test server). Both limits must be between 1 KiB and 100 MiB.
- **Rejected:** One global Kestrel limit (either too small for ingestion or too large for everything else).

### D-045: Per-source rate limiting of ingestion
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Fastest
- **Decision:** ASP.NET Core's rate limiter with a token bucket per source ID (from the API key), `RateLimits:Ingestion` = burst 40, 20 per second, no queue. It runs after authentication, so failed credentials never take tokens and one source can't starve another. A refusal answers `429 rate-limited` with `Retry-After` in whole seconds (at least 1) and is recorded through the security-event aggregator as `security.rate_limited` (actor: the source, target: the endpoint, note `rate limit exceeded`). Limits are per API instance.
- **Rejected:** A distributed limiter (Redis) before more than one instance exists (Step 10 notes the scaling path); limiting by client IP (sources behind NAT would share a bucket).

### D-046: Bulk insert with `unnest` and a retry on deadlocks
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Fastest
- **Decision:** All candidate events of a submission are written by one statement: one typed array parameter per column, `unnest(…) WITH ORDINALITY`, ordered by `(source_id, client_event_id)`, `ON CONFLICT (source_id, client_event_id) DO NOTHING RETURNING id`. Only the returned IDs are reported as `Accepted`, so concurrent retries of the same events store each once. The transaction is retried up to 3 times on `40P01` (deadlock) or `40001` (serialization failure) with a 25–75 ms jittered wait (warning log `120`). The consistent order means concurrent submissions don't deadlock each other (integration-tested with 6 parallel submissions of the same 200 events); a deadlock with other work is retried (integration-tested with a forced deadlock). Step 4 stores events without an incident; Step 6 adds the incident upsert to the same transaction.
- **Rejected:** EF Core `AddRange` + `SaveChanges` (no `ON CONFLICT`, one round trip of parameters per row); `COPY` (no conflict handling).

### D-047: Access rules in the OpenAPI document
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 4) · **Labels:** Recommended · Cleanest
- **Decision:** The document declares two security schemes, `Bearer` (HTTP bearer, JWT) for people and `ApiKey` (the `Authorization` header) for sources. Each protected operation lists the one scheme its policy accepts; permission-protected operations also carry `x-required-permission` and `x-requires-mfa`. Public operations have no requirement. Generated clients and the Scalar reference therefore know how to call each operation.

### D-048: Event search contract
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 5) · **Labels:** Recommended · Cleanest
- **Decision:** `GET /api/v1/events` takes `from`, `to`, `severity`, `errorCategory`, `sourceId`, `endpoint`, `correlationId`, `sort`, `page` and `pageSize`.
  - **Times** must carry an offset or `Z` (minutes, seconds or up to 7 decimals); in a query string `+` must be sent as `%2B`, and the error message says so. The period defaults to the last 24 hours, may not exceed 30 days, is half-open and is echoed in UTC as `period`.
  - **Several values** of one filter are sent by repeating the parameter (`severity=Error&severity=Critical`, the OpenAPI default) and add up (OR); different filters must all match (AND). Enum names are case-insensitive; blank values count as not given; values are trimmed.
  - **Endpoint** goes through the same normalization as ingestion, then must match exactly (`get /api/orders/42` finds `GET /api/orders/{id}`). **Correlation ID** matches exactly, case-sensitively.
  - **Sort** `Newest` (default: `occurred_at DESC, id DESC`) or `Longest` (duration first, events without one last, then newest).
  - **Errors:** every invalid value is reported at once as `400 validation-failed`, each under its parameter; a `page` that isn't a number is the generic `400 bad-request` (it fails before the handler).
  - **Scope:** at most 50 `sourceId` values. One outside the person's scope gets the same message as one that doesn't exist, so source IDs can't be probed; for people with all sources the IDs are looked up. Out-of-scope and unknown event IDs both answer `404`.
  - **Details:** without `events.read-exception-details`, the exception's `message` and `stackTrace` are `null` and `exceptionDetailsHidden` is `true`; `type` and `location` stay (D-036).
  - **List items** carry `hasException` and `exceptionType`, so a list shows what failed without opening each event. `environment` is `null` when the sender gave none (stored as `''`).
  - **Shared building blocks** for Steps 6–8: `SourceScope` (from `SignedInUser.Scope`), `WithinScope` (adds `source_id = ANY(@ids)` to a query) and `SourceFilter` (checks requested sources).
- **Rejected:** comma-separated values (`severity=Error,Critical`: not what OpenAPI clients and ASP.NET binding produce by default); prefix or pattern matching on endpoints (needs a trigram index; the normalized exact match covers "by endpoint"); `403` for an out-of-scope source filter (would confirm that the source exists).

### D-049: Development seed data
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 5) · **Labels:** Recommended · Fastest
- **Decision:** `properties/scripts/seed.ps1 [-Events 100000] [-Days 30] [-RandomSeed 0.42]` starts the Compose database if needed and runs `properties/testing/seed/events.sql` as the schema owner, then `VACUUM (ANALYZE)`. The SQL creates three sources with fixed IDs (`Seed Orders API`, `Seed Payments API`, `Seed Inventory Worker`) and generates events in one statement: daily traffic shape, severities about 80/12/7/1 %, realistic endpoints, statuses, durations (`random_normal`), categories, exceptions on most failures, correlation IDs and a few redactions. The same seed gives the same data; a new run adds new events (fresh `eventId`s). Rows follow the domain rules (normalized endpoints, fingerprints computed as in `Signature.Fingerprint`, UUIDv7 IDs) and are inserted in time order. Exception events get no incident (Step 6 links them). 1,000,000 events take about 4 minutes on the main dev PC. The integration plan tests run the same script with 60,000 events and check that the rows are what the platform would store.
- **Rejected:** seeding through the ingestion API (it refuses events older than 7 days, and the per-source rate limit makes a million events take hours); a C# generator (slower, and the SQL is one statement anyone can read).

### D-050: Search indexes, checked with `EXPLAIN`
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 5) · **Labels:** Recommended
- **Decision:** Measured with `EXPLAIN ANALYZE` on 1,000,000 seeded events over 30 days (ARCHITECTURE §6.1). The Step 2 indexes served most searches in milliseconds; two shapes were slow: counting errors over 30 days (781 ms, sequential scan) and the longest events over 30 days (2.9 s, sequential scan plus sort). Added:
  - `ix_events_severity_occurred_at (severity, occurred_at DESC)`;
  - `ix_events_error_category_occurred_at (error_category, occurred_at DESC) WHERE error_category IS NOT NULL`;
  - a stored generated column `duration_sort = COALESCE(duration_ms, -1)` with `ix_events_duration_sort_occurred_at_id (duration_sort DESC, occurred_at DESC, id DESC)`, so "longest first, then newest" is one index scan. A stored column, not an expression index, because EF Core orders by it directly and PostgreSQL 18 can't index virtual generated columns.
- **Result:** every measured search now takes at most about 33 ms at 1,000,000 events; the longest events over 30 days went from 2.9 s to 0.08 ms, and the capped error count from 781 ms to 12 ms (ARCHITECTURE §6.1). The migration rewrites `events` once (71 s at 1,000,000 events on the dev PC, OPERATIONS §1.2).
- **Guarded by:** `EventSearchPlanTests` (integration) seed 60,000 events and check, for each search shape and both scope kinds, that the page is read through an accepted index and never by a sequential scan of `events`, and that the count is a bounded `Limit` under an `Aggregate`.
- **Rejected:** an index per filter combination (slower ingestion for little gain); BRIN on `occurred_at` (cheap range scans but no ordering for the page).

### D-051: Capped total count
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-19 (Step 5) · **Labels:** Recommended · Fastest
- **Decision:** The search counts at most 10,000 matches (`count(*)` over the filter with `LIMIT 10001`), the same number as the paging depth (D-019). Beyond it `totalCount` is 10,000 and `totalCountCapped` is `true`, which the UI shows as "10,000+"; `totalPages` comes from the capped count, so every page it promises can be read. A unit test pins `MaxTotalCount == PageRequest.MaxDepth`.
- **Why:** counting every match over 30 days took 0.5–0.8 s at 1,000,000 events and grows with the table; the cap bounds it.
- **Rejected:** an estimate from the planner or `pg_class.reltuples` (wrong as soon as filters apply); no total at all (the UI needs "page X of Y").

### D-052: Smoke read-back with a pre-obtained token
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 5) · **Labels:** Recommended · Cleanest
- **Decision:** The smoke test that reads its own event back (search by a fresh correlation ID, then open it) acts as a **smoke user**: an Operator limited to the smoke source. The run receives that user's access token in `SMOKE_ACCESS_TOKEN`, obtained by whatever runs the smoke tests (a pipeline step, an operator), just before the run. The smoke project never holds a password, a client secret or a sign-in flow, and the test is skipped without the token, so a smoke run stays safe for any environment.
- **Rejected:** a password (direct-access) grant from the smoke tests (needs a realm client that allows it in production, and a stored password); a client-credentials service account (people endpoints only accept people, D-012).

### D-053: Sources a person can see
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 5) · **Labels:** Recommended · Cleanest
- **Decision:** `GET /api/v1/me/sources` (policy: any active signed-in person) lists the sources inside the caller's scope as `{ id, name, status }`, ordered by name ignoring case, then ID, and paged like every list (D-019). Disabled and revoked sources are included with their status, because their events stay searchable. A person without sources gets an empty list. It sits under `/me` because it describes the caller's own access, next to `sourceScope` in `GET /me`, which has IDs but no names.
- **Why:** filtering events (and later incidents and metrics) by source needs source names, but `GET /admin/sources` requires `sources.read`, which Operators and Auditors don't have. Found while writing the CP-05 hand-off.
- **Rejected:** names inside `GET /me` (unbounded for people with every source, and `/me` is read on every page load); giving `sources.read` to investigators (it also shows keys and administrative fields); building the choices from search results only (sources without recent events couldn't be chosen).

### D-054: Incident grouping at ingestion
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 6) · **Labels:** Recommended · Cleanest
- **Decision:** In the same transaction as the event insert, `EventStore` groups the **newly stored** exception events (duplicates were not stored, so they never count) by key `(source, environment, fingerprint)` and runs one statement: `INSERT … ON CONFLICT (key) DO UPDATE` over one row per key, in key order, then links each new event to its incident (`UPDATE events SET incident_id`, the only column the application role may change). A new key opens an incident (status `New`, version 1, title and parts from `IncidentSignature`); a known key widens `first_seen_at`/`last_seen_at`, keeps the highest severity, adds the occurrences, and adds to `occurrences_since_review` those that occurred after `last_reviewed_at`. The status never changes here (D-002). An integration test replays random submissions with duplicates and reviews and compares every incident with the domain model after each one; another runs six submissions at once (exact counts, no deadlock, no retry).
- **Reviews:** a status change is a normal EF update guarded by `status_version`, which ingestion never touches, so the two never conflict. A review sets `occurrences_since_review` to 0 and always writes it, even when the person's copy already said 0, because ingestion may have counted an occurrence since the incident was read.
- **No backfill:** exception events stored between CP-04 and CP-06 have no incident. There is no production data from that time; a development database can be recreated (`down -v`) and seeded again, and the seed script now builds incidents the same way.
- **Rejected:** one statement per event (round trips and lock churn); a trigger on `events` (hides the rule from the code and its tests); incident creation in a background job (counts would lag behind and need their own failure handling).

### D-055: Incident list and review contract
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 6) · **Labels:** Recommended · Cleanest
- **Decision:**
  - `GET /api/v1/incidents`: optional `from`/`to` on the last time an incident was seen (one bound is enough, no maximum: there is one incident per failure, not per occurrence), `status`, `severity` and `sourceId` (repeat for several), `endpoint` (normalized, exact), `sort` = `LastSeen` (default) or `Occurrences`, paging (D-019). Every invalid value is explained under its parameter, as for events (D-048, shared `QueryReader`). Totals are exact.
  - List items and details carry what spec F4 lists: title, exception type and location (`null` when unknown), endpoint, environment (`null` when none), source, severity (the highest seen), first and last seen, count, status and `statusVersion`, last review and occurrences since. Details add `statusChangedAt`, `statusChangedBy` (the name at the time of the change, from the history) and `allowedNextStatuses`, so a UI offers only allowed moves.
  - `GET /incidents/{id}/events`: the incident's events, newest first, as event list items, with the event search's capped total.
  - `GET /incidents/{id}/history` (`incidents.read-history`): newest first, paged; each entry has from, to, when, who and the note.
  - `POST /incidents/{id}/status-changes` (`incidents.change-status`) with `{ status, note, expectedVersion }`: a missing or unknown `status` or a missing `expectedVersion` is `400`; a stale version is `409 concurrency-conflict`; a move D-002 doesn't allow (including back to `New`, or to the same status) is `409 invalid-status-transition`; outside the scope `404`. The answer is the updated incident. The incident, the history row and the audit entry (`incident.status_changed`, before/after status and version, the note) are saved together.
- **Rejected:** a default period for incidents (an old incident that keeps happening would disappear from the list); `PATCH /incidents/{id}` (a status change is a recorded action with a note, not an edit of fields); `If-Match` headers for the version (harder to use from a browser than a body field, and the version is already part of the incident).

### D-056: Time format on the wire
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 6) · **Labels:** Recommended · Fastest
- **Decision:** Responses keep System.Text.Json's format for `DateTimeOffset`: UTC with an explicit offset, `2026-12-19T10:15:30.123+00:00`, with trailing zeros of the fraction left out. Requests accept `Z` or any offset. Clients parse times as ISO-8601 rather than matching on `Z`. This refines D-024, which said "with `Z`"; the behaviour has been the same since CP-03 (IS-029).
- **Rejected:** a custom converter that writes `Z` (changes every response and every stored audit snapshot for no gain in meaning).

### D-057: Summary metrics contract
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 7) · **Labels:** Recommended · Cleanest
- **Decision:** `GET /api/v1/metrics/summary` (`metrics.read`) takes `from`, `to`, `sourceId` (repeat, at most 50, inside the scope) and `refresh`. Without `to`, the period ends at the **next whole minute** (and starts 24 hours earlier), so requests within the same minute ask for the same period and share a cached result; the period may not exceed 30 days and is always echoed. The answer is `{ period, generatedAt, fromCache, eventsBySeverity, topFailingEndpoints, requestDuration }`:
  - `eventsBySeverity`: every severity, zero-filled, keyed by its name (`Information`, `Warning`, `Error`, `Critical`), in that order.
  - `topFailingEndpoints`: at most 10 `{ endpoint, errorCount }` counting Error and Critical events that have an endpoint, most first; ties in byte order of the endpoint (`COLLATE "C"`), the same on every server.
  - `requestDuration`: `p95Ms` = PostgreSQL `percentile_cont(0.95)` over the events with a duration (linear interpolation), `null` without any, and `sampleSize`.
  - Field names and descriptions never speak of availability, uptime or health (spec F6); tests check both.
- **Rejected:** the period ending exactly at "now" (every request a different period, so the cache never helps); a list of severities instead of an object (a UI looks values up by name).

### D-058: Summary cache
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-20 (Step 7) · **Labels:** Recommended · Fastest
- **Decision:** `Microsoft.Extensions.Caching.Hybrid` (D-020's built-in HybridCache), in memory only, entries kept for `Metrics:CacheSeconds` (1–3,600, default 30; validated on start). The key is the exact period (UTC ticks), a hash of the person's scope (`all` or the sorted source IDs) and a hash of the chosen sources, so people with different scopes never share a result. `refresh=true` computes again and replaces the entry; `fromCache` tells whether this answer reused one, and `generatedAt` keeps the time it was computed. The three aggregates are sent as one batch in a read-only `REPEATABLE READ` transaction, so they describe the same snapshot. The transaction sets `work_mem` to 64 MB so the percentile's sort stays in memory, and the percentile reads `duration_sort` (`>= 0` exactly when there is a duration), so it comes from the duration index alone (ARCHITECTURE §7.6 has the measurements). *Since Step 10 the whole hours come from hourly counts (D-067), and `work_mem` is no longer changed.*
- **Consequences:** each API instance has its own cache (D-018's scaling path: a distributed L2 later). Cached numbers can be up to `CacheSeconds` old, which the answer says.
- **Rejected:** caching per person (two people with the same scope would compute the same numbers twice); no cache (every page view would run three aggregates over up to 30 days).

### D-059: Keycloak sign-in failures stay in Keycloak (resolves P-005)
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 8) · **Labels:** Fastest
- **Decision:** `GET /security/activity` shows what the platform's API refused: bad or expired tokens and API keys, missing permissions, missing second factors, rate limiting. Wrong passwords and wrong one-time codes never reach the API; they stay in Keycloak's event log and admin console. The OpenAPI description of the endpoint says so.
- **Why not the Cleanest option now:** reading them needs a Keycloak service account with `view-events` (a second privileged credential in the API), polling, and mapping of another product's events, for information that administrators can already see. Nothing in the MVP's acceptance outcomes needs it. The audit log can take them later without a contract change (another `security.*` action).

### D-060: User administration rules
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 8) · **Labels:** Recommended · Cleanest
- **Decision:**
  - `GET /admin/users` (`users.read`): optional `query` (part of the name or e-mail address, ignoring case; `%` and `_` are ordinary characters), `status`, `role`, paging. Ordered by name with PostgreSQL's `und-x-icu` collation, so the order doesn't depend on how a database was created. `GET /admin/users/{id}` adds the identity at the sign-in provider, the resulting permissions and the named sources.
  - `PUT …/roles` and `PUT …/source-access` replace the whole set (`users.manage` with MFA). Sending the same set again is harmless. Unknown roles and unknown sources are `400` under their field; `allSources: true` with a list is refused.
  - `POST …/disable` and `…/enable`: repeating one is `409 conflict`. A disabled person is refused from their next request on, even with a valid token.
  - **Privilege rules** (`PrivilegeRules`, `403 forbidden` with the reason): nobody changes their own roles, source access or status; only a SuperAdministrator grants or removes Administrator or SuperAdministrator, or changes anything about someone who holds one of them.
  - **One active SuperAdministrator always stays** (`409 conflict`). Because nobody can change themselves, this can only be broken by two people demoting each other at the same moment, so the count is read under a transaction-level PostgreSQL advisory lock, taken only for changes that remove an active SuperAdministrator.
  - Every change writes its audit entry, with before and after, in the same transaction.
- **Rejected:** `POST`/`DELETE` for single roles (two half-applied requests can leave a state nobody asked for, and the audit shows fragments); letting Administrators manage each other (one compromised administrator could lock out the rest); a database constraint for the last SuperAdministrator (PostgreSQL can't express it without a trigger that takes the same lock).

### D-061: Audit and security queries
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 8) · **Labels:** Recommended · Cleanest
- **Decision:**
  - `GET /audit` (`audit.read`): `from`/`to` as for events (default the last 24 hours, at most 30 days, echoed), `category` and `action` (repeat for several), `actorId`, `targetType` and `targetId` (needs `targetType`), paging; newest first; the total stops at 10,000 (`totalCountCapped`, as in D-051). Each entry has the actor with the name at that time, the target, `before`/`after` as JSON, the note, the outcome, the correlation ID and the client IP.
  - `GET /security/activity` (`security-events.read`): the same period and paging, `action` limited to `security.*`. Failures are stored counted per minute (D-040), so `totals`, `topActors` and `topClientIps` add those counts: they count requests, not rows. All four totals are always present.
  - Both views are read-only. No endpoint changes or deletes audit records, and the application's database role can't either (D-017).
  - A functional test performs **every** audited action for real and finds it through `GET /audit`; a new action without such a proof fails the build.
- **Consequences:** auditors see every source's records, whatever their source access: the audit log is about people and the platform, and it holds no event contents.
- **Rejected:** free-text search over `before`/`after` (needs another index, invites putting data into the audit to search for it); an export endpoint (Phase 2).

### D-062: Data retention and controlled cleanup (resolves P-001)
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 9) · **Labels:** Recommended · Cleanest
- **Context:** S8 asks for documented periods, a separate rule for audit history, and a cleanup that is controlled and never silent. Automated cleanup is P3.
- **Decision:** the periods and rules are in [DATA-RETENTION.md](DATA-RETENTION.md). `properties/scripts/retention-cleanup.sql` applies them when the database owner runs it: it ends with `ROLLBACK` as delivered, needs an approver's name, respects legal holds per source, and writes a `retention.cleanup` audit entry in the same transaction. It lifts the append-only triggers only inside that transaction.
- **Consequences:** the periods live in the script and the policy, not in an application setting: a setting that nothing reads would promise a cleanup that doesn't happen. A unit test keeps the two equal and requires a rule for every table. The user can still change the periods.
- **Rejected:** a scheduled job in the API (needs delete rights for the application role, which D-017 and D-030 refuse on purpose; P3 can add a separate job with its own role, and partitions make it cheap); keeping review history longer than its incident (the audit log already has every status change for 7 years).

### D-063: Security hardening
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 9) · **Labels:** Recommended · Cleanest
- **Decision:**
  - **People's rate limit:** a token bucket per person (`RateLimits:People`, default 10 requests/s, burst 40) over all endpoints for people. `RequirePermission` and `RequireSignedInUser` add it with the access rule, so no endpoint can miss it. The burst is 40 instead of the planned 20, because one page of the front-end can send several requests at once. Refusals name the person in `security.rate_limited`.
  - **Request timeout:** `RequestLimits:Timeout` (default 30 s, 1 s to 10 min). The request and its database query are cancelled, and the answer is `504` with the new code `timeout`. A database command that gives up first gets the same answer.
  - **Reverse proxy:** `ReverseProxy:KnownProxies`/`KnownNetworks`/`ForwardLimit`. Without them `X-Forwarded-*` is ignored, also from this machine, because anyone can send it. The forwarded host name is never used.
  - **HTTPS:** `Strict-Transport-Security` for one year when the client's own connection was HTTPS, never for localhost. Redirecting HTTP to HTTPS is the proxy's job.
  - **Database TLS:** `Database:RequireTls` is `true` by default: the API doesn't start unless every connection string has `SSL Mode` `Require`, `VerifyCA` or `VerifyFull`, since Npgsql's default silently falls back to plain text. Development, Compose and tests switch it off explicitly.
  - **Headers and CORS:** `Cross-Origin-Resource-Policy: same-origin` added, Kestrel's `Server` header removed, CORS limited to the methods that exist (`GET`, `POST`, `PUT`).
  - **Dependencies:** a known vulnerability already breaks the build (`NuGetAudit`); a weekly CI run finds new ones without a code change, and Dependabot proposes updates. A container image scan stays optional: the base image has no shell or package manager, and Dependabot follows it.
- **Consequences:** an existing deployment must add `SSL Mode` to its connection strings, or set `Database__RequireTls=false` on purpose. Floods without valid credentials are the proxy's job (THREAT-MODEL §3).
- **Rejected:** trusting forwarded headers from any address (lets callers forge the address in security records); one limit for people and sources together (they have very different patterns).

### D-064: Mutation testing
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 9) · **Labels:** Recommended · Fastest
- **Decision:** `mutation.ps1` runs Stryker.NET on `Domain` and `Application` with the unit tests and fails below 80%. All mutators count, message texts included. It runs weekly in CI and before a checkpoint that changes these projects, not on every push, because it takes minutes per project.
- **Rejected:** mutating `Infrastructure` and `Api` too (their proofs are integration and functional tests; each mutant would need PostgreSQL, which takes hours); ignoring string mutations (a better score without better tests).

### D-065: Production hosting (resolves P-003)
- **Status:** Accepted · **By:** Claude (the user's standing instruction) · **Date:** 2026-12-22 (Step 10) · **Labels:** Recommended · Fastest
- **Decision:** `properties/docker/production/` is a complete stack for one Linux VM: Traefik, the API, Keycloak and PostgreSQL 18.
  - Only the proxy publishes ports. PostgreSQL is on an internal network, so the connection to it stays without TLS (D-063 allows that only on the same host).
  - **Traefik** ends TLS (certificates from Let's Encrypt or from files), redirects HTTP, limits requests per client address (100 per second, burst 200) and lets only `ADMIN_NETWORKS` reach Keycloak's admin console and `master` realm. It refuses encoded separators in paths and drops header names that imitate the forwarded ones.
  - The proxy has a fixed address, the only one whose `X-Forwarded-*` the API and Keycloak believe.
  - `production-realm.ps1` derives Keycloak's realm from the development one, without its users, test client, localhost addresses and reusable codes, so the sign-in rules exist once.
  - The schema is applied by the idempotent script as the owner; the API never gets the owner's password.
  - `backup.sh` dumps both databases daily and keeps at most 35 days, matching DATA-RETENTION.
- **Consequences:** one server is one point of failure: when it is lost, the platform is down until a restore, and events since the last backup are gone. The API is stateless, so a second one, a managed PostgreSQL or Kubernetes can follow without changing it (ARCHITECTURE §12).
- **Rejected:** Kubernetes (Cleanest at large scale; far more to operate for one small service); Caddy (simpler, but it has no built-in limit per client address, which THREAT-MODEL §3 leaves to the proxy); nginx (needs a separate tool for certificates).

### D-066: Published API contract
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 10) · **Labels:** Recommended · Cleanest
- **Decision:** `docs/api/openapi.json` is the contract, frozen as `v1` at CP-10. `OpenApiContractTests` compares it with what the API serves (without `servers`), so a change can't be made by accident; `openapi.ps1` publishes an intended one, together with a row in hand-off §13. Additions are allowed in `v1`; removing or changing something needs a new version.
  - The document says what the API sends: numbers are numbers (not "number or string", ASP.NET Core's default), enums are typed strings, errors have `code`, `traceId` and `correlationId`, and every operation lists the failures that come from the shared pipeline (`401`, `403`, `429`, `504`).
- **Consequences:** the front-end can generate its types from the file without running the backend.
- **Rejected:** publishing at build time (a build that rewrites a tracked file hides changes instead of showing them); hand-written OpenAPI (drifts).

### D-067: Hourly counts for the summary
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 10) · **Labels:** Recommended · Cleanest
- **Context:** at 10,000,000 events in 30 days the summary took more than a minute and ended with `504`. One of its three queries, answered from an index alone, still took 24 s: 1.2 s of work and the rest waiting for 570 MB from the disk. No index can fix that, because every event has to be read.
- **Decision:** `event_hourly_counts` (source, hour, severity, failing endpoint) and `event_hourly_durations` (source, hour, range of duration), maintained by statement-level triggers on `events` for inserts and deletes.
  - **Triggers instead of code in the ingestion:** every writer is covered (ingestion, seed, retention cleanup, an operator's `DELETE`), and the counts change in the same transaction, so they are always equal to the events. Integration tests compare them after each kind of change, and a model-based test compares 60 random summaries with plain counting.
  - The functions are `SECURITY DEFINER`, and the application role may only read the tables.
  - They lock rows in key order, after the events and before the incidents, in every transaction, so concurrent submissions can't deadlock.
  - **The percentile stays exact.** 121 ranges (12 per power of ten) find where it lies; the exact values are read from the duration index.
- **Consequences:** the API contract didn't change. Ingestion didn't become measurably slower (median 80 ms with and 82 ms without the triggers). Submissions of the same source for the same hour wait for each other's commit. Changing the ranges means rebuilding one table in the same migration.
- **Rejected:** a covering index for failures (Fastest to add; the other two queries stay too slow); a materialized view (stale between refreshes); an approximate percentile such as t-digest (F6 wants exact definitions, and it needs an extension); counting in the application (every other writer would have to remember it).

### D-068: Search indexes that hold every filter
- **Status:** Accepted · **By:** Claude · **Date:** 2026-12-22 (Step 10) · **Labels:** Recommended
- **Context:** D-050's indexes find events by one filter. A second filter, and for most people that is their source scope, was checked by reading each event: at 10,000,000 events that took up to 30 s and ended with `504`.
- **Decision:** the severity, category, endpoint and duration indexes also hold the other filters and the sort keys (`INCLUDE`); the time indexes hold the source and the ID. A page query first finds the IDs of its rows, which the index can do alone, and then reads only those rows. The severity index leaves out Information events, which are most of the data and are listed quickly through the time index. `autovacuum_vacuum_insert_scale_factor` is 0.02 for `events`, so that index-only scans also work for recent events.
- **Consequences:** every combination that was measured takes at most 290 ms at the median (ARCHITECTURE §6.1), and the database is slightly smaller. D-050's names and column orders stay, so its decision still holds; "an index per filter combination" is still rejected.
- **Rejected:** showing no total count (the page query had the same problem); a search engine beside PostgreSQL (a second store to secure, back up and clean up).
