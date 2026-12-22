# Session Log

One entry per work session, **newest first**. It answers: what happened, where did we stop, and what comes next. Keep entries short; decisions go in DECISIONS.md and bugs go in infra-issues.md.

Template:

```markdown
## YYYY-MM-DD: Session N · PC <name> · Step NN · branch <name>
**Done:** …
**State at end:** last commit/tag, tests status
**Next:** …
**Open questions for the user:** …
```

---

## 2026-12-22: Session 10 · PC MEH-D · after `v1.0.0` · branch docs/readme-screenshots

**Done** (at the user's request)
- **Screenshots** of the running stack, the sign-in page, the API's answers, the tests and the coverage in the root README (`docs/images/`).
- **A zip of the repository**, ready to push: a clean clone with the whole history, every branch and every tag, without local files such as `.env`.
- **Cleanup on this PC:** this project's containers and sample database, leftover test databases of another project, unused images, the whole build cache, unused NuGet packages and temporary files.

**State at end:** `main` holds the release plus this README; the code is that of `v1.0.0`. The Compose stack doesn't exist at the moment: `docker compose … up -d --build --wait` creates it with an empty database, and `seed.ps1` fills it.

**Next:** the user pushes to GitHub (D-028), then their choice (ROADMAP "Next action").

**Open questions for the user:** those of session 9 (2: the files inside Docker's disk are gone, but its image on D: only shrinks when it is compacted with Docker stopped).

---

## 2026-12-22: Session 9 · PC MEH-D · Step 10 → CP-10, `v1.0.0` · branch step/10-release

**Done**
- **Contract:** `docs/api/openapi.json` published and frozen as `v1` (D-066); a test fails on any difference.
- **Production stack** for one Linux VM (D-065, resolves P-003): Traefik with HTTPS, Keycloak, PostgreSQL, backup script, realm script. Rehearsed with the documented commands, which found two defects (IS-045, IS-046).
- **Performance with 10 million events:** the 30-day summary and some combined searches timed out (IS-048, IS-049). Fixed with hourly counts kept by triggers (D-067) and indexes that hold every filter (D-068); every target is met. `performance.ps1` repeats the measurement (TESTING §9).
- **Release:** CHANGELOG, operations guide, a test that every acceptance outcome names existing tests. The last full run exposed a test that passed or failed by chance, now fixed (IS-051).
- The laptop restarted once; nothing was lost.

**State at end:** see CP-10 in the ROADMAP: every tier green, every gate met; merged and tagged `cp-10` and `v1.0.0` locally.

**Next:** the user's choice (ROADMAP "Next action").

**Open questions for the user** (none blocks anything that is done)
1. Retention periods (events 90 days, incidents 400 days, audit 7 years): confirm them with legal before production (D-062).
2. Disk space: Docker's disk image on D: grew by about 13 GB during the 10-million test and doesn't shrink by itself. Compact it with Docker stopped (Recommended · Cleanest), or leave it, because Docker reuses the space (Fastest).
3. Docker Desktop: start it at sign-in (Recommended · Fastest) or by hand (IS-028).
4. Windows port reservations: the permanent fix needs an administrator command (IS-007).
5. Docker's limit of 2 CPUs: 4 in `.wslconfig` would speed up the tests (Recommended · Fastest).
6. P-006 and P-007 belong to the front-end (DECISIONS).
7. D-030 to D-068 were decided by Claude: look through the summary table in DECISIONS and object where needed.

---

## 2026-12-22: Session 8 · PC MEH-D · Step 9 → CP-09 · branch step/09-hardening

**Done**
- **Policies:** DATA-RETENTION (events 90 days, incidents 400 days, audit 7 years; D-062) with a cleanup script that is a rehearsal until someone changes its last line; THREAT-MODEL (STRIDE); tests keep both documents true.
- **Hardening (D-063):** limits per person, request timeouts (`504 timeout`), reverse-proxy trust, HSTS and `Cross-Origin-Resource-Policy`, no `Server` header, TLS to the database by default, host names, log hygiene proven by tests, weekly CI checks and Dependabot.
- **Mutation testing (D-064):** `mutation.ps1`; Domain 90.83%, Application 85.47%. The survivors showed real gaps, now tested: nested secrets, values of exactly the maximum length, a profile change together with a later visit.
- The laptop restarted in the middle; nothing was lost (IS-042).

**State at end:** see CP-09 in the ROADMAP: every tier green, every gate met; merged and tagged `cp-09` locally.

**Next:** Step 10 on `step/10-release`, without questions.

**Open questions for the user** (none blocks the work): confirm the retention periods with legal before production; the older ones are in sessions 5 to 7.

---

## 2026-12-22: Session 7 · PC MEH-D · Step 8 → CP-08 · branch step/08-admin-audit

**Done**
- **Disk space (IS-037):** the user moved Docker's disk to D:; with their approval the NuGet caches and working files followed, and this project's untagged images were removed. Two side effects fixed: Docker's start (IS-038) and the .NET tool lookup (IS-041).
- **Step 8:** user administration (`/api/v1/admin/users…`, D-060), `GET /audit` and `GET /security/activity` (D-061); Keycloak's sign-in failures stay in Keycloak (D-059, resolves P-005). The first integration run found a real bug: the user list couldn't be ordered (IS-039).
- **Tests:** unit (privilege rules, handlers, criteria), integration (queries, the race for the last SuperAdministrator), functional (`UserAdministrationTests`, `AuditTests` with a proof for every audited action, matrix 270 cases, OpenAPI), E2E (Workflow D, with the new dev user `e2e-newcomer`).

**State at end:** see CP-08 in the ROADMAP: every tier green, every gate met; merged and tagged `cp-08` locally.

**Next:** Step 9 on `step/09-hardening`, then Step 10, without questions.

---

## 2026-12-20: Session 6 · PC MEH-D · Steps 5, 6 and 7 → CP-05, CP-06, CP-07 · branches step/05-event-search, step/06-incidents, step/07-metrics

**Done**
- Working without questions (the user's standing instruction, repeated before the user went to sleep): D-048 (search contract), D-049 (seed data), D-050 (search indexes after `EXPLAIN`), D-051 (capped total count), D-052 (smoke read-back with a pre-obtained token) and D-053 (`GET /me/sources`), all Recommended and decided by Claude.
- **Search:** `GET /api/v1/events` with period, severities, error categories, sources, endpoint (normalized like ingestion), correlation ID, `Newest`/`Longest` and paging; every invalid value explained under its parameter; the period echoed in UTC; the count capped at 10,000 with `totalCountCapped`.
- **Details:** `GET /api/v1/events/{id}`, with the exception's message and stack trace only for `events.read-exception-details` (`exceptionDetailsHidden` otherwise); `404` outside the scope.
- **Scope building blocks** for every later query: `SourceScope` (from `SignedInUser.Scope`), `WithinScope` (Infrastructure), `SourceFilter` (requested sources; out-of-scope and unknown get the same message). Now gated as critical code (Identity and access).
- **Source picker:** `GET /api/v1/me/sources`, found missing while writing the hand-off: investigators couldn't name sources without `sources.read`.
- **Data and plans:** `seed.ps1` + `properties/testing/seed/events.sql` (1,000,000 events in about 4 minutes); `EXPLAIN ANALYZE` at 1,000,000 events before and after; migration `EventSearchIndexes` (stored `duration_sort` and three indexes); every measured search now ≤ about 33 ms (the longest-over-30-days page went from 2.9 s to 0.08 ms). Plan tests pin the indexes on a 60,000-event seed.
- **Tests:** unit (criteria, mapping, handlers, scope and filter, `/me/sources`, culture pin), integration (queries, directory, plan tests, the seed's rows), functional (`EventSearchTests`, `VisibleSourcesTests`, matrix 130 cases, OpenAPI), E2E (Workflow B events part), smoke (`/events` needs a token; read-back with `SMOKE_ACCESS_TOKEN`).
- **Step 6, incidents:** the incident upsert inside the ingestion transaction (one statement, key order, the domain's rules, events linked; D-054); `GET /api/v1/incidents` with filters and two orders, details with `allowedNextStatuses`, the incident's events, the history, and `POST …/status-changes` with `expectedVersion`, the transition table, history and audit together (D-055); the shared `QueryReader`; the seed script builds incidents; D-056 documents the `+00:00` time format. Tests: unit (criteria, handlers), integration (upsert vs. the domain model over 30 random submissions, 6 concurrent submissions, queries, reviews and races), functional (`IncidentTests`, matrix 180 cases, OpenAPI), E2E (Workflow C). IS-034 logged (five wrong test expectations).
- **Step 7, summary metrics:** `GET /api/v1/metrics/summary` with zero-filled counts by severity, the top 10 failing endpoints (byte-order ties), `percentile_cont(0.95)` with the sample size, the echoed period ending by default at the next whole minute, and HybridCache per period and scope with `refresh` (D-057, D-058). Measured at 1M events: the percentile went from 6–8.6 s to under 1 s (duration index, 64 MB `work_mem`; IS-035); cold 30-day times are left to Step 10. Tests: unit (criteria, handler, wording guard), integration (percentile definitions, top 10, scope, cache), functional (period, cache, scope isolation, refusals, wording; matrix 190 cases), E2E (Workflow E drill-down). IS-035 and IS-036 logged.
- Logged IS-025 to IS-033: plan-test seeding starved parallel tests (now run alone), the paging message followed the server culture, a wrong plan expectation, Docker Desktop not running after the PC restart, hand-off timestamps documented with `Z`, E2E tokens that could expire in slow runs (now renewed), resets and timeouts while another project saturated the Docker VM (60 s test connection timeout, one Docker job at a time), and EF Core warnings and errors for normal, handled cases (now at Debug). The restart also moved Windows' reserved ports over 8080/8081 (IS-007): this PC's Compose now uses 18080/18081.

**State at end**
- Steps 5, 6 and 7 committed on their branches (code and tests, then docs, each), merged into `main` with `--no-ff` and tagged **`cp-05`**, **`cp-06`** and **`cp-07`** locally (nothing pushed, D-028).
- Test results at CP-05: build 0 warnings (Debug and Release); unit 1,203, integration 131, functional 250 (matrix 130), E2E 29 (alone; three earlier runs hit IS-031 under another project's load), smoke 7 (with the read-back), all green.
- Test results at CP-06: build 0 warnings (Debug and Release); unit 1,234, integration 149, functional 307 (matrix 180), E2E 30 (two earlier runs lost requests to IS-031 resets; E2E clients now retry those), smoke 7, all green.
- Coverage at CP-05: line 99.94% / branch 98.52%; Identity and access (with the scope classes) 100% / 96.60%; Ingestion 100% / 98.35%; Audit writer 99.48% / 97.62%; Domain 100% / 99.65%.
- Coverage at CP-06: line 99.94% / branch 98.53%; Incidents 100% / 98.77%; Ingestion 100% / 98.36%; Identity and access 100% / 96.60%; Audit writer 99.48% / 97.62%; Domain 100% / 99.65%.
- Test results at CP-07: build 0 warnings (Debug and Release); unit 1,244, integration 160, functional 323 (matrix 190), E2E 31, smoke 7, all green.
- Coverage at CP-07: line 99.94% / branch 98.52%; critical modules unchanged from CP-06.
- The Compose stack is stopped and its volume kept; on this PC it uses ports 15432/18080/18081 (IS-007 after the restart). Its database holds about 1,000,000 seeded events and the `EventSearchIndexes` migration (applied with the idempotent script, 71 s).

**Next**
- Step 8 (administration, audit and security visibility) on `step/08-admin-audit` from `main`, then Steps 9 and 10, without questions (P-005 at Step 8 with its Recommended option).

**Open questions for the user** (none blocks the work)
- Review the decisions taken without you: D-030 to D-058 (DECISIONS.md). Any of them can be overruled.
- IS-007 permanent fix on this PC (needs an administrator): restore the Windows default dynamic port range (Recommended · Cleanest), or keep per-PC port overrides in `.env` (Fastest).
- IS-028: let Docker Desktop start at sign-in on MEH-D (Recommended · Fastest), so a restart doesn't stop the container test tiers.
- P-006 and P-007 (front-end) are for when front-end work starts: token handling in the browser (BFF, Recommended · Cleanest; or PKCE in the browser, Fastest) and where the front-end code lives (separate repository, Recommended · Cleanest; or `src/web/`, Fastest).

---

## 2026-12-19: Session 5 · PC MEH-D · Step 4 → CP-04 · branch step/04-ingestion

**Done**
- Working without questions (the user's standing instruction), with the Recommended options recorded as decided by Claude: D-042 (each event read on its own), D-043 (sanitizer), D-044 (body limits), D-045 (per-source rate limiting), D-046 (bulk insert and deadlock retry), D-047 (access rules in OpenAPI).
- **Ingestion:** `POST /api/v1/ingest/events` with the source's API key: the submission rules (1–500 events), per-event validation that collects every reason, partial acceptance, duplicates (stored, repeated in the batch, or sent concurrently) reported as `Duplicate`, the source taken only from the key.
- **Sanitizer:** sensitive attribute names, an optional allowlist, and ordered detectors for private keys, JWTs, `obs_` keys, access-key formats, auth headers, bearer/basic credentials, URL passwords, `password=` assignments, card numbers and e-mail addresses; idempotent, counted, reported per field.
- **Storage:** one `unnest` insert per submission in `eventId` order with `ON CONFLICT DO NOTHING RETURNING id`, retried on deadlocks and serialization failures.
- **Protection:** 64 KiB / 5 MiB body limits (declared length, Kestrel per request, bounded read), per-source token bucket with `429` + `Retry-After` and the new `security.rate_limited` record; the OpenAPI document declares the `Bearer` and `ApiKey` schemes, and each operation carries its permission and MFA rule.
- **Tests:** unit (reader, handler, detectors with a property test, name policy, settings, retry, limits, JSON reading, rate limiting, the documented request shape), integration (every column, duplicates, 500 in order, 6 concurrent submissions without a deadlock, a forced deadlock retried), functional (ingestion, rate limits, the authorization matrix with sources, OpenAPI security, secret canaries), E2E (Workflow A, Kestrel limits), smoke (`401` with an `ApiKey` challenge, the ingestion round trip with `SMOKE_INGEST_KEY`).
- Logged IS-021 to IS-024: the "1 seconds" wording, the test server's missing body limit, an E2E run that outlived the session (stopped by PID and rerun with a log file), and two wrong test expectations.

**State at end**
- Step 4 committed on `step/04-ingestion` (code and tests, then docs), merged into `main` with `--no-ff` and tagged **`cp-04`** locally (nothing pushed, D-028).
- Test results: build 0 warnings (Debug and Release); unit 1,144, integration 108, functional 205, E2E 27, smoke 5 (against a fresh Compose stack, with a smoke key), all green; the sign-in, realm and ingestion E2E classes also pass against Compose (24).
- Coverage: line 99.93% / branch 98.45%; Ingestion 100% / 98.35%; Identity and access 100% / 96.75%; Audit writer 99.48% / 97.62%; Domain 100% / 99.65%.
- The Compose stack is stopped and its volume kept; it now holds a `Smoke checks …` source with one smoke event.

**Next**
- Step 5 (event search and details) on `step/05-event-search` from `main`, then Steps 6 to 10 in order, without questions.

**Open questions for the user** (none blocks the work)
- Review the decisions taken without you: D-030 to D-047 (DECISIONS.md). Any of them can be overruled.
- IS-007 permanent fix on this PC (needs an administrator): restore the Windows default dynamic port range (Recommended · Cleanest), or keep per-PC port overrides in `.env` (Fastest).
- P-006 and P-007 (front-end) are for when front-end work starts: token handling in the browser (BFF, Recommended · Cleanest; or PKCE in the browser, Fastest) and where the front-end code lives (separate repository, Recommended · Cleanest; or `src/web/`, Fastest).

---

## 2026-12-19: Session 4 · PC MEH-D · Step 3 → CP-03 · branch step/03-identity-access

**Done**
- The user asked for **all remaining steps to be done without asking**, with only critical questions saved for their return. Open choices take their Recommended option and are recorded as decided by Claude: D-036 (Auditors without exception details; resolves P-002), D-037 (MFA from `amr`, OTP for `platform-admins`), D-038 (deny by default, 404/405 kept), D-039 (bootstrap users from configuration), D-040 (background writer for security events and key usage), D-041 (token validation settings).
- **People:** JwtBearer against Keycloak (no default scheme, original claim names, fixed rejection reasons); provisioning without roles on first sign-in, profile refresh, disabled accounts refused; bootstrap SuperAdministrator and initial roles from configuration, all audited; `GET /api/v1/me`.
- **Authorization:** one policy per endpoint, a fallback requirement for endpoints without one, `403 forbidden` / `mfa-required` / `account-disabled` problems, and a security record for each refusal.
- **Sources:** the `ApiKey` scheme (`obs_<keyId>_<secret>`, SHA-256, constant time, one identical `401` for every refusal), key-usage throttling, and source administration (register, list, get, disable, enable, revoke, create and revoke keys), all audited.
- **Keycloak realm:** `browser with mfa` and `direct grant with mfa` flows, `amr` mappers, `platform-admins` group with conditional OTP, fixed user IDs, `e2e-admin-nootp`. Compose: issuer and back-channel settings (`KC_HOSTNAME_BACKCHANNEL_DYNAMIC`, `MetadataAddress`); `setup-dev.ps1` sets the Keycloak authority for `dotnet run`.
- **Tests:** unit (key format, authenticator, sign-in, aggregator, handlers, access decisions, settings, problem mapping), integration (repositories, sign-in race, unit of work, source queries, credential lookup, usage writer, background flusher), functional (authorization matrix, no unprotected endpoint, tokens, API keys, `/me`, source administration, security records and leak canaries), E2E (real Keycloak sign-in per role with TOTP, MFA refusal, forbidden operator, tampered token), smoke (`401` on a protected endpoint).
- Contract: the key-revoke route became `POST /admin/sources/{sourceId}/keys/{id}/revoke` (the key's `id`, so it can't be mixed up with the public `keyId`). hand-off §2–§11 and §13 updated.
- Found and logged IS-016 to IS-020: a vulnerable transitive package from JwtBearer (pinned), group root routes with a trailing slash, `jsonb` normalization in tests, an HTTPS check that would have broken real deployments (removed before commit), and another project's test run saturating the shared Docker VM.

**State at end**
- Step 3 committed on `step/03-identity-access` (code and tests, then docs), merged into `main` with `--no-ff` and tagged **`cp-03`** locally (nothing pushed, D-028).
- Test results: build 0 warnings (Debug and Release); unit 890, integration 101, functional 165, E2E 23, smoke 3 (against a fresh Compose stack), all green; the sign-in E2E classes also pass against Compose (19).
- Coverage: line 99.90% / branch 98.65%; Identity and access 100% / 96.75%; Audit writer 99.48% / 97.62%; Domain 100% / 99.65%.
- This PC's Compose volume was recreated (`down -v`) for the new realm after checking that it held no platform data; the stack is stopped and the volume kept.

**Next**
- Step 4 (event collection) on `step/04-ingestion` from `main`, then Steps 5 to 10 in order, without questions (the user's standing instruction).

**Open questions for the user** (none blocks the work)
- Review the decisions taken without you: D-030 to D-041 (DECISIONS.md). Any of them can be overruled.
- IS-007 permanent fix on this PC (needs an administrator): restore the Windows default dynamic port range (Recommended · Cleanest), or keep per-PC port overrides in `.env` (Fastest).
- P-006 and P-007 (front-end) are for when front-end work starts: token handling in the browser (BFF, Recommended · Cleanest; or PKCE in the browser, Fastest) and where the front-end code lives (separate repository, Recommended · Cleanest; or `src/web/`, Fastest).

---

## 2026-12-19: Session 3 · PC MEH-D · Step 2 → CP-02 · branch step/02-domain-persistence

**Done**
- The user started Step 2 and asked for it to run without stopping, with questions saved for later. Every open choice was decided with its Recommended option and recorded as decided by Claude: D-030 (two database roles), D-031 (seeded property tests), D-032 (attribute values as strings), D-033 (storable text), D-034 (schema conventions), D-035 (lenient endpoint normalization).
- **Domain model:**
  - Value objects and the incident key (fingerprint from type, main location and endpoint).
  - Aggregates `Event`, `Incident` (status machine, counters, occurrences since review), `Source` with its API keys, `PlatformUser` and `AuditEntry`.
  - The role → permission catalog. Auditors get no exception details for now, the Recommended answer to P-002, until the user decides.
- **Persistence:**
  - EF Core mappings and the `InitialSchema` migration, with append-only triggers and the grants of the application role.
  - The snake_case naming convention and check constraints.
  - Readiness fails while migrations are pending.
  - Migrate-on-startup runs as the owner, unpooled; `migrations-script.ps1` writes the script for production.
  - Compose, E2E and the integration fixture create both roles.
- **Tests:**
  - Unit: every status transition, property tests, the rules of every aggregate.
  - Integration: schema, idempotent script, rollback, round trips as the application role, every constraint, the privilege matrix, append-only, concurrency, startup.
  - Functional: readiness `503` for an un-migrated database.
- Closing the last coverage gaps found three behaviors without a test: the token rule for long readable endpoint segments, local-function frames in the fingerprint, and looking up an API key by its ID alone. Tests added for all three.
- Found and fixed IS-009 to IS-015: an EF Core version conflict, CRLF and BOMs from Windows tools, analyzers on the generated migration, a wrong SQLSTATE in a test, text PostgreSQL can't store, an idle owner connection after migrating, and a docs claim that only a superuser could bypass the append-only triggers (the owner can too).
- This PC's Compose volume predated the roles. After checking that it held no platform data (only the Keycloak dev realm), it was recreated with `down -v` (README step 5).
- New `docs/OPERATIONS.md` (database roles, production migrations); ARCHITECTURE §6 rewritten; TESTING, CONVENTIONS (migration workflow), hand-off (§9 data rules, §11, §13) and CLAUDE.md updated.

**State at end**
- Step 2 committed on `step/02-domain-persistence` (domain, persistence, docs), merged into `main` with `--no-ff` and tagged **`cp-02`** locally (nothing pushed, D-028).
- Test results: build 0 warnings (Debug and Release); unit 693, integration 86, functional 24, E2E 10, smoke 2 (against Compose), all green.
- Coverage: line 99.89% / branch 99.44%; Domain 100% / 99.65%.
- The Compose stack is stopped; its volume is kept.

**Next**
- The user answers the questions below. Then Step 3 (identity, access control and source identity) on a new branch `step/03-identity-access` from `main`.

**Open questions for the user**
- P-002 (needed in Step 3): should Auditors see full exception details (stack traces)? No, least privilege, with an explicit extra permission that can grant it (Recommended · Cleanest; already applied provisionally). Yes, for all Auditors (Fastest).
- IS-007 permanent fix on this PC (needs an administrator): restore the Windows default dynamic port range (Recommended · Cleanest), or keep per-PC port overrides in `.env` (Fastest).
- Go-ahead for Step 3.

---

## 2026-12-19: Session 2 · PC MEH-D · CP-00 → Step 1 → CP-01 · branch step/01-scaffold

**Done**
- The user **approved ROADMAP.md**, started Docker Desktop (IS-001 fixed, verified with server 29.10.1), and decided to **stay local for now and push to GitHub later** (D-028; IS-002 deferred; CI will be GitHub Actions, which resolves P-004).
- Wrote `docs/hand-off.md` for the front-end agent: roles, checkpoint unlock table, auth flow, API conventions, error codes → UI behavior, screens → endpoints, product rules, payload sketches, local environment, working agreement.
- Doc fixes made during planning: `global.json` minimum 10.0.100 (D-005 amendment); tool-required root entries `.config/`, `.dockerignore`, `.github/` (D-004 clarification); ProblemDetails `type` URN + `code` (D-025); new pending P-007 (front-end repository location); CORS moved into the Step 1 baseline; test JWT issuer and OTP moved to Step 3; new IS-004 (Docker has 2 CPUs / 2.8 GiB).
- CP-00 merged and tagged locally (`cp-00`).
- **Step 1 built and verified**:
  - Solution `ObservabilityPlatform.slnx` with 5 `src/` and 6 `tests/` projects.
  - API host baseline: ProblemDetails, correlation ID, security headers, CORS allowlist, OpenAPI + Scalar, health, logging, OpenTelemetry, `TimeProvider`.
  - EF Core/Npgsql baseline with migrate-on-startup.
  - Chiseled non-root Dockerfile, Compose stack and Keycloak dev realm.
  - Test kit with template-database cloning, and all five tiers.
  - Architecture tests, coverage pipeline and gate, and the scripts.
  - GitHub Actions workflow (not run yet, IS-002).
- Switched `dotnet test` to Microsoft.Testing.Platform mode with `coverlet.MTP` (D-029, IS-005).
- Logged and handled:
  - IS-006: an E2E test expected the wrong Keycloak status.
  - IS-007: Windows reserved port 5432 on this PC. Workaround `POSTGRES_PORT=15432`; the scripts now detect reserved ports.
  - IS-008: the setup script echoed a dev password. `Invoke-Native -Secrets` now masks it.
- Small script fixes found in review:
  - `.env` is written with LF line endings.
  - The readiness wait in `smoke.ps1` sleeps on every retry.
  - Coverage percentages print in invariant culture.
  - `test.ps1` tolerates an all-skipped smoke tier.
- Added tests for the last two uncovered branches (CORS origin parsing, correlation middleware without an Activity) and for the `TimeProvider` registration.

**State at end**
- Step 1 committed on `step/01-scaffold`, merged into `main` with `--no-ff` and tagged **`cp-01`** locally (nothing pushed, D-028).
- Test results: build 0 warnings (Debug and Release); unit 187, integration 5, functional 23, E2E 10, smoke 2 (against Compose), all green.
- Coverage: line 100% / branch 100%.
- The Compose stack is stopped; its PostgreSQL volume is kept.

**Next**
- Step 2 (domain model and persistence) on a new branch `step/02-domain-persistence` from `main`.

**Open questions for the user**
- IS-007 permanent fix on this PC (needs an administrator): restore the Windows default dynamic port range (Recommended · Cleanest), or keep per-PC port overrides in `.env` (Fastest).

---

## 2026-12-19: Session 1 · PC MEH-D · Step 0 · branch main

**Done**
- Read the product spec and stored it as `docs/Features.md`.
- Inspected the environment: .NET SDK 10.0.405, git 2.56.1, Docker Desktop installed but stopped (IS-001), no GitHub CLI (IS-003), Windows PowerShell 5.1 only (no `pwsh`).
- Asked the user four decisions; they chose the Recommended option each time: D-001 Keycloak/OIDC, D-002 `New` status with manual-only changes, D-003 remote + push at checkpoints, D-004 `properties/` holds all non-code assets.
- Recorded all technical decisions D-005 … D-027 and the pending questions P-001 … P-006.
- Wrote ARCHITECTURE, TESTING (5 tiers, coverage gates, AC-01 … AC-22 traceability), CONVENTIONS, ROADMAP (Steps 0–10 with checkpoints), the issue log and this journal.
- `git init -b main`, `.gitignore`/`.gitattributes`, versioned docs-sync `pre-push` hook (`core.hooksPath`), and `CLAUDE.md` via `/init`.
- Verified the hook in a throwaway clone with a throwaway remote. All 6 scenarios behaved as designed: pushing `main` → allowed; new branch with code but no docs → **refused**; code + docs → allowed; an update with code only → **refused**; tag push → allowed; branch delete → allowed.

**State at end**
- Bootstrap commit on `main` (no remote yet, IS-002). No code yet: the folders `src/`, `tests/` and `properties/` contain README placeholders only.

**Next**
- The user approves ROADMAP.md, then write `docs/hand-off.md` and reach CP-00.
- The user provides the remote URL, then add `origin` and push `main` and the tags.
- Start Step 1 (`step/01-scaffold`); Docker Desktop must be running first (IS-001).

**Open questions for the user**
- Approval of ROADMAP.md.
- The git remote URL (empty private repository).
