# Roadmap: Backend Observability & Operations Platform (backend, C#)

This is the single source of truth for **what is done, what is next, and where to resume**, on any PC and for any agent. Product scope comes from [Features.md](Features.md), design from [ARCHITECTURE.md](ARCHITECTURE.md), decisions from [DECISIONS.md](DECISIONS.md), and test rules from [TESTING.md](TESTING.md).

**Status legend:** ⬜ not started · 🟨 in progress · ✅ checkpoint reached · ⛔ blocked

---

## ▶ Current position

> Update this block at the end of **every** session and at every checkpoint. Keep it short.

| | |
|---|---|
| **Step** | All steps done: the MVP is complete (`v1.0.0`) |
| **Branch** | `main` |
| **Last checkpoint** | CP-10 (2026-12-22, tags `cp-10` and `v1.0.0`, local only) |
| **Next action** | Nothing is in progress. The user decides what comes next: push to GitHub (D-028), a production server (OPERATIONS §6, after the legal check of the retention periods), the front-end from [hand-off.md](hand-off.md), or a Phase 2 item below. For any new work: a new `step/NN-name` branch, and the `v1` contract only grows (D-066). Docker must be running for the integration, functional and E2E tiers (IS-028); build the API image before E2E (IS-020), and run one Docker-heavy job at a time (IS-031). |
| **Blockers** | None. IS-002 (no remote) is deferred by the user: work stays local and is pushed to GitHub later. IS-007: on PC MEH-D the Compose ports are PostgreSQL 15432, API 18080 and Keycloak 18081. On a PC whose Compose volume predates CP-03, recreate it once (README step 5); for the new dev user `e2e-newcomer` (CP-08) too. |

---

## Overview

| Step | Name | Spec coverage | Size | Status | Checkpoint |
|---|---|---|---|---|---|
| 0 | Foundations: decisions, docs, project memory | All (planning) | S | ✅ | CP-00 |
| 1 | Solution scaffold and engineering baseline | Goal 8, test tiers | L | ✅ | CP-01 |
| 2 | Domain model and persistence | §4, F2, F4, F5, F7, F8 (model) | M | ✅ | CP-02 |
| 3 | Identity, access control and source identity | F7, S1, S2, S3, S5, S10, Workflow D (sources) | L | ✅ | CP-03 |
| 4 | Event collection (ingestion) | F1, F2, S4, S6, Workflow A | L | ✅ | CP-04 |
| 5 | Event investigation (search and details) | F2, F3, Workflow B | M | ✅ | CP-05 |
| 6 | Incident grouping and review workflow | F4, F5, Workflows B and C, rules 1–5 | L | ✅ | CP-06 |
| 7 | Operational summary metrics | F6, Workflow E, rule 6 | M | ✅ | CP-07 |
| 8 | Administration, audit and security visibility | F8, S9, S10, §5.4–5.5, Workflow D | M | ✅ | CP-08 |
| 9 | Privacy, retention and security hardening | S4, S6, S7, S8, rule 9 | M | ✅ | CP-09 |
| 10 | Release readiness (MVP acceptance) | §11 acceptance outcomes | M | ✅ | CP-10 = **MVP ready** |

**Front-end (P1, separate agent).** It can start after **CP-00** from `hand-off.md` (planned contract, with mock data). Real integration unlocks step by step: **CP-03** sign-in, `/me` and source admin; **CP-05** events; **CP-06** incidents; **CP-07** metrics; **CP-08** users, audit and security.

---

## Checkpoint protocol (applies to every step)

A checkpoint `CP-NN` is reached only when **all** of these are true:

1. Every task in the step is checked.
2. `dotnet build` has **0 warnings and 0 errors** (warnings are errors).
3. All existing test tiers are green: unit, integration, functional, plus E2E and smoke once they exist.
4. Coverage gates are met (TESTING.md §3), and the numbers are recorded in the step's checkpoint block.
5. Docs are synced: this file (tasks, checkpoint block, ▶ Current position), [SESSION-LOG.md](SESSION-LOG.md), [infra-issues.md](infra-issues.md), plus DECISIONS, ARCHITECTURE, TESTING and `hand-off.md` if they changed.
6. The step branch is merged to `main` with `--no-ff`, tagged `cp-NN`, and pushed together with the tags (exact commands in [CONVENTIONS.md](CONVENTIONS.md#4-checkpoint-procedure)). *Until the GitHub remote exists (D-028, IS-002), only merge and tag locally. The push happens once the remote is added.*

**Resuming on another PC:** `git pull` → read `CLAUDE.md` → **▶ Current position** above → open issues in `infra-issues.md` → latest `SESSION-LOG.md` entry → continue with "Next action".

---

## Step 0: Foundations (decisions, docs, project memory)

**Branch:** `main` (bootstrap) · **Goal:** understand the product, settle the architecture, and make the project resumable from any PC.

- [x] Product spec stored in the repo: `docs/Features.md`
- [x] Key decisions asked (D-001 … D-004) and all technical decisions recorded with labels: `docs/DECISIONS.md`
- [x] Architecture: `docs/ARCHITECTURE.md`
- [x] Testing strategy, coverage gates and acceptance traceability: `docs/TESTING.md`
- [x] Conventions (git workflow, docs-sync rule, decision labels, coding rules): `docs/CONVENTIONS.md`
- [x] This roadmap with checkpoints
- [x] Issue log `docs/infra-issues.md` and session journal `docs/SESSION-LOG.md`
- [x] `CLAUDE.md` (via `/init`) and docs index `docs/README.md`
- [x] `git init`, `.gitignore`, `.gitattributes`, docs-sync `pre-push` hook in `properties/git-hooks/`
- [x] **User approves this roadmap** ← gate (approved 2026-12-19)
- [x] `docs/hand-off.md` for the front-end agent (written after approval)
- [x] ~~Remote configured and pushed~~ → **deferred by the user** (2026-12-19): stay local, push to GitHub later (D-028, IS-002)

**Exit criteria:** roadmap approved, `hand-off.md` committed, merged and tagged locally (push deferred).

**Checkpoint CP-00**: ✅ reached
- Date: 2026-12-19 · Tag: `cp-00` (local)
- Verification: docs complete; docs-sync hook verified in 6 scenarios (see SESSION-LOG, session 1); no code yet, so no test tiers.
- Notes: The user approved the roadmap and chose local-only for now (GitHub later). Docker Desktop was started by the user (IS-001 fixed). New pending decision P-007 (front-end repository location) is recorded for the front-end start.

---

## Step 1: Solution scaffold and engineering baseline

**Branch:** `step/01-scaffold` · **Goal:** a building, testable, runnable skeleton with every test tier and the coverage gate wired up, so that from here on every feature arrives with its tests.

**Tasks**
- [x] `global.json` (minimum SDK 10.0.100, `rollForward: latestFeature`; D-005 amendment), `.editorconfig`, root `Directory.Build.props` → `properties/build/*.props` (nullable, warnings as errors, analyzers at `latest-recommended`, deterministic build, NuGet audit as error), central package management, `.config/dotnet-tools.json`, `.dockerignore`
- [x] `ObservabilityPlatform.slnx` with `src/` projects Domain, Application, Infrastructure, Contracts, Api and `tests/` projects Testing, UnitTests, IntegrationTests, FunctionalTests, E2ETests, SmokeTests
- [x] API host baseline: Minimal APIs, ProblemDetails (`type` URN + `code`) + global exception handler, OpenAPI document + Scalar (configurable, on in Development), `/health/live` and `/health/ready`, JSON conventions, JSON console logging, OpenTelemetry (optional OTLP), correlation-ID middleware, security headers, CORS allowlist (`Cors:AllowedOrigins`), options validated on start, `TimeProvider`
- [x] Infrastructure baseline: EF Core + Npgsql registration, empty `PlatformDbContext`, design-time factory, migrate-on-startup option, readiness check against the database
- [x] Dockerfile (multi-stage, non-root, chiseled) and `properties/docker/compose.yaml` (PostgreSQL 18, Keycloak, API), with `.env.example` and user-secrets for running the API on the host
- [x] Keycloak realm `observability`, dev-only import JSON: API audience mapper, public front-end client (Auth Code + PKCE S256), E2E client with direct grants, test users for each role, short token lifetime, brute-force protection, events enabled. *(OTP for admins and MFA tests are in Step 3.)*
- [x] Test kit: shared PostgreSQL container with a migrated template database cloned per test class, `WebApplicationFactory` base. *(The test JWT issuer comes in Step 3 with authentication.)*
- [x] **One green test in every tier** (unit, integration, functional, E2E, smoke) to prove the wiring
- [x] Architecture tests (dependency rule)
- [x] Coverage pipeline: coverlet → ReportGenerator merge → `properties/scripts/coverage.ps1` with `properties/testing/coverage-thresholds.json`
- [x] Scripts in `properties/scripts/`: `setup-dev.ps1` (hooks path, tool restore, `.env`, user-secrets), `build.ps1`, `test.ps1 -Tier …`, `coverage.ps1`, `smoke.ps1`
- [x] GitHub Actions CI (D-028): build, unit/integration/functional with coverage gate, E2E. *(Written now; the first run is verified when the GitHub remote exists, tracked in IS-002. Its steps call the same scripts that passed locally at CP-01 in Debug; locally, the Release configuration was only built.)*
- [x] Update `CLAUDE.md` with the real commands

**Exit criteria:** clean build; each tier has at least one green test; the coverage report is generated and the gate script fails and passes correctly; `docker compose up` gives `/health/ready = 200` and a working Keycloak sign-in.

**Checkpoint CP-01**: ✅ reached
- Date: 2026-12-19 · Tag: `cp-01` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 187/187 (including the architecture tests) · integration 5/5 · functional 23/23 · e2e 10/10 (image built from the Dockerfile, PostgreSQL 18, Keycloak 26.8) · smoke 2/2 against the Compose stack (`smoke.ps1 -Up`); `test.ps1 -Tier all` green.
- Coverage: overall line 100.00% / branch 100.00% (gates 85/80) · critical modules n/a (no code yet; gates 95/90 apply from Step 2). The gate also fails as designed: exit 1 with a 100% thresholds file while branch coverage was below it.
- Exit criteria checked on the running Compose stack: `/health/ready` 200; OpenAPI document and Scalar UI served in Development; CORS preflight from `:5173` allowed; Keycloak sign-in as `e2e-operator` with `iss = http://localhost:8081/realms/observability`, `aud = observability-api`, 300 s lifetime. `dotnet run` on the host reaches the Compose database through user-secrets.
- Notes: Tests run on Microsoft.Testing.Platform (D-029, IS-005). Issues found and handled: IS-006 (E2E test expected the wrong status, fixed), IS-007 (Windows reserved host port 5432 on MEH-D; this PC uses `POSTGRES_PORT=15432`; the permanent fix is the user's call), IS-008 (setup script echoed a dev password, fixed). The EF warning "no `IEntityTypeConfiguration` found" is expected until the first mapping in Step 2.

---

## Step 2: Domain model and persistence

**Branch:** `step/02-domain-persistence` · **Spec:** §4, F2, F4, F5, F7, F8 (model) · **Goal:** the domain rules and the database schema they live in.

**Tasks**
- [x] Value objects: `Severity`, `ErrorCategory` (unknown input → `Other`), `Endpoint` (normalization, ARCHITECTURE §7.3, lenient per D-035), `CorrelationId`, `TimeRange` (default 24 h, max 30 days, half-open), `Fingerprint` (§7.2), environment name. *(Also `ClientEventId`, `ExceptionTypeName`, `StackFrames`, `IncidentSignature`, and `TextRules` for storable text, D-033.)*
- [x] Aggregates and entities: `Event`, `Incident` (status machine D-002, counters, since-review, highest severity), `IncidentStatusChange`, `Source` (Active/Disabled/Revoked), `SourceApiKey`, `PlatformUser` (roles, source scope, status), `AuditEntry`
- [x] Static role → permission catalog, with the MFA-required permission set (ARCHITECTURE §9.2)
- [x] EF Core mappings, initial migration (`InitialSchema`), indexes (§6), UUIDv7 keys, enum storage, `jsonb` attributes; naming convention, check constraints and `RESTRICT` foreign keys (D-034)
- [x] Append-only `audit_log` enforced in the database (triggers + grants); separate application and migration database roles (D-030). *(`incident_status_changes` is append-only too. Compose, E2E and the integration fixture create the roles; OPERATIONS.md §1 for production.)*
- [x] Migration strategy: apply on startup in Development and Compose (as the owner, unpooled); idempotent SQL script for production (`properties/scripts/migrations-script.ps1`, OPERATIONS.md §1.2). *(The script is tested: run twice on an empty database it builds the migrated schema.)*
- [x] Readiness (`/health/ready`) also fails while a migration is pending (test: an empty database → `503`); Step 1 checks connectivity only

**Tests:** unit (status transitions tested exhaustively, fingerprint and endpoint normalization including property-based tests, time-range rules, permission catalog) · integration (migrations on an empty database, mapping round-trips, unique constraints, audit `UPDATE`/`DELETE`/`TRUNCATE` rejected).
**Exit criteria:** protocol met. `Domain` coverage at least 95% line and 90% branch.

**Checkpoint CP-02**: ✅ reached
- Date: 2026-12-19 · Tag: `cp-02` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 693/693 (including the architecture tests and the seeded property tests) · integration 86/86 · functional 24/24 · e2e 10/10 (PostgreSQL set up by the Compose init script; the API image migrates as the owner and serves as `observability_app`) · smoke 2/2 against the Compose stack (`smoke.ps1 -Up`). The domain commit also builds alone and passes its 670 unit tests.
- Coverage: overall line 99.89% / branch 99.44% (gates 85/80) · critical Domain line 100.00% / branch 99.65% (gates 95/90); the other critical modules have no code yet. The 4 uncovered branches: one each on the `foreach` lines of `PlatformUser.SetRoles` and `SetSourceScope` (loop body and exit are both tested), and the naming convention's guards for entity types without a table and for alternate keys, neither of which the model has.
- Exit criteria checked: the idempotent production script builds the same schema as the migrations, and the migrations roll back to an empty database; the application role has exactly the privileges of ARCHITECTURE §6.3; `audit_log` and `incident_status_changes` reject `UPDATE`, `DELETE` and `TRUNCATE` for both roles; `/health/ready` returns `503` for an un-migrated database. On the Compose stack: roles `observability` (owner) and `observability_app`, no `CONNECT` for `PUBLIC`, the Keycloak role is refused on the platform database, and only `observability_app` sessions remain after startup.
- Notes: The user asked for Step 2 to run without questions; D-030 to D-035 were decided by Claude with the Recommended options. IS-009 to IS-015 were found and fixed. A Compose volume from before CP-02 must be recreated once (README step 5, hand-off §11); this PC's was, after checking it held no platform data. P-002 is applied provisionally with its Recommended option (Auditors don't get exception details) until the user answers.

---

## Step 3: Identity, access control and source identity

**Branch:** `step/03-identity-access` · **Spec:** F7, S1, S2, S3, S5, S10, §5, Workflow D (sources) · **Acceptance:** AC-17, AC-18, AC-19 · **Decision:** P-002 → D-036

**Tasks**
- [x] JWT bearer authentication against Keycloak (issuer, audience, JWKS, lifetime, small clock skew), including the Docker issuer/back-channel setup (`KC_HOSTNAME` + metadata address) (D-041)
- [x] Test kit: local test JWT issuer (RSA) that can mint any `sub`, `acr`/`amr` or expiry for functional tests (`TestTokenIssuer`, `TestPersonas`, `CapturedLogs`)
- [x] Keycloak realm: OTP required for the `platform-admins` group, `amr` recorded by the realm's flows (replaces `acr` step-up, D-037); dev users' platform roles from `Bootstrap` settings (D-039)
- [x] User provisioning on first valid request, with no roles (deny by default); disabled users blocked on every request; SuperAdministrator bootstrap from configuration (audited)
- [x] Permission policies for every endpoint, a fallback policy that denies everything else (D-038), an MFA requirement for 🔐 permissions, and the source-scope rule `SignedInUser.CanAccessSource` (the SQL scope filter comes with the first scoped query, Step 5)
- [x] `GET /api/v1/me`: profile, roles, effective permissions, source scope, `mfaAuthenticated`
- [x] API-key authentication scheme: `obs_<keyId>_<secret>` format, generation, SHA-256 hash, constant-time check, identical `401` for malformed/unknown/revoked/expired keys and disabled/revoked sources, throttled `last_used_at` (D-040)
- [x] Source administration: register, list, get, disable, enable, revoke; create key (shown once) and revoke key; every action audited
- [x] Security events: authentication failures, access denied, MFA required, aggregated per minute before they are written (D-040)
- [x] Safe error responses (no internals, fixed reasons); `404` for unknown records

**Tests:** unit (catalog, MFA evaluation, key format and hash, scope rules) · functional (**authorization matrix** for every endpoint × role, the "no unprotected endpoint" test, disabled user, revoked or disabled source, IDOR, audit entries) · E2E (real Keycloak sign-in for each role; an admin without MFA is refused privileged actions).

**Checkpoint CP-03**: ✅ reached
- Date: 2026-12-19 · Tag: `cp-03` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 890/890 · integration 101/101 · functional 165/165 (including the 81-case authorization matrix and the "no unprotected endpoint" tests) · e2e 23/23 (production image + Keycloak: sign-in per role, TOTP for `platform-admins`, `mfa-required`, `forbidden`, `401` without a token and with a tampered one) · smoke 3/3 against a fresh Compose stack. The realm and sign-in E2E classes also pass against the Compose stack (19/19), which proves its issuer and back-channel settings with real tokens.
- Coverage: overall line 99.90% / branch 98.65% (gates 85/80) · critical Domain 100.00% / 99.65% · Identity and access 100.00% / 96.75% · Audit writer 99.48% / 97.62% (gates 95/90). What is left uncovered is defensive: a principal without an identity, a route without pattern text, a missing `CurrentUser` service, the flush timer ending without cancellation, and a branch the compiler generates for a collection spread.
- Exit criteria checked: every endpoint declares exactly one policy and is in the authorization matrix; an endpoint without a policy is refused while unknown routes keep `404`/`405`; tokens, API keys and secrets never appear in any table or log line (canaries); a revoked key is refused on its next request; a disabled account is refused even with an MFA token; an administrator without a second factor can read but not manage; two simultaneous first sign-ins store one person; a failed security-record write is kept and retried.
- Notes: The user asked for all remaining steps without questions; D-036 to D-041 were decided by Claude with the Recommended options (P-002 resolved by D-036). IS-016 to IS-020 were logged (IS-020: another project's test run saturated the shared Docker VM; the affected runs were repeated with the API image built once). Contract change before first use: the key-revoke route is `POST /admin/sources/{sourceId}/keys/{id}/revoke`. A Compose volume from before CP-03 must be recreated once so Keycloak imports the new realm (README step 5); this PC's was, after checking that it held no platform data.

---

## Step 4: Event collection (ingestion)

**Branch:** `step/04-ingestion` · **Spec:** F1, F2, S4, S6, Workflow A · **Acceptance:** AC-01, AC-02, AC-03, AC-04, AC-20

**Tasks**
- [x] Contract `POST /api/v1/ingest/events`: 1–500 events; response with `received`, `accepted`, `duplicates`, `rejected` and one result per event (status, errors, warnings) (D-042)
- [x] Request limits: body size, JSON depth, field lengths, attribute rules, `occurredAt` window (ARCHITECTURE §9.5, D-044)
- [x] Per-event validation that collects every reason; partial acceptance
- [x] Sanitization pipeline: attribute key denylist and optional allowlist, secret detectors (JWT, bearer/basic credentials, private keys, access-key formats, our `obs_` keys, connection-string passwords, Luhn-valid card numbers), email masking, redaction counter (D-043)
- [x] Endpoint normalization and fingerprint computed at ingestion
- [x] Idempotent bulk persistence: `unnest` insert sorted by `eventId` with `ON CONFLICT DO NOTHING`; duplicates inside a batch; source identity taken only from the credential; transaction retry on `40P01`/`40001` (D-046)
- [x] Per-source rate limiting (`429` + `Retry-After`) (D-045)
- [x] OpenAPI: `Bearer` and `ApiKey` security schemes, with each operation's scheme and permission in the document (so Scalar and generated clients know how to call it) (D-047)

**Tests:** unit (every validator branch, property-based sanitizer tests with canaries, normalization) · integration (bulk insert, duplicates including concurrent retries, a 500-event batch) · functional (mixed batch, 500 vs 501 events, `413`, `401` for unknown/disabled/revoked keys, `429`, a source field in the payload is ignored, **secrets never stored or returned**) · E2E (Workflow A).

**Checkpoint CP-04**: ✅ reached
- Date: 2026-12-19 · Tag: `cp-04` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,144/1,144 · integration 108/108 · functional 205/205 (the authorization matrix now has 100 cases: 10 endpoints × 10 callers, with ingestion and a "source with an API key" caller) · e2e 27/27 (production image + Keycloak: Workflow A, a person's token refused for ingestion, Kestrel refusing bodies over 5 MiB and 64 KiB sent without a length) · smoke 5/5 against a fresh Compose stack, including the ingestion round trip with a smoke key created for it. The sign-in, realm and ingestion E2E classes also pass against the Compose stack (24/24).
- Coverage: overall line 99.93% / branch 98.45% (gates 85/80) · critical Ingestion 100.00% / 98.35% · Domain 100.00% / 99.65% · Identity and access 100.00% / 96.75% · Audit writer 99.48% / 97.62% (gates 95/90). Uncovered ingestion branches are defensive: a domain error without a target, a JSON number that can't be read as a double, base64 that fails to decode after the pattern matched, and compiler-generated `await` branches.
- Exit criteria checked: a mixed submission stores only the valid events and explains every rejected one; 500 events are accepted and 501 refused; a resubmission and concurrent submissions store each event once; the source comes only from the key (payload `source*` fields ignored with a warning); nine kinds of fake secrets never reach any table, the response or a log line; bodies over the limit are refused with `413` with or without a declared length; the 3rd request of a 2-token bucket gets `429` with `Retry-After` and is audited as `security.rate_limited`, while other sources continue; the OpenAPI document declares both schemes and each operation's permission and MFA rule.
- Notes: D-042 to D-047 were decided by Claude with the Recommended options (the user's standing instruction). IS-021 to IS-024 were logged. Contract: `POST /api/v1/ingest/events` is real (hand-off §13); new security action `security.rate_limited`. Exception events stored from now until Step 6 have no incident (Step 6 task list). The local Compose database now holds a source named `Smoke checks …` with one smoke event (environment `smoke`).

---

## Step 5: Event investigation (search and details)

**Branch:** `step/05-event-search` · **Spec:** F2, F3, Workflow B (events) · **Acceptance:** AC-04, AC-05, AC-06, AC-07, AC-08

**Tasks**
- [x] `GET /api/v1/events`: `from`/`to` (default last 24 h, max 30 days), `severity` (multiple values), `endpoint`, `errorCategory` (multiple), `sourceId` (multiple, inside scope), `correlationId`; sort `newest` (default) or `longest`; `page`/`pageSize` (50 default, 200 max, depth cap); `totalCount` (capped at 10,000 with `totalCountCapped`, D-051); the effective period echoed back (D-048)
- [x] Filter validation as ProblemDetails with per-field errors (never misleading results)
- [x] `GET /api/v1/events/{id}`: exception details only with `events.read-exception-details`; `404` outside scope
- [x] Source-scope query filter (all sources or the explicit list, from `SignedInUser`) shared by every event, incident and metrics query (moved from Step 3, which shipped the rule itself): `SourceScope`, `WithinScope`, `SourceFilter`
- [x] Seed script for a realistic dataset (D-049); indexes verified with `EXPLAIN`, with results noted in ARCHITECTURE §6.1 (three indexes added, D-050)
- [x] *Added during the step:* `GET /api/v1/me/sources`, the sources a person can see, for source filters (D-053); smoke read-back with a smoke user's token (D-052)

**Tests:** unit (filter parsing and validation branches) · integration (filter correctness, ordering, paging, scope) · functional (every filter and combinations, invalid values, permission-gated details, IDOR) · E2E (Workflow B, events part).

**Checkpoint CP-05**: ✅ reached
- Date: 2026-12-20 · Tag: `cp-05` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,203/1,203 · integration 131/131 · functional 250/250 (the authorization matrix now has 130 cases: 13 endpoints × 10 callers) · e2e 29/29 (production image + Keycloak, run alone: Workflow B's event part, plus Workflow A, sign-ins and the realm) · smoke 7/7 against the Compose stack, with a smoke key and the dev operator's token, so the read-back ran too.
- Coverage: overall line 99.94% / branch 98.52% (gates 85/80) · critical Ingestion 100.00% / 98.35% · Domain 100.00% / 99.65% · Identity and access 100.00% / 96.60% (now also gating the source-scope classes) · Audit writer 99.48% / 97.62% (gates 95/90).
- Measurements: `EXPLAIN ANALYZE` on 1,002,003 seeded events (ARCHITECTURE §6.1): every search shape takes at most about 33 ms after the new indexes; the longest-first page over 30 days went from 2,887 ms to 0.08 ms and the capped error count over 30 days from 781 ms to 12 ms. Applying the migration to that database took 71 s (OPERATIONS §1.2).
- Exit criteria checked: each filter alone and combined returns exactly the matching events, newest (or longest) first; every invalid value is explained under its parameter (`400`), never a misleading result; details show the exception's message and stack trace only with `events.read-exception-details`; a person limited to some sources can neither see nor probe the others (`404` for events, the same `400` message for sources); `/me/sources` lists exactly the person's sources; plan tests prove that every search shape reads its page through an index.
- Notes: D-048 to D-053 were decided by Claude with the Recommended options (the user's standing instruction). IS-025 to IS-033 were logged; the last E2E failures came from another project's tests saturating the Docker VM (IS-031) and passed when run alone. Contract: event search and details and `GET /me/sources` are real (hand-off §13); response times are documented as `+00:00` (IS-029). The Compose database holds about 1,000,000 seeded events plus E2E and smoke data.

---

## Step 6: Incident grouping and review workflow

**Branch:** `step/06-incidents` · **Spec:** F4, F5, Workflows B and C, rules 1–5 · **Acceptance:** AC-09, AC-10, AC-11, AC-12, AC-21

**Tasks**
- [x] Incident upsert inside the ingestion transaction (`EventStore`, where the Step 4 comment marks it): only newly stored events count; first/last seen; highest severity; upserts ordered by key; events linked to the incident. Exception events stored between CP-04 and CP-06 have no incident: no backfill (no production data; dev databases are reseeded) (D-054)
- [x] Since-review tracking (`lastReviewedAt`, `occurrencesSinceReview`) per D-002; a review always writes the reset counter (D-054)
- [x] `GET /api/v1/incidents` (filters: status, severity, source, endpoint, last-seen period; sort by last seen or by occurrences; paging), `GET /incidents/{id}`, `GET /incidents/{id}/events` (D-055)
- [x] `POST /api/v1/incidents/{id}/status-changes` with `expectedVersion` (`409` on conflict), transition rules (`409 invalid-status-transition`), and history plus audit written in the same transaction
- [x] `GET /api/v1/incidents/{id}/history`
- [x] *Added during the step:* the seed script builds incidents like ingestion; the query-parameter reader is shared (`QueryReader`); response times documented as `+00:00` (D-056)

**Tests:** unit (transition table tested exhaustively) · integration (**concurrent batches with the same fingerprint give exact counts and no deadlocks**; duplicates never change counts; since-review counter) · functional (status changes for each role, invalid transitions, concurrency conflict, history and audit content) · E2E (Workflow C).

**Checkpoint CP-06**: ✅ reached
- Date: 2026-12-20 · Tag: `cp-06` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,234/1,234 · integration 149/149 · functional 307/307 (the authorization matrix now has 180 cases: 18 endpoints × 10 callers) · e2e 30/30 (production image + Keycloak, Workflow C added; with the reset retries of IS-031, under another project's load) · smoke 7/7 against the Compose stack, with a smoke key and the dev operator's token.
- Coverage: overall line 99.94% / branch 98.53% (gates 85/80) · critical Incidents 100.00% / 98.77% (measured for the first time) · Ingestion (with the incident upsert) 100.00% / 98.36% · Domain 100.00% / 99.65% · Identity and access 100.00% / 96.60% · Audit writer 99.48% / 97.62% (gates 95/90).
- Exit criteria checked: repeated failures form one incident per (source, environment, fingerprint) and duplicates never count; 30 random submissions with reviews leave every incident exactly as the domain model builds it, and 6 concurrent submissions give exact counts without a deadlock or retry; a review keeps the status, history and audit together and later occurrences count since it; every disallowed move is `409 invalid-status-transition` and a stale version `409 concurrency-conflict`; an auditor reads the history but can't change a status; nothing outside a person's sources can be listed, opened or changed.
- Notes: D-054 to D-056 were decided by Claude with the Recommended options (the user's standing instruction). IS-034 was logged. Contract: the five incident endpoints are real (hand-off §13). No migration in this step. Exception events stored before CP-06 have no incident (no backfill, D-054); the Compose database on MEH-D still holds such seed events until it is reseeded.

---

## Step 7: Operational summary metrics

**Branch:** `step/07-metrics` · **Spec:** F6, Workflow E, rule 6 · **Acceptance:** AC-13, AC-14, AC-15, AC-16

**Tasks**
- [x] `GET /api/v1/metrics/summary?from&to[&sourceId][&refresh=true]`: counts for every severity (zero-filled), top 10 endpoints by Error + Critical count (deterministic tie-break), `p95Ms` with `sampleSize`, the period echoed back, `generatedAt`, `fromCache` (D-057)
- [x] HybridCache with a short TTL and scope-aware keys; `refresh=true` bypasses it (D-058)
- [x] Wording guard: the response and docs never claim availability or overall health (F6); unit and functional tests check the names and the answer

**Tests:** unit (period validation, response shaping) · integration (percentile correctness against known datasets: empty, a single sample, ties, large set; top-10 ordering) · functional (period echo, refresh semantics, scope isolation) · E2E (Workflow E: summary, then drill down into events and incidents).

**Checkpoint CP-07**: ✅ reached
- Date: 2026-12-20 · Tag: `cp-07` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,244/1,244 · integration 160/160 · functional 323/323 (the authorization matrix now has 190 cases: 19 endpoints × 10 callers) · e2e 31/31 (Workflow E added; under another project's load, with the IS-031 retries) · smoke 7/7 against the Compose stack, with a smoke key and the dev operator's token.
- Coverage: overall line 99.94% / branch 98.52% (gates 85/80) · critical Incidents 100.00% / 98.77% · Ingestion 100.00% / 98.36% · Domain 100.00% / 99.65% · Identity and access 100.00% / 96.60% · Audit writer 99.48% / 97.62% (gates 95/90). Metrics code isn't a critical module; it is covered by the overall gate.
- Measurements: the summary at 1,002,011 seeded events (ARCHITECTURE §7.6): warm about 0.1 s for 24 hours and 2.2 s for 30 days; the percentile went from 6–8.6 s to 0.56–0.98 s (IS-035). Cold 30-day summaries are slower (20.8 s for the failing endpoints under the VM's load): left to Step 10's performance check.
- Exit criteria checked: counts for every severity over exactly the echoed half-open period; the top 10 failing endpoints by Error + Critical with a byte-order tie-break; the 95th percentile matches `percentile_cont` on known and random sets, `null` without durations; results are reused per period and scope until `refresh`, and a person limited to some sources never sees another scope's numbers; nothing in the contract or the docs claims availability or health; Workflow E's drill-down numbers match.
- Notes: D-057 and D-058 were decided by Claude with the Recommended options (the user's standing instruction). IS-035 and IS-036 were logged. New package `Microsoft.Extensions.Caching.Hybrid` 10.11.1 (D-020's built-in HybridCache). New setting `Metrics:CacheSeconds` (OPERATIONS §4). Contract: `GET /api/v1/metrics/summary` is real (hand-off §13).

---

## Step 8: Administration, audit and security visibility

**Branch:** `step/08-admin-audit` · **Spec:** F8, S1 (disable), S9, S10, §5.4–5.5, Workflow D · **Acceptance:** AC-18, AC-20, AC-21 · **Decision:** P-005 → D-059

**Tasks**
- [x] User administration: list and search, assign and remove roles, set source scope, disable and enable
- [x] Privilege rules: only a SuperAdministrator grants admin roles; no self-escalation; the last active SuperAdministrator is protected
- [x] `GET /api/v1/audit` (category, action, actor, target, period; paging)
- [x] `GET /api/v1/security/activity`: failed authentications, denials, repeated-failure aggregation by key prefix, user and IP
- [x] Audit completeness matrix enforced by tests (a functional test performs all 17 actions and finds each through `GET /audit`); secrets never appear in audit or security records

**Tests:** unit (privilege rules) · functional (matrix, rules, audit queries, leak canaries) · integration (audit query performance and filters) · E2E (Workflow D: revoke a user and a source, then verify further access is denied).

**Checkpoint CP-08**: ✅ reached
- Date: 2026-12-22 · Tag: `cp-08` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,277/1,277 · integration 167/167 · functional 445/445 (the authorization matrix now has 270 cases: 27 endpoints × 10 callers) · e2e 33/33 (Workflow D added) · smoke 7/7 against the Compose stack, with a smoke key and the dev operator's token.
- Coverage: overall line 99.93% / branch 98.42% (gates 85/80) · critical Domain 100.00% / 99.66% · Ingestion 100.00% / 98.36% · Incidents 100.00% / 98.77% · Identity and access 99.90% / 96.49% · Audit writer 99.76% / 98.91% (gates 95/90).
- Exit criteria checked: an administrator gives and takes access, and both work from the person's next request on, with the same token; only a SuperAdministrator touches admins, nobody changes themselves, and two simultaneous demotions leave one active SuperAdministrator; every audited action is recorded and found; neither view shows a key, a secret or a token, and nothing can change an audit record; Workflow D passes with real Keycloak sign-ins.
- Notes: D-059 (Fastest: Keycloak's sign-in failures stay in Keycloak), D-060 and D-061 were decided by Claude (the user's standing instruction). IS-037 resolved; IS-038 to IS-041 logged. New dev user `e2e-newcomer`. Contract: every planned MVP endpoint now exists (hand-off §13).

---

## Step 9: Privacy, retention and security hardening

**Branch:** `step/09-hardening` · **Spec:** S4, S6, S7, S8, rule 9 · **Acceptance:** AC-20, AC-22 · **Decision:** P-001 → D-062

**Tasks**
- [x] `docs/DATA-RETENTION.md`: retention per data type (events, incidents, audit, security records), legal holds, how cleanup will be controlled (the policy is MVP; automated cleanup is P3)
- [x] Threat model (STRIDE) in `docs/THREAT-MODEL.md`, with mitigations implemented or logged as issues
- [x] HTTPS/HSTS and forwarded-headers guidance; review of the CORS allowlist (the baseline exists since Step 1); security headers; database TLS settings; secrets handling guidance
- [x] Rate limits on query endpoints; request timeouts; paging-depth limits verified
- [x] Log hygiene verified (no tokens, keys or payloads in captured logs)
- [x] Dependency vulnerability gate in the build (`NuGetAudit`) and weekly in CI, Dependabot (first run once the remote exists, IS-002); the optional container image scan was left out (D-063)
- [x] **Mutation testing** (Stryker.NET) on critical modules: score ≥ 80%

**Tests:** functional (headers, CORS, limits) · secret-leak tests across logs · mutation report.

**Checkpoint CP-09**: ✅ reached
- Date: 2026-12-22 · Tag: `cp-09` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,377/1,377 · integration 173/173 · functional 462/462 · e2e 33/33 · smoke 7/7 against the Compose stack · no package with a known vulnerability.
- Coverage: overall line 99.93% / branch 98.31% · critical Domain 100.00% / 99.66% · Ingestion 100.00% / 98.35% · Incidents 100.00% / 98.77% · Identity and access 99.90% / 96.49% · Audit writer 99.76% / 98.91% (gates 85/80, critical 95/90).
- Mutation score (gate 80%): Domain 90.83% · Application 85.47%. Most survivors are message texts, changes that make no difference, or static tables the tool can't switch (TESTING §3.1).
- Exit criteria checked: every table has a retention rule and the cleanup script's periods are the documented ones; the script is delivered as a rehearsal, needs an approver, honours legal holds and leaves an audit entry (rehearsed on the Compose database with 1,002,017 events as the owner, who isn't a superuser: it listed 118,949 events and changed nothing); people are limited to 40 requests at once and 10 per second, slow requests end with `504`; forwarded headers count only from configured proxies; a database connection without TLS stops the API unless it is allowed explicitly; production logs hold no payloads, search terms, notes or names; every test named in the threat model exists.
- Notes: D-062 (resolves P-001), D-063 and D-064 were decided by Claude (the user's standing instruction); **the retention periods need a legal check before production**. Mutation testing led to 25 new unit tests and removed a flag in ingestion that could never matter. IS-042 to IS-044 logged. Contract: new code `timeout` (504), `429` on every signed-in endpoint (hand-off §13).

---

## Step 10: Release readiness (MVP acceptance)

**Branch:** `step/10-release` · **Spec:** §11 · **Acceptance:** all of AC-01 … AC-22 · **Decisions:** D-065 to D-068

**Tasks**
- [x] E2E suite covers Workflows A–E end to end on the containerized stack
- [x] Smoke suite and `properties/scripts/smoke.ps1` runnable against any environment (also run against the production stack over HTTPS)
- [x] Acceptance traceability matrix in TESTING.md §7 complete: every AC has a passing test (`AcceptanceTraceabilityTests` checks that each named test exists)
- [x] OpenAPI contract snapshot test (protects the front-end contract); `docs/api/openapi.json` published (D-066)
- [x] `docs/OPERATIONS.md`: deploy, configure, upgrade, back up and restore, rotate keys, bootstrap an admin, run smoke tests; a production stack for one Linux VM (D-065, resolves P-003), rehearsed with the documented commands
- [x] Performance check against the ARCHITECTURE §11 targets with 10,000,000 events: every target met, after hourly counts for the summary (D-067) and indexes that hold every filter (D-068)
- [x] Final coverage report, release notes ([CHANGELOG.md](CHANGELOG.md)), tag `v1.0.0`

**Checkpoint CP-10 (MVP functionally ready)**: ✅ reached
- Date: 2026-12-22 · Tags: `cp-10`, `v1.0.0` (local)
- Verification: build 0 warnings / 0 errors (Debug and Release) · unit 1,405/1,405 · integration 187/187 · functional 463/463 · e2e 33/33 · smoke 7/7 against the Compose stack · no package with a known vulnerability.
- Coverage: overall line 99.90% / branch 98.00% · critical Domain 100.00% / 99.66% · Ingestion 100.00% / 98.35% · Incidents 100.00% / 98.77% · Identity and access 99.90% / 96.49% · Audit writer 99.76% / 98.91% (gates 85/80, critical 95/90). Mutation scores are those of CP-09: Domain and Application didn't change.
- Acceptance: AC-01 to AC-22 each have passing tests (TESTING §7).
- Production stack (D-065), rehearsed on this PC with a private certificate authority and then removed: schema script, HTTPS, first administrator, smoke tests over HTTPS (5 passed, 2 skipped because they need credentials), limits per client, backup and restore. It hasn't run on a real server yet.
- Performance with 10,000,000 events within 30 days: every target of ARCHITECTURE §11 met. Before D-067 and D-068 the 30-day summary and some combined searches ended with `504`.
- Upgrade: the everyday Compose database (1,002,019 events) took both new migrations at start, and its hourly counts equal its events.
- Notes: D-065 (resolves P-003) to D-068 were decided by Claude (the user's standing instruction). IS-045 to IS-051 logged, all fixed.

---

## Phase 2: post-MVP (spec §9)

These stay **planned** until built and verified (spec rule 10). They are detailed when the MVP is done.

| ID | Enhancement | Notes |
|---|---|---|
| P1 | Web dashboard | Separate agent via `hand-off.md`; can run in parallel with Steps 1–10 |
| P2 | Alert rules and notifications | Webhook or messaging; de-duplicated notifications |
| P3 | Automated retention cleanup | Follows the DATA-RETENTION policy; partitioning makes cleanup cheap |
| P4 | Saved filters | Personal and shared; always re-checked against permissions |
| P5 | Expanded incident workflow | `Resolved` state, assignment, notes; automatic reopening on regression from `Resolved` |
| P6 | Additional reporting | Every metric needs a precise definition |
