# Testing Strategy

> **Status: all five tiers, the test kit and the coverage gate exist since Step 1 (CP-01).** This document is binding: a feature is only "done" when its tests in the right tiers exist, pass, and keep the coverage gates green (spec rule 10: planned ≠ completed).

## 1. Principles

1. **Test behavior, not implementation.** Assertions target observable outcomes: return values, HTTP responses, database state, audit entries.
2. **Real dependencies where it matters.** Anything that touches persistence runs against **real PostgreSQL** (Testcontainers). The EF in-memory provider and SQLite are never used, because they hide SQL, constraint, upsert and concurrency behavior.
3. **Deterministic.** No `DateTime.UtcNow` (use `FakeTimeProvider`), no random data without a fixed seed, and no sleeping (use polling with timeouts only in E2E).
4. **Independent.** Every test sets up its own data and can run alone, in any order, in parallel with other test classes.
5. **Readable.** Arrange / Act / Assert, builders for test data, and one behavior per test. Names follow `Subject_Scenario_ExpectedOutcome`.
6. **Security is tested like a feature.** Authorization matrices, IDOR attempts, secret-leak canaries and limit breaches are first-class tests.

## 2. Test tiers

| Tier | Project (`tests/`) | Proves | Runs against | Speed | When |
|---|---|---|---|---|---|
| **Unit** | `ObservabilityPlatform.UnitTests` | Domain rules, validators, sanitizer, fingerprinting, endpoint normalization, permission catalog, key generation and verification, result mapping, **architecture rules** | Nothing external | ms | Every build, before every push |
| **Integration** | `ObservabilityPlatform.IntegrationTests` | Persistence: EF mappings, migrations, hand-written SQL (bulk insert, upserts, metrics), constraints, DB-enforced append-only audit, concurrency | PostgreSQL container | seconds | Before every push, CI |
| **Functional** | `ObservabilityPlatform.FunctionalTests` | Each feature through HTTP: contracts, status codes, ProblemDetails, validation, authN/Z matrix, IDOR, audit creation, limits, rate limits, caching semantics | In-process API (`WebApplicationFactory`) + PostgreSQL container + test JWT issuer | seconds | CI, before checkpoints |
| **End-to-end (E2E)** | `ObservabilityPlatform.E2ETests` | Spec workflows **A–E** across the real deployment: container image, Keycloak login with MFA, PostgreSQL, network | Containers on a Docker network (Testcontainers), or any running stack via `E2E_BASE_URL` | minutes | CI on `main` and step branches, before every checkpoint |
| **Smoke** | `ObservabilityPlatform.SmokeTests` | A deployment is alive and safe: health, auth enforced, ingest → query round trip with a dedicated smoke source | Any running environment, configured by environment variables | seconds | After every `docker compose up` or deployment |

Shared helpers live in `tests/ObservabilityPlatform.Testing`: data builders, the PostgreSQL template-database fixture, the test token issuer, API clients, and canary secrets.

### 2.1 Tier details

**Unit**
- Covers pure code only. Ports are replaced with small hand-written fakes; NSubstitute is used only when a fake would be heavier than the test.
- **Property-based tests** (D-031): `PropertyCheck.ForAll(seed, generate, property)` checks a property against 1,000 inputs from a `System.Random` with a fixed seed, and a failure names the seed, run and input. Each test has its own seed (search the code for `seed:` before picking one). In place since Step 2: endpoint normalization (idempotent, IDs never survive), stack-frame normalization (idempotent, line numbers and paths never change the fingerprint), storable text (never NUL or a lone surrogate, length kept) and surrogate-safe cuts. Since Step 4: the sanitizer (600 random texts with 0 to 4 secrets of 10 kinds: every secret is gone, every one is counted, and redacting again changes nothing).
- **Model checks without a database:** the EF model has no change missing from the migrations (`HasPendingModelChanges`), and every table, column, key, index and check constraint follows the naming convention (ARCHITECTURE §6.2).
- **Identity and access (Step 3):** API-key format, generation and parsing; the authenticator's refusal reasons and constant-time check; key-usage throttling; sign-in (provisioning, bootstrap grants, profile refresh, conflicts); the security-event aggregator (grouping per minute, overflow cap, restore after a failed write); the source handlers and their audit entries; the access decision order (disabled → permission → MFA), the fallback requirement, token-failure reasons, settings validation and the result-to-problem mapping.
- **Ingestion (Step 4):** every branch of reading an event (each field's types, limits and domain rules, all reasons collected, duplicates, `source*` fields, redaction per field, allowlist and extra sensitive names, cutting after redaction); the submission rules and duplicates inside a batch (`IngestEventsHandlerTests` with a fake store); each secret detector with positive and look-alike cases; attribute-name policy; settings validation; the deadlock retry; the body-limit middleware, the bounded JSON reader (`415`, `413` declared and while reading, Kestrel's `413`, malformed and too-deep JSON) and the rate-limit partitioning.
- **Event search (Step 5):** `EventSearchCriteriaTests` (the defaults, every value read ignoring case and spaces, blank values, each invalid value with its parameter and message, every problem reported at once, paging rules, the count cap pinned to the paging depth); `EventQueryHandlerTests` (enum mapping both ways, details with and without the exception-details permission, searches always within the person's scope, nothing read when the criteria are invalid, an out-of-scope source refused like an unknown one); `SourceScopeAndFilterTests` (scopes, the source check with and without a lookup, timestamps with and without a time zone); `ListVisibleSourcesHandlerTests` (`/me/sources`: the person's scope, paging); and a pin that the paging message reads the same under any server culture (IS-026).
- **Incidents (Step 6):** `IncidentSearchCriteriaTests` (defaults, every value, an optional last-seen period without a maximum, every problem at once) and `QueryReaderTests` (the shared parameter reader); `IncidentHandlerTests` (searches within the scope, `404` outside it for details, events and history, paging checked first, a review that changes the status and records the history and the audit entry with before/after, each incomplete request, a stale version, a move D-002 doesn't allow, a note that is too long, a failed save, status mapping). The transition table itself is tested exhaustively since Step 2 (`IncidentStatusTransitionsTests`).
- **Summary metrics (Step 7):** `MetricsSummaryTests` (the default end at the next whole minute, a given period and one-sided periods, every problem explained, the scope and the source check, nothing computed when refused, and a contract whose names never claim availability or health).
- **Architecture tests** enforce the dependency rule (ARCHITECTURE §4) at three levels: project files (a forbidden `ProjectReference` fails before any code uses it), compiled assembly references, and type-level dependencies (ArchUnitNET). They also check that Domain and Contracts reference no packages, that concrete classes are sealed, and that no banned package (D-020) is referenced directly or transitively.

**Integration**
- One PostgreSQL container per test assembly. The fixture creates the login role `observability_app` (D-030), applies migrations **once** to a template database as the superuser (the schema owner in tests), and each test class gets a fresh database cloned from it (`CREATE DATABASE … TEMPLATE …`). This is fast and lets test classes run in parallel.
- Every `TestDatabase` offers two connections: `OwnerConnectionString` (DDL, raw SQL that bypasses the domain) and `ApplicationConnectionString` (least privilege, like the API). **Tests read and write through the application role by default**, so a missing grant fails a test; the owner is for setup that the application may not do.
- In place since Step 2 (`IntegrationTests/Persistence`):
  - *Schema:* exactly the model's tables; the idempotent script, run twice on an empty database, builds the same schema as the migrations (columns, constraints, indexes, triggers, functions, grants); migrations roll back to empty and apply again.
  - *Round trips* of every aggregate through EF Core as the application role, comparing every public property (`StateComparison`): value objects, the optional exception part, `jsonb` attributes, `inet`, owned role and scope rows, the private secret hash, later updates and owned-row deletes. `jsonb` text is compared by meaning.
  - *Constraints:* one violating row per check constraint (and a test that fails when a constraint has no case), the unique keys (source names ignoring case, key IDs, `(source, eventId)`, incident key, `(issuer, subject)`), foreign keys (`23503`) and `RESTRICT` (`23001`).
  - *Least privilege:* the grants on every table equal the matrix in ARCHITECTURE §6.3; column grants only allow linking an event to its incident; the application role can't create, alter or drop anything.
  - *Append-only:* `UPDATE`, `DELETE` and `TRUNCATE` on `audit_log` and `incident_status_changes` are refused for the application role (`42501`) and stopped by the trigger for the owner.
  - *Concurrency:* a status change on a stale copy fails with `DbUpdateConcurrencyException` and stores no history row.
  - *Startup:* migrate-on-startup as the owner (and no owner session stays open), failure with only the application role, readiness healthy as the application role, unhealthy with a pending migration or a missing database.
- In place since Step 3 (`IntegrationTests/Identity`, `/Administration`, `/Audit`): users load with their roles and grants; the super-administrator lookup ignores disabled people; **two first sign-ins of the same person at once store one user** (the loser reloads the winner's row); the unit of work turns unique keys into `conflict` and stale writes into `concurrency-conflict`; the source list (order ignoring case, status filter, paging, usable-key count, last use) and details; the credential lookup; the batched last-use writer (one statement, never moves a time backwards); the background flusher (one row per group and minute, a failed write keeps everything for the next run, the hosted service's timer, its warning and its final flush).
- In place since Step 4 (`IntegrationTests/Ingestion`): the bulk insert stores every column exactly as EF Core would (including text that needs replacement characters); an event already stored is skipped and not reported; the same `eventId` from another source is another event; 500 events are written in `eventId` order; **6 concurrent submissions of the same 200 events store each once without a single deadlock**; a deadlock forced with a second transaction is retried and stores each event once.
- In place since Step 5 (`IntegrationTests/Events`):
  - `EventQueriesTests`: the half-open period, newest first with the ID as tie-break, every listed field, each filter alone and combined (values of one filter add up), `Longest` with events without a duration last, paging slices and totals, the count exact up to 10,000 and capped beyond it, the scope on every search and lookup, details with the source's current name, and the source directory (registered sources whatever their status; the sources in a scope by name ignoring case, with paging).
  - `EventSearchPlanTests`: the dev seed script fills a database with 60,000 events; for 12 search shapes (default, severities, category, a busy and a rare endpoint, correlation, one source, `Longest` over 1 and 30 days, a category that never occurs, …), with all sources and with a list of sources, the page is read through an accepted index and never by a sequential scan of `events`, and the count is a bounded `Limit` under an `Aggregate`; one event is read by its primary key; and the seeded rows are what the platform itself would store (fingerprints, normalized endpoints, UUIDv7 IDs). Heavy classes run in the `HeavyDatabaseWork` collection, alone after the parallel ones (IS-025).
- In place since Step 6:
  - `IncidentUpsertTests` (`IntegrationTests/Ingestion`): a new failure opens the incident the domain model would open and links its event; each key (source, environment, fingerprint) has its own incident while line numbers and messages don't matter; **30 random submissions with duplicates, events without an exception, older occurrences and reviews in between leave every incident exactly as the domain model builds it**; after a review only later occurrences count and the status stays; duplicates and plain events never change an incident; **6 concurrent submissions sharing 20 events give exact counts with no deadlock and no retry**.
  - `IncidentQueriesTests` and `IncidentReviewTests` (`IntegrationTests/Incidents`): every list filter and their combinations, both orders, paging, the scope on every query, details with who changed the status last and the next allowed statuses, the history newest first, an incident's events; a review through the real handler stores the incident, the history row and the audit entry together; a second person with the same version gets `concurrency-conflict` and only one change is kept; a stale version stores nothing; a review resets the counter even when ingestion counted an occurrence after the incident was read.
  - `EventSearchPlanTests.TheSeedsIncidents_AreWhatTheDomainModelBuildsFromItsEvents`: the seed script's incidents match the domain model and link every exception event.
- In place since Step 7 (`IntegrationTests/Metrics`, `MetricsQueriesTests`): an empty period (zeros, no endpoints, no percentile); counts over exactly the half-open period; the 95th percentile against `percentile_cont`'s definition for one sample, two samples, ties, an outlier and 1,500 random durations; the top failing endpoints (Error and Critical only, ties in byte order, at most 10, events without an endpoint left out); the scope and the chosen sources; the cache (a result reused for the same period and scope, another scope computed apart, `refresh` replacing the entry) and its key.
- In place since Step 10 (`IntegrationTests/Metrics`): `MetricsQueriesTests` compares 60 random periods, scopes and source choices with counting the events one by one; `HourlyCountTests` compares the hourly counts with the events after submissions with duplicates, concurrent submissions, deletions and the migration of an existing database, and `RetentionCleanupTests` after a cleanup. `EventSearchPlanTests.CombinedFilters_AreCheckedInsideTheIndex` keeps combined filters inside the indexes. Unit: `PercentilePositionTests`.

**Functional**
- `WebApplicationFactory<Program>` with the real middleware pipeline, real authentication handlers and a real database, connected as the application role (`ConnectionStrings:Platform`), like production. Only the token issuer is swapped for a local test issuer (RSA key) that can mint tokens with any `sub`, `acr` or `amr`, or an expired lifetime.
- **Authorization matrix** (`AuthorizationMatrixTests`): every endpoint × {anonymous, newcomer without roles, Operator, Auditor, Administrator and SuperAdministrator each with and without MFA, disabled administrator, a source with a valid API key} is derived from the permission catalog and checked: `401`, `403 forbidden`, `403 mfa-required`, `403 account-disabled`, or the endpoint's own answer. Since Step 4 it includes ingestion: only the source's key is accepted there, and a source's key is refused (`401`) on every people endpoint. Since Step 5 it has 130 cases (13 endpoints × 10 callers), with event search, event details and `GET /me/sources`; since Step 6 180 cases (18 endpoints), with the five incident endpoints; since Step 7 190 cases, with the summary.
- **No unprotected endpoint** (`AccessPolicyTests`): a test enumerates every mapped endpoint and fails if one has no declared policy and isn't on the explicit anonymous allowlist (`/health/*`, `/openapi/*`, `/scalar`), or is missing from the matrix. An endpoint without a policy is refused, and unknown routes still answer `404`/`405`.
- **Tokens and keys:** every kind of rejected token gets the same `401` with a plain `Bearer` challenge and a fixed reason in the security record; every API-key refusal gets the same `401` with an `ApiKey` challenge; a revoked key is refused on the next request.
- **IDOR:** reading or changing records of another source scope returns `404` and never leaks data. Since Step 5: a person limited to one source sees only its events, an event of another source answers exactly like a missing one (`404`), and choosing another source's ID gets the same `400` message as an unknown ID (`EventSearchTests.APersonLimitedToSomeSources_SeesOnlyThose_AndCantTellOtherEventsOrSourcesExist`).
- **Summary metrics (Step 7):** `MetricsSummaryTests` checks the numbers of an echoed period, the default period, reuse until `refresh`, a person limited to some sources getting only their numbers right after someone saw everything, explained refusals (including `refresh=maybe`), and that the answer never mentions availability or health.
- **Incidents (Step 6):** `IncidentTests` checks that repeated failures form one incident with what happened and when, a review with its history, audit entry and later occurrences since the review, the transition table, a concurrency conflict between two people, every invalid request, an auditor reading but not changing, and IDOR (other incidents answer exactly like missing ones; another source's ID is refused).
- **Event search (Step 5):** `EventSearchTests` checks every filter alone and combined, `Longest` and paging, the period echoed in UTC, every invalid value explained under its parameter (including an unescaped `+`), details with the exception for an Operator and without its message and stack trace for an Auditor, that a redacted secret never comes back, and that searches log no EF Core warning (IS-032). `VisibleSourcesTests` checks `GET /me/sources` for every kind of scope.
- **Audit completeness:** every sensitive action in ARCHITECTURE §9.6 produces exactly the expected audit entry.
- **Secret-leak canaries:** since Step 3, created API keys and tokens never appear in any database row (`StoredRecords.RowsContainingAsync` scans every table) or captured log line. Since Step 4, an event carrying nine fake secrets in every free-text field is ingested; the response, every table and every captured log line contain none of them, nor the source's key (`IngestionTests.SecretsAndPersonalData_AreRedactedBeforeStoring_AndNeverEchoedOrLogged`). Since Step 5, search results and event details don't contain a secret that ingestion redacted (`EventSearchTests.ARedactedSecret_NeverComesBack_AndTheRedactionIsCounted`).

**E2E**
- A Testcontainers network runs PostgreSQL (set up by the same init script as Docker Compose, so its roles and grants are tested too), Keycloak (realm imported from `properties/docker/keycloak/`) and the API image **built from the real Dockerfile**, which migrates as the owner and serves as the application role.
- Real OIDC sign-ins (direct grant with the `observability-e2e` client) for test users of each role, once per run and again only when a token has less than a minute left (`E2EEnvironment.AccessTokenAsync`, IS-030). Members of `platform-admins` add a TOTP code computed from the dev realm's known OTP secret (`Support/Totp.cs`, RFC 6238). The API container gets the dev users' roles through `Bootstrap__*` variables, and Keycloak's hostname is its network address, so tokens carry the issuer the API trusts.
- The realm locks a user for a minute after two failed sign-ins within a second: a test that fails a sign-in on purpose uses its own user, once.
- E2E clients send a request again, at most twice, when its connection was reset before any answer (`ConnectionResetRetryHandler`, IS-031): Docker Desktop's port forwarding drops connections when its VM is saturated. Nothing else is retried.
- Scenarios are spec workflows: **A** (report events), **B** (investigate), **C** (review incident), **D** (manage access, including revocation taking effect), **E** (trends to drill-down). In place: A since Step 4; B's event part since Step 5 (`EventInvestigationWorkflowTests`: an operator finds a reported failure with filters and opens it with the exception, an auditor gets it without the exception's message and stack trace, an administrator can't read events); C since Step 6 (`IncidentReviewWorkflowTests`: a repeated failure becomes one incident, an operator reviews it with a note, a stale second change is refused, an auditor reads the history but can't change the status, and a new occurrence counts since the review); E since Step 7 (`SummaryDrillDownWorkflowTests`: the summary of a source leads to the events and the incident behind its leading failing endpoint, with matching numbers).
- Can target an external stack with `E2E_BASE_URL` (plus credential variables) instead of starting containers.

**Smoke**
- A handful of checks, under 30 seconds, safe to run in production: `/health/live` and `/health/ready` are 200; `/api/v1/me` and `/api/v1/events` without a token return 401 with a `Bearer` challenge (since Steps 3 and 5); ingestion without a key returns 401 with an `ApiKey` challenge, and with the smoke source key one event is accepted and then reported as a duplicate (since Step 4; skipped without `SMOKE_INGEST_KEY`); an event reported with a fresh correlation ID is found by search and opens for the smoke user (since Step 5; skipped without `SMOKE_ACCESS_TOKEN`); an unknown route answers with the error contract and security headers.
- Configured with `SMOKE_BASE_URL`, `SMOKE_INGEST_KEY` and `SMOKE_ACCESS_TOKEN` (a token of the smoke user obtained just before the run, never a password: D-052). It uses environment `smoke`, so the data is easy to filter out.

## 3. Coverage policy

**Measured:** unit + integration + functional runs, merged. E2E and smoke run out of process and aren't counted.
**Tools:** `coverlet.MTP` (D-029) produces Cobertura per run, ReportGenerator merges them into HTML and a summary (`artifacts/coverage/report/`), and `properties/scripts/coverage.ps1` enforces the thresholds from `properties/testing/coverage-thresholds.json`. Instrumented: the five `src/` assemblies; EF migrations (`**/Migrations/*.cs`) and source-generator output (`**/*.g.cs`, for example `[LoggerMessage]` code) are excluded.

| Scope | Line | Branch |
|---|---|---|
| Whole product (all `src/` assemblies) | ≥ 85% | ≥ 80% |
| **Critical modules** (below) | **≥ 95%** | **≥ 90%** |

**Critical modules** (namespaces fixed in Step 1 in `coverage-thresholds.json`; code for these modules must live in these namespaces):

| # | Module | Classes (namespaces) |
|---|---|---|
| 1 | `Domain`: status machine, fingerprint, endpoint normalization, value objects | `ObservabilityPlatform.Domain.*` |
| 2 | Ingestion: batch and event validation, sanitization and redaction, idempotent bulk writer, incident upsert | `ObservabilityPlatform.Application.Ingestion.*`, `ObservabilityPlatform.Infrastructure.Ingestion.*` |
| 3 | Incidents: status-change handling, since-review tracking | `ObservabilityPlatform.Application.Incidents.*`, `ObservabilityPlatform.Infrastructure.Incidents.*` |
| 4 | Identity and access: permission catalog, policies, MFA requirement, source scope, user status, API-key generation and verification, source administration, privilege rules | `ObservabilityPlatform.Application.Identity.*`, `ObservabilityPlatform.Application.Administration.Sources.*`, `ObservabilityPlatform.Infrastructure.Identity.*`, `ObservabilityPlatform.Api.Identity.*`, `ObservabilityPlatform.Api.Security.*`, and since Step 5 the shared source-scope classes `Application.Common.SourceScope*`, `Application.Common.SourceFilter*`, `Infrastructure.Persistence.SourceScopeFilter*` |
| 5 | Audit writer, security-event aggregation and its background writer | `ObservabilityPlatform.Application.Audit.*`, `ObservabilityPlatform.Application.Security.*`, `ObservabilityPlatform.Infrastructure.Audit.*` |

A module with no code yet is reported as `n/a` and passes; its gate applies as soon as matching classes exist.

**Exclusions** are allowed only for generated code (EF migrations, source generators). Hand-written code is never excluded to reach a number. `[ExcludeFromCodeCoverage]` requires a justification comment and a mention in the checkpoint notes.

### 3.1 Mutation testing (D-064)

Coverage shows that code ran; mutation testing shows that a test would notice if it were wrong. `powershell -File properties/scripts/mutation.ps1 [-Project Domain|Application]` lets Stryker.NET change the code in small ways (`<` to `<=`, a condition reversed, a statement removed) and runs the unit tests against every change. It fails below a score of **80%** and writes an HTML report to `artifacts/mutation/<project>/reports`.

- It runs weekly in CI and before a checkpoint that changes these projects; the score goes into the checkpoint block.
- It rewrites build output while it runs, so don't build in the same working copy meanwhile. A second one helps: `git worktree add --detach <folder>`.
- Look at survivors in rules and limits first. Some can't be caught because the change makes no difference (`>=` instead of `>` where both sides are equal anyway), and most others are message texts.
- **False survivors:** changes inside static initializers (the detector patterns in `SecretDetectors`, the lists in `AuditQueryValues`) are reported as survivors even when a test covers them. They run once per process, before Stryker switches the change on. Check such a survivor by making the change by hand and running the test, not by adding another test.

## 4. Authentication in tests

| Tier | People | Sources |
|---|---|---|
| Unit | n/a (permission logic tested directly) | key format and hash tested directly |
| Integration | n/a | n/a |
| Functional | Local test issuer (RSA, `TestTokenIssuer`) mints JWTs for `TestPersonas`; their roles come from `Bootstrap:Users` settings, like production | Real API keys created through the admin API |
| E2E | Real Keycloak sign-in; `platform-admins` members add TOTP | Real keys created through the admin API |
| Smoke | Real sign-in of a dedicated smoke user | Dedicated smoke source key |

Test credentials exist only in the test realm and test settings. They are never valid anywhere else and are clearly named (`e2e-operator`, …).

## 5. Running tests

`dotnet test` runs in Microsoft.Testing.Platform mode (`global.json`, D-029): pass the project with `--project`.

```powershell
# Prerequisites: .NET SDK per global.json; Docker Desktop RUNNING for integration, functional, E2E (IS-001)
dotnet build ObservabilityPlatform.slnx
dotnet test --project tests/ObservabilityPlatform.UnitTests
dotnet test --project tests/ObservabilityPlatform.UnitTests --filter "FullyQualifiedName~CorsSettings"   # one class or test
powershell -File properties/scripts/test.ps1 -Tier unit|integration|functional|e2e|smoke|all
powershell -File properties/scripts/coverage.ps1      # unit+integration+functional, merged report + gates
powershell -File properties/scripts/smoke.ps1 -Up     # start Docker Compose, wait for readiness, run smoke tests
```

- **E2E** builds the API image from `properties/docker/Dockerfile` (tag `observability-platform-api:e2e`, kept between runs so Docker's layer cache keeps rebuilds fast), then starts PostgreSQL, the API and Keycloak one after another (IS-004). Set `E2E_API_IMAGE` to reuse a prebuilt image (CI does this), or `E2E_BASE_URL` (+ `E2E_KEYCLOAK_URL`) to test an already running stack.
- **Smoke** tests are skipped unless `SMOKE_BASE_URL` is set; `smoke.ps1` sets it.
- **Test kit** (`tests/ObservabilityPlatform.Testing`): `PostgresServerFixture` (assembly fixture: one container, migrated template database), `DatabaseFixture` (class fixture: a cloned database per test class), `CreateEmptyDatabaseAsync` (for migration tests), `PlatformApiFactory` (the real API in process, environment `Testing`, settings passed with `UseSetting`, `CreateClientFor(persona, mfa)`, captured logs in `Logs`), `TestTokenIssuer` and `TestPersonas` (tokens and the people they belong to), `CapturedLogs` (every log line with its values, for leak checks).

Reports are written to `artifacts/` (git-ignored). Checkpoint blocks in ROADMAP.md record the numbers.

## 6. Flaky tests

A flaky test is a bug. Log it in [infra-issues.md](infra-issues.md) with type `Flaky-test`. Only while that issue is open may the test be quarantined with `[Trait("Quarantine", "IS-xxx")]`. A checkpoint can't be reached with quarantined tests in critical modules.

## 7. Acceptance traceability (Features.md §11)

Each acceptance outcome must be proven by at least one passing test before CP-10. Fill in the test names as steps complete.

| ID | Acceptance outcome (§11) | Step | Proven by (tier: test) | Status |
|---|---|---|---|---|
| AC-01 | An approved application can submit valid events | 4 | Functional: `IngestionTests.AValidSubmission_IsStored_UnderTheKeysSource`, `IngestionTests.ASubmission_HoldsAtMost500Events` · Integration: `EventStoreTests.EveryField_IsStored_AsEfCoreWouldStoreIt` · E2E: `IngestionWorkflowTests.WorkflowA_AnApprovedSourceReportsEvents_AndARetryIsNotStoredTwice` | ✅ |
| AC-02 | A mixed submission accepts valid records and explains rejected ones | 4 | Functional: `IngestionTests.AMixedSubmission_AcceptsTheValidEvents_AndExplainsTheRejectedOnes` · Unit: `EventPayloadReaderTests` (every reason), `IngestEventsHandlerTests.EachEventIsJudgedOnItsOwn_AndOnlyNewEventsAreStored` · E2E: Workflow A | ✅ |
| AC-03 | Repeating an accepted event doesn't create another copy | 4 | Functional: `IngestionTests.ResendingASubmission_StoresNothingTwice` · Integration: `EventStoreTests.ConcurrentSubmissionsOfTheSameEvents_StoreEachOnce_WithoutDeadlocks`, `EventStoreTests.AnEventAlreadyStored_IsSkipped_AndNotReportedAsStored` · E2E: Workflow A | ✅ |
| AC-04 | The source of each accepted event can be identified | 4–5 | Functional: `IngestionTests.AValidSubmission_IsStored_UnderTheKeysSource`, `IngestionTests.ThePayloadCannotChooseItsSource` (stored under the key's source only), `EventSearchTests.AnOperator_SeesASourcesEvents_NewestFirst_WithEveryListedField` and `EventSearchTests.Details_ShowTheWholeEvent_WithTheExceptionsMessageAndStackTrace_ToAnOperator` (`sourceId` and `sourceName` in the list and the details) · Integration: `EventQueriesTests.Find_LoadsTheWholeEvent_WithTheCurrentNameOfItsSource` · E2E: `EventInvestigationWorkflowTests.WorkflowB_AnOperatorFindsAReportedFailure_AndOpensItWithTheException` | ✅ |
| AC-05 | Authorized users find events by time range, severity, endpoint, error category | 5 | Functional: `EventSearchTests.EachFilter_NarrowsTheSearch_ValuesOfOneFilterAddUp_AndDifferentFiltersMustAllMatch`, `EventSearchTests.AnOperatorForAllSources_CanChooseAnySource_ButNotOneThatDoesntExist` · Integration: `EventQueriesTests.EachFilter_KeepsOnlyTheEventsThatMatch_AndSeveralValuesOfOneFilterAddUp`, `EventQueriesTests.TheSearch_CoversTheHalfOpenPeriod_NewestFirst_AndListsEveryField`, `EventSearchPlanTests.EverySearch_ReadsItsPageThroughAnIndex` · E2E: Workflow B (events) · Matrix: only `events.read` holders search | ✅ |
| AC-06 | Newest matching events appear first by default | 5 | Functional: `EventSearchTests.AnOperator_SeesASourcesEvents_NewestFirst_WithEveryListedField` · Integration: `EventQueriesTests.TheSearch_CoversTheHalfOpenPeriod_NewestFirst_AndListsEveryField` (ties broken by ID) · Unit: `EventSearchCriteriaTests.AnEmptySearch_IsTheLast24Hours_NewestFirst_FirstPageOf50` · E2E: Workflow B (events) | ✅ |
| AC-07 | A user can inspect an individual event's details | 5 | Functional: `EventSearchTests.Details_ShowTheWholeEvent_WithTheExceptionsMessageAndStackTrace_ToAnOperator`, `EventSearchTests.AnAuditor_SeesTheEvent_WithoutTheExceptionsMessageAndStackTrace_AndIsToldSo` · Unit: `EventQueryHandlerTests.Details_AreFoundOnlyInsideTheScope_AndShowExceptionDetailsOnlyWithThePermission` · E2E: both `EventInvestigationWorkflowTests` · Smoke: `AReportedEvent_IsFoundBySearch_AndOpens_WhenASmokeUserIsConfigured` | ✅ |
| AC-08 | Invalid search criteria are handled clearly | 5 | Functional: `EventSearchTests.InvalidValues_AreExplained_EachUnderItsParameter_AndNothingIsSearched`, `EventSearchTests.AnUnescapedPlus_IsExplained_AndOtherSearchesAreRefusedWithTheirReason` · Unit: `EventSearchCriteriaTests` (each invalid value, all at once), `EventQueryHandlerTests.InvalidCriteria_AreExplained_WithoutReadingAnything` | ✅ |
| AC-09 | Repeated recognizable exceptions are grouped into an incident | 6 | Functional: `IncidentTests.RepeatedFailures_FormOneIncident_ShowingWhatHappenedAndWhen` · Integration: `IncidentUpsertTests` (all six, including concurrency and the domain comparison) · Unit: `IncidentSignatureTests` (Step 2) · E2E: `IncidentReviewWorkflowTests.WorkflowC_AnOperatorReviewsARepeatedFailure_AndTheHistoryKeepsIt` | ✅ |
| AC-10 | Incident shows first seen, last seen, count, severity, status | 6 | Functional: `IncidentTests.RepeatedFailures_FormOneIncident_ShowingWhatHappenedAndWhen` · Integration: `IncidentQueriesTests.TheList_IsMostRecentlySeenFirst_WithEveryField`, `IncidentQueriesTests.Details_SayWhoChangedTheStatusLast_AndWhereItCanGoNext` · E2E: Workflow C | ✅ |
| AC-11 | An authorized user can change status between Reviewed, Muted, Reopened | 6 | Functional: `IncidentTests.StatusChanges_FollowTheTransitionTable`, `IncidentTests.TwoPeopleWithTheSameVersion_TheSecondGetsAConcurrencyConflict`, `IncidentTests.AnAuditor_ReadsIncidentsAndTheirHistory_ButCantChangeAStatus`, matrix (`incidents.change-status`) · Unit: `IncidentHandlerTests`, `IncidentStatusTransitionsTests` · Integration: `IncidentReviewTests` · E2E: Workflow C | ✅ |
| AC-12 | Status changes appear in the audit history | 6 | Functional: `IncidentTests.AReview_IsKeptInTheHistoryAndTheAudit_AndLaterOccurrencesCountSinceTheReview` · Integration: `IncidentReviewTests.AReview_StoresTheIncidentItsHistoryAndTheAudit_Together` · Unit: `IncidentHandlerTests.AReview_ChangesTheStatus_KeepsTheHistory_AndIsAudited` · E2E: Workflow C (history read by an auditor) | ✅ |
| AC-13 | Summary presents event counts by severity | 7 | Functional: `MetricsSummaryTests.TheSummary_CountsBySeverity_ListsTheFailingEndpoints_AndGivesTheP95_ForTheEchoedPeriod` · Integration: `MetricsQueriesTests.Counts_CoverExactlyTheHalfOpenPeriod`, `MetricsQueriesTests.AnEmptyPeriod_HasZeroCounts_NoEndpoints_AndNoPercentile` · E2E: `SummaryDrillDownWorkflowTests.WorkflowE_TheSummaryLeadsToTheEventsAndTheIncidentBehindIt` | ✅ |
| AC-14 | Summary identifies the leading endpoints by error count | 7 | Integration: `MetricsQueriesTests.TopFailingEndpoints_CountErrorAndCritical_TieBreakByName_AndStopAtTen` · Functional: the summary test above · E2E: Workflow E (the leading endpoint's count matches its events) | ✅ |
| AC-15 | Summary presents p95 request duration | 7 | Integration: `MetricsQueriesTests.ThePercentile_IsPercentileContOverTheDurations`, `MetricsQueriesTests.ThePercentile_MatchesTheDefinition_OnALargeRandomSet` · Functional and E2E: the p95 and sample size of known durations | ✅ |
| AC-16 | The selected time period is clear | 7 | Functional: `MetricsSummaryTests.TheDefaultPeriod_IsThe24HoursEndingAtTheNextWholeMinute`, the echoed period in the summary test, `EventSearchTests.AnExplicitPeriod_IsEchoedInUtc` · Unit: `MetricsSummaryTests.WithoutAPeriod_TheSummaryCoversThe24HoursEndingAtTheNextWholeMinute` · E2E: Workflow E | ✅ |
| AC-17 | Unauthenticated users can't access protected information | 3 | Functional: `AuthorizationMatrixTests.Caller_GetsExactlyTheAccessTheCatalogGives` (anonymous), `TokenValidationTests.RejectedToken_Gets401_WithAPlainBearerChallenge_AndIsRecordedWithAFixedReason`, `AccessPolicyTests.EveryEndpoint_NamesOneKnownPolicy_OrIsAnAllowlistedPublicEndpoint`, `ApiKeyAuthenticationTests.EveryRefusal_GetsTheSame401_AndApiKeyChallenge` · E2E: `SignedInAccessTests.WithoutAToken_TheApiChallengesForOne`, `SignedInAccessTests.ATamperedToken_IsRefused` · Smoke: `AProtectedEndpoint_WithoutCredentials_Returns401WithABearerChallenge` | ✅ |
| AC-18 | Users can't act outside their permissions | 3, 8 | Functional: `AuthorizationMatrixTests.Caller_GetsExactlyTheAccessTheCatalogGives` (every endpoint × caller), `MeTests.DisabledAccount_IsRefused_EvenWithAValidMfaToken` · E2E: `SignedInAccessTests.AnOperator_IsForbiddenFromAdministration`, `SignedInAccessTests.AnAdministratorWithoutASecondFactor_ReadsSources_ButIsAskedForMfaToChangeThem` · Step 8, functional: `UserAdministrationTests.OnlyASuperAdministrator_GrantsAdminRoles_OrChangesAnAdmin`, `UserAdministrationTests.Nobody_ChangesThemselves`, `UserAdministrationTests.TakingAccessAway_WorksOnTheNextRequest_WithTheSameToken`, `UserAdministrationTests.ADisabledPerson_IsRefusedAtOnce_UntilTheyAreEnabled` · Integration: `UserAdministrationTests.TwoDemotionsAtOnce_LeaveOneActiveSuperAdministrator` · E2E: `AccessAdministrationWorkflowTests.WorkflowD_AccessIsGiven_ThenTakenAway_AndFurtherActionsAreDenied` | ✅ |
| AC-19 | Approved sources are identifiable and their access can be revoked | 3 | Functional: `ApiKeyAuthenticationTests.AValidKey_AuthenticatesAsItsSource`, `ApiKeyAuthenticationTests.ARevokedKey_IsRefusedFromTheNextRequestOn`, `SourceAdministrationTests.StatusChanges_FollowTheLifecycle_RevokingEveryKey_AndAreAudited` · E2E: `SignedInAccessTests.AnAdministratorWithASecondFactor_RegistersASource_AndCreatesAKeyThatIsShownOnce` | ✅ |
| AC-20 | Sensitive credentials aren't exposed in event details or audit history | 4, 8 | Step 3 part: `SecurityRecordTests.KeysSecretsAndTokens_AreNeverStoredOrLogged`, `SourceAdministrationTests.CreateKey_ShowsTheKeyOnce_StoresOnlyItsHash_AndAuditsItWithoutTheSecret` · Step 4 part: `IngestionTests.SecretsAndPersonalData_AreRedactedBeforeStoring_AndNeverEchoedOrLogged`, `SecretRedactorTests` (detectors and the property test), `EventPayloadReaderTests.SecretsInEveryTextField_AreRedacted_CountedAndReportedPerField` · Step 8: `AuditTests.NeitherView_EverShowsAKeyASecretOrAToken` · Step 9: `LogHygieneTests` (no payloads, search terms, notes or names in production logs) | ✅ |
| AC-21 | Changes to access and incident status are recorded | 6, 8 | Step 3 part: `SourceAdministrationTests` (every source and key change audited), `MeTests.FirstSignIn_ProvisionsAPersonWithoutRoles_AndAuditsIt`, `MeTests.ConfiguredSuperAdministrator_IsGrantedOnFirstSignIn_WhenNoneIsActive_AndItIsAudited` · Step 6 part: `IncidentTests.AReview_IsKeptInTheHistoryAndTheAudit_AndLaterOccurrencesCountSinceTheReview`, `IncidentReviewTests.AReview_StoresTheIncidentItsHistoryAndTheAudit_Together` · Step 8: `AuditTests.EveryAuditedAction_IsRecordedWhenItHappens_AndFoundInTheAuditLog` (performs all 17 actions), `AuditTests.AnEntry_SaysWhoDidWhat_WithBeforeAndAfter_AndTheRequest`, `AuditTests.TheAuditLog_IsReadOnly_EvenForAnAdministrator` · E2E: Workflow D (read by an auditor) | ✅ |
| AC-22 | A documented data-retention policy exists | 9 | `docs/DATA-RETENTION.md`; `PolicyDocumentTests` (every table has a rule; periods equal the script's), integration `RetentionCleanupTests` (rehearsal, exact periods, legal holds, audit entry) | ✅ |

## 8. Test data: the seed script

`properties/scripts/seed.ps1` fills the **local Compose database** with realistic events for trying searches, the UI and query plans (D-049). It starts the database if needed.

```powershell
powershell -File properties/scripts/seed.ps1                         # 100,000 events over the last 30 days
powershell -File properties/scripts/seed.ps1 -Events 1000000         # about 4 minutes on the main dev PC
powershell -File properties/scripts/seed.ps1 -Days 7 -RandomSeed 0.7 # another, still repeatable, data set
powershell -File properties/scripts/seed.ps1 -Days 3 -SkipDays 27    # days 30 to 27 ago: build a long history in several runs, oldest first
```

- **What it creates:** three sources with fixed IDs (`Seed Orders API` `0193f000-5eed-7000-8000-000000000001`, `Seed Payments API` `…0002`, `Seed Inventory Worker` `…0003`; registered by a fixed seeder ID, no API keys) and events with a daily traffic shape, severities about 80/12/7/1 %, realistic endpoints, HTTP statuses, durations, error categories, exceptions on most failures, correlation IDs and a few redactions. The same `-RandomSeed` gives the same data; each run adds new events.
- **Searching them:** sign in as `e2e-operator` (all sources) and call `GET /api/v1/events`, for example `?sourceId=0193f000-5eed-7000-8000-000000000002&severity=Critical&from=…`. Their exception events are grouped into incidents, as at ingestion.
- **Removing them:** `docker compose -f properties/docker/compose.yaml down -v` resets the whole local database. The rows are ordinary test data and never leave the local volume.
- The integration plan tests run the same SQL file (60,000 events), so a change to it is checked by `TheSeed_StoresWhatThePlatformWouldStore`.

## 9. Performance check

`properties/scripts/performance.ps1` measures a running, seeded Compose stack over HTTP against the targets of [ARCHITECTURE §11](ARCHITECTURE.md#11-initial-non-functional-targets): batches of 500 events, every kind of search, the incident list and the summary. It prints the median, the p95 and the slowest of each and writes `artifacts/performance/results.json`. It isn't part of CI: the numbers depend on the machine, and the seed takes long.

Run it before a release that changes a query, an index or ingestion. Use a stack of its own, so the everyday database stays small:

```powershell
$env:COMPOSE_PROJECT_NAME = 'observability-perf'                       # another stack and volume, same ports: stop the everyday one first
27, 24, 21, 18, 15, 12, 9, 6, 3, 0 | ForEach-Object {                  # 10 million events in time order, 3 to 4 minutes each, 8 GB
    powershell -File properties/scripts/seed.ps1 -Events 1000000 -Days 3 -SkipDays $_ -RandomSeed (0.1 + $_ / 100)
}
powershell -File properties/scripts/performance.ps1 -Batches 200
docker compose -f properties/docker/compose.yaml down -v               # deletes this stack's data
Remove-Item Env:COMPOSE_PROJECT_NAME
```

- **Use realistic amounts.** One million events hid two problems that ten million showed at once (IS-048, IS-049).
- The script asks for all sources. Also try filters combined with `sourceId`: that is what people with limited access send.
- The first request after a restart is much slower than the next ones; the slowest value shows it.
