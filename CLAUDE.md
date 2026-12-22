# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

The backend (C# / .NET 10) of a self-hosted **Backend Observability & Operations Platform**. Backend apps send events; the platform stores them safely, groups repeated exceptions into incidents with a review workflow, offers search and summary metrics, and enforces strict access control and audit. The product spec is `docs/Features.md`. The web front-end is built by a **separate agent** from `docs/hand-off.md`.

**Current state:** check `docs/ROADMAP.md` → "▶ Current position". Since CP-03 people sign in with Keycloak tokens and sources with API keys (`GET /api/v1/me`, source administration); since CP-04 sources report events (`POST /api/v1/ingest/events`); since CP-05 people search and open events (`GET /api/v1/events`, `/events/{id}`, `/me/sources`); since CP-06 exception events are grouped into incidents at ingestion and people review them (`/api/v1/incidents…`); since CP-07 there is a summary (`/api/v1/metrics/summary`, HybridCache); since CP-08 administrators manage people (`/api/v1/admin/users…`) and read the audit log and refused requests (`/api/v1/audit`, `/api/v1/security/activity`); since CP-09 the API is hardened (limits per person, timeouts, proxy and TLS settings) and there is a retention policy with a controlled cleanup; **CP-10 is `v1.0.0`, the complete MVP**: the contract is frozen in `docs/api/openapi.json`, and there is a production stack in `properties/docker/production/`.

## Start of every session (work may continue on another PC)

The repository is the only memory. Nothing important lives only in a local Claude memory.
1. `git fetch --all --prune`, switch to the branch named in ROADMAP "▶ Current position", then `git pull --ff-only`.
2. Read ROADMAP "▶ Current position" → open items in `docs/infra-issues.md` → newest entry in `docs/SESSION-LOG.md`.
3. On a new clone, run once: `git config core.hooksPath properties/git-hooks`.

## Standing rules from the product owner

- **Label every decision you ask the user to make:** each option gets `Recommended`, `Cleanest` and/or `Fastest` (stackable). The recommended option goes first. Record outcomes in `docs/DECISIONS.md`; pending questions are listed there as `P-xxx`, each with the step at which to ask.
- **Ask before starting** when something is genuinely the user's call. Otherwise decide, document it in DECISIONS.md as decided by Claude, and move on.
- **Docs-sync:** never create, merge or push a branch with stale docs. Every push that touches `src/`, `tests/` or `properties/` also updates `docs/` (at least the ROADMAP task boxes, "▶ Current position" and SESSION-LOG). The `pre-push` hook enforces this; never use `--no-verify` unless the user explicitly asks.
- **Log every bug and infra/env problem** in `docs/infra-issues.md` (ID `IS-NNN`, type, severity, PC name, root cause, fixing commit), even if fixed in minutes.
- **Root layout is fixed:** `properties/` (all non-code assets: `build/`, `docker/`, `scripts/`, `testing/`, `git-hooks/`), `src/`, `tests/`, plus `docs/`. Don't add other top-level folders, except tool-mandated hidden ones such as `.github/` for CI.
- **`docs/hand-off.md`** (created at CP-00, after the user approved the roadmap) is the front-end agent's contract. Add a row to its §13 change log in the same push as any API contract change, and review its §14 requests at the start of each session.
- **Remote:** the repository is **local-only for now**; the user will push it to GitHub later (D-028). Until then, checkpoints are merged and tagged locally and nothing is pushed.
- **Never describe a feature as working unless a passing test proves it** (spec rule 10). Checkpoint blocks record evidence: test counts and coverage numbers.
- **Git flow:** one branch per roadmap step (`step/NN-name`). At a checkpoint, merge into `main` with `--no-ff`, tag `cp-NN`, and push. Push the step branch at the end of every session. The exact commands are in `docs/CONVENTIONS.md` §4–5.

## Commands

```powershell
powershell -File properties/scripts/setup-dev.ps1           # once per clone: hooks, tools, properties/docker/.env, user-secrets
dotnet build ObservabilityPlatform.slnx                     # must be 0 warnings (warnings are errors)
dotnet test --project tests/ObservabilityPlatform.UnitTests # fast, no Docker
dotnet test --project tests/ObservabilityPlatform.UnitTests --filter "FullyQualifiedName~CorsSettings"   # one class or test
powershell -File properties/scripts/test.ps1 -Tier unit|integration|functional|e2e|smoke|all
powershell -File properties/scripts/coverage.ps1            # unit+integration+functional, merged coverage + gates (fails below thresholds)
docker compose -f properties/docker/compose.yaml up -d --build --wait   # API :8080 + PostgreSQL 18 :5432 + Keycloak :8081
powershell -File properties/scripts/smoke.ps1 -Up           # Compose up, wait for /health/ready, run smoke tests
powershell -File properties/scripts/mutation.ps1           # Stryker on Domain + Application, score gate 80% (minutes; don't build meanwhile)
powershell -File properties/scripts/seed.ps1               # realistic events in the Compose database (-Events, -Days; TESTING.md §8)
dotnet run --project src/ObservabilityPlatform.Api          # API on the host at http://localhost:5080 (needs the Compose database)
dotnet tool run dotnet-ef migrations add <Name> --project src/ObservabilityPlatform.Infrastructure --startup-project src/ObservabilityPlatform.Infrastructure --output-dir Persistence/Migrations   # then docs/CONVENTIONS.md §8.1
powershell -File properties/scripts/openapi.ps1             # publish an intended contract change to docs/api/openapi.json (D-066)
powershell -File properties/scripts/performance.ps1         # measure a seeded Compose stack against the targets (TESTING.md §9)
powershell -File properties/scripts/production-realm.ps1 -WebOrigin https://…   # Keycloak realm for production (OPERATIONS §6)
powershell -File properties/scripts/migrations-script.ps1   # idempotent SQL script, how production applies the schema (docs/OPERATIONS.md)
```

- `dotnet test` runs in **Microsoft.Testing.Platform mode** (`global.json`, D-029): always pass `--project`; a bare path doesn't work. Coverage uses `coverlet.MTP` options that only `coverage.ps1` passes.
- Integration, functional and E2E tests need **Docker running** (Testcontainers). Only Windows PowerShell 5.1 is guaranteed on the main dev PC, so scripts must stay 5.1-compatible (they also run under pwsh in CI). Pass any secret argument through `Invoke-Native -Secrets`, so it is masked in the echoed command line (IS-008).
- `properties/docker/.env` is per PC (git-ignored): Compose passwords and host ports. `setup-dev.ps1` also sets the API's user-secret `Authentication:Authority` from `KEYCLOAK_PORT`, so `dotnet run` accepts tokens from the Compose Keycloak. Windows can reserve host ports (IS-007); the scripts detect this. On the main dev PC, `POSTGRES_PORT=15432`. Re-run `setup-dev.ps1` after pulling: it adds keys that are new in `.env.example`. A Compose volume created before CP-02 must be recreated once (`down -v`).
- **Two database roles (D-030):** the API connects as `observability_app` (`ConnectionStrings:Platform`, least privilege); migrations run as the owner `observability` (`ConnectionStrings:PlatformMigrations`, on startup in Development/Compose only). Grants live in the migrations, so a new table needs its grants there, or the application role can't use it and `ApplicationRoleTests` fails. Tests read and write as the application role (`TestDatabase.ApplicationConnectionString`).
- **Line endings:** the repo is LF. EF Core's migration generator (CRLF + BOM) and Python text mode on Windows (CRLF) break this; normalize before committing, and before Compose mounts a script into Linux (IS-010).
- Shared test helpers live in `tests/ObservabilityPlatform.Testing` (template-database fixtures, `PlatformApiFactory`). Every test project gets xUnit v3, Shouldly and coverlet from `properties/build/Tests.props` (any project whose name ends with `Tests`).

## Architecture (big picture; details in docs/ARCHITECTURE.md)

- **Clean Architecture + feature slices, one deployable:** `Domain` (no dependencies) ← `Application` (use cases + ports) ← `Infrastructure` (EF Core, SQL) / `Api` (Minimal APIs, authentication and authorization). `Contracts` holds the HTTP DTOs, and query handlers may return them directly. Code is grouped by feature (`Ingestion`, `Events`, `Incidents`, `Metrics`, `Administration`, `Audit`, `Identity`). Handlers are plain injected classes, with no mediator. Architecture tests enforce the dependency rule.
- **Two authentication schemes that are never interchangeable:** people send Keycloak OIDC JWTs (`Bearer`); reporting apps send per-source API keys (`Authorization: ApiKey obs_<keyId>_<secret>`, only a SHA-256 hash is stored). An event's source comes **only** from the API key, never from the payload.
- **Authorization:** roles (Operator, Auditor, Administrator, SuperAdministrator) map to a static permission catalog. Every endpoint declares its policy (`RequirePermission`, `RequireSignedInUser`, `RequireSourceApiKey`, or `AllowAnonymous`); the fallback policy refuses endpoints that don't, while unmatched routes keep `404`/`405` (D-038), and a functional test enumerates every endpoint against the authorization matrix. Every query and command filters by the user's **source scope** (`SignedInUser.Scope`; `WithinScope` in Infrastructure queries; `SourceFilter` checks requested `sourceId`s), and out-of-scope IDs return `404`. 🔐 admin permissions also require an MFA-authenticated token (the `amr` claim, D-037). A disabled user is refused even with a valid token. First users get roles from `Bootstrap` settings (D-039); refusals are aggregated per minute and written by a background flusher (D-040). User administration follows `PrivilegeRules` (D-060): only a SuperAdministrator changes admins, nobody changes themselves, and one active SuperAdministrator always stays (advisory lock).
- **Ingestion is synchronous and transactional:** validate each event (partial acceptance) → sanitize secrets **before** storing → insert sorted by `eventId` with `ON CONFLICT (source_id, client_event_id) DO NOTHING` → upsert incidents for **newly inserted** exception events only, sorted by key (deadlock-safe) → commit → respond with a result for every event. Duplicates count as accepted but are never stored twice.
- **Incidents:** the key is `(source, environment, SHA-256(type | main location | endpoint))`, with line numbers stripped. Status machine: `New` → `Reviewed`/`Muted`/`Reopened`, changed only manually (D-002). A recurrence after review only bumps `occurrencesSinceReview`. Status changes use a dedicated `status_version` for optimistic concurrency (not `xmin`, because ingestion updates counters on the same row) and write history plus audit in the same transaction.
- **Audit:** `audit_log` is append-only, enforced in PostgreSQL by triggers and grants, and written in the same transaction as the change. Security failures are aggregated per minute before being written. A new audited action needs a performer in `AuditTests` (functional), which proves that it is recorded and found.
- **Hardening (D-063):** the endpoint conventions add the per-person rate limit; requests time out after `RequestLimits:Timeout` (`504 timeout`), so pass the cancellation token on; forwarded headers count only from `ReverseProxy` settings; `Database:RequireTls` is on by default and switched off explicitly in Development, Compose and tests. A new threat or endpoint type belongs in `docs/THREAT-MODEL.md`.
- **Contract (D-066):** `docs/api/openapi.json` is frozen as `v1`: `OpenApiContractTests` fails on any difference. Only additions are allowed; publish them with `openapi.ps1` plus a hand-off §13 row.
- **Production (D-065):** one Linux VM with Traefik in front (`properties/docker/production/`, OPERATIONS §6–8). `ProductionStackTests` guards it; rehearse a change by starting the stack, because file checks alone missed two defects (IS-045, IS-046).
- **Retention (D-062):** a new table needs a row in `docs/DATA-RETENTION.md` (a unit test checks it). Cleanup is the manual `properties/scripts/retention-cleanup.sql`; the application never deletes.
- **Metrics (D-067):** whole hours come from `event_hourly_counts` and `event_hourly_durations`, which **triggers on `events` keep exact** (never write them elsewhere, never disable the triggers); the rest of the period and the exact p95 come from the events. Short HybridCache with `refresh=true`. Responses always echo the exact period.
- **Search (D-068):** a new filter of the event search must also be in the `INCLUDE` columns of the other filter indexes. Check query changes with 10M events (TESTING.md §9); 1M hid two timeouts.
- **Persistence:** snake_case schema with `pk_/fk_/ix_/ux_/ck_` names; check constraints mirror the domain rules; foreign keys are `RESTRICT` (D-034). `audit_log` and `incident_status_changes` are append-only (trigger for the owner, no grant for the application role).
- **Conventions:** time only through `TimeProvider` (`FakeTimeProvider` in tests); UUIDv7 IDs; `Result` objects for expected failures mapped to RFC 9457 ProblemDetails; never log tokens, keys or payloads. External free text goes through `TextRules.ToStorable` and is cut with `TextRules.Cut`/`Truncate`, never `[..n]` (D-033).

## Testing requirements (docs/TESTING.md)

- Five tiers, one project each: Unit (+ architecture tests), Integration (real PostgreSQL via Testcontainers, each test class in its own database cloned from a migrated template), Functional (in-process API + real database + test JWT issuer), E2E (container image + real Keycloak with TOTP + PostgreSQL), Smoke (any running environment, configured by environment variables).
- Never use the EF in-memory provider or SQLite.
- Coverage gates over merged unit + integration + functional runs: overall **≥ 85% line / ≥ 80% branch**; critical modules (Domain, ingestion validation and sanitization and writer, incident workflow, identity and access, API keys, audit writer) **≥ 95% / ≥ 90%**.
- Must-have security tests: the authorization matrix (every endpoint × role), "no unprotected endpoint", IDOR checks, and secret-leak canaries (responses, database, audit, logs).
- Every acceptance outcome `AC-01`…`AC-22` (Features §11) maps to a passing test in TESTING.md §7; `AcceptanceTraceabilityTests` checks that those tests exist.

## Packages

Package versions are managed centrally under `properties/build/`. Banned because their licenses became commercial: MediatR ≥ 13, AutoMapper ≥ 15, FluentAssertions ≥ 8, MassTransit ≥ 9. Use plain handlers, explicit mapping and Shouldly instead. The approved list is in DECISIONS D-020.
