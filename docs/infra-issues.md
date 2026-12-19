# Bug and Infrastructure Issue Log

Every bug and every infrastructure, environment or tooling problem is logged here, **including ones fixed within minutes**, so the project's health can be monitored from any PC.

## How to log

- **ID:** `IS-NNN`, sequential and never reused.
- **Type:** `Bug` (product defect) · `Infra` (repo, CI, hosting, containers) · `Env` (one PC's local setup) · `Flaky-test` · `Security` · `Tooling`.
- **Severity:** `Critical` (blocks all work or loses or leaks data) · `High` (blocks a step) · `Medium` (workaround exists) · `Low` (cosmetic or informational).
- **Status:** `Open` → `In progress` → `Fixed` (verified) · or `Workaround` / `Won't fix` (with a reason).
- **Where:** the PC name (`$env:COMPUTERNAME`) for `Env` issues, and the step or branch.
- **Workflow:** add a row to the table, then a detail entry (newest at the top of "Details"). When the status changes, update both, and record the fixing commit and how the fix was verified.

## Summary

| ID | Title | Type | Severity | Status | Found (date · step · PC) |
|---|---|---|---|---|---|
| IS-024 | Two new unit tests had wrong expectations: the ProblemDetails writer needs the options services, and System.Text.Json reports the position of the offending byte | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 4 · MEH-D |
| IS-023 | The session ended during an E2E run: the test process kept running with its containers, and its result was lost | Tooling | Low | Fixed (2026-12-19) | 2026-12-19 · Step 4 · MEH-D |
| IS-022 | The in-process test server has no server-side body limit, so a body without `Content-Length` is not stopped on endpoints that use framework binding | Tooling | Low | Workaround (bounded read in ingestion; Kestrel checked in E2E) | 2026-12-19 · Step 4 · MEH-D |
| IS-021 | The `429` message said "Retry after 1 seconds" | Bug | Low | Fixed (2026-12-19, before commit) | 2026-12-19 · Step 4 · MEH-D |
| IS-020 | Another project's mutation-testing run shared the Docker VM: two functional tests timed out (passed on rerun) and an E2E image build ran past 25 minutes | Env | Medium | Workaround | 2026-12-19 · Step 3 · MEH-D |
| IS-019 | A planned "HTTPS metadata in Production" startup check would have stopped the E2E stack and TLS-proxy deployments | Bug | Medium | Fixed (2026-12-19, before commit) | 2026-12-19 · Step 3 · MEH-D |
| IS-018 | Functional tests compared stored audit JSON as text; PostgreSQL `jsonb` normalizes spacing and key order | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 3 · MEH-D |
| IS-017 | A group's root route keeps a trailing slash in its pattern (`/api/v1/admin/sources/`), so the matrix-completeness test and endpoint names in security records didn't match | Bug | Low | Fixed (2026-12-19) | 2026-12-19 · Step 3 · MEH-D |
| IS-016 | Build failed with NU1903: `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.16 brings a vulnerable `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg) | Security | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 3 · MEH-D |
| IS-015 | Docs claimed only a superuser could disable the append-only triggers; the tables' owner can too | Security | Low | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-014 | After migrate-on-startup, the API kept an idle pooled connection as the schema owner | Security | Low | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-013 | One U+0000 or lone surrogate in free text (or a cut through an emoji) would fail the whole database write, e.g. an ingestion batch | Bug | High | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-012 | Constraint test expected `23503` when deleting a referenced source; `ON DELETE RESTRICT` reports `23001` | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-011 | The generated EF Core migration failed the build (analyzers on generated code); `migrations remove` needs a database | Tooling | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-010 | CRLF line endings and BOMs written into the working tree on Windows (Python edits, EF Core generator); CRLF breaks the Compose init script | Tooling | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-009 | Build broke with MSB3277 (EF Core 10.0.15 vs 10.0.16) after a package that pinned EF Core was removed | Tooling | High | Fixed (2026-12-19) | 2026-12-19 · Step 2 · MEH-D |
| IS-008 | `setup-dev.ps1` echoed the development database password to the console | Security | Low | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-007 | Windows reserved host port 5432 (and 5173), so `docker compose up` failed: "access forbidden by its access permissions" | Env | Medium | Workaround (port override in this PC's `.env`) | 2026-12-19 · Step 1 · MEH-D |
| IS-006 | E2E test expected `401` for a wrong password at Keycloak's token endpoint; Keycloak 26.8 answers `400 invalid_grant` | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-005 | `dotnet test` refused to run: xUnit v3 4.x (Microsoft.Testing.Platform v2) no longer supports VSTest mode on the .NET 10 SDK | Tooling | High | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-004 | Docker Desktop has only 2 CPUs and about 2.8 GiB RAM, which is tight for E2E (Keycloak + PostgreSQL + image build) | Env | Low | Open (watch) | 2026-12-19 · Step 1 · MEH-D |
| IS-003 | GitHub CLI (`gh`) not installed | Tooling | Low | Open | 2026-12-19 · Step 0 · MEH-D |
| IS-002 | No git remote configured, so cross-PC continuation is blocked | Infra | Medium | Deferred (user: local for now, GitHub later) | 2026-12-19 · Step 0 · MEH-D |
| IS-001 | Docker engine not running, so container-based tests and Compose can't run | Env | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 0 · MEH-D |

## Details

### IS-024: Wrong expectations in two new unit tests
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 4, PC `MEH-D`
- **Symptom:** `RequestLimitsTests.ADeclaredLengthAboveTheLimit_…` failed with "Unable to resolve service for type `IOptions<ProblemDetailsOptions>`"; `JsonRequestBodyTests.MalformedJson_…` expected position 12 for `"events": tru` and got 15.
- **Root cause:** The test's service collection called `AddProblemDetails()` without `AddOptions()` (the host adds it); System.Text.Json reports the byte where the literal stops matching, not where it starts. The product code was correct.
- **Fix:** The test adds `AddOptions()`; the expectation is 15.
- **Verification:** Unit tier green (1,139).

### IS-023: An E2E run outlived its session
- **Type:** Tooling · **Severity:** Low · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 4, PC `MEH-D`
- **Symptom:** After the session was interrupted during `dotnet test --project tests/ObservabilityPlatform.E2ETests`, the test process and its containers (API, Keycloak, PostgreSQL, Ryuk) kept running, and the result could no longer be read.
- **Root cause:** The test host is a separate process; ending the session didn't stop it.
- **Fix:** Stopped only that run's two processes (by PID), let Ryuk remove its containers, and ran E2E again in the background with its output written to a file. Long runs now always write to a log file. Another project's test processes on the same PC were left alone.
- **Verification:** `docker ps` showed the E2E containers gone; the rerun's log has the result.

### IS-022: No server-side body limit in the in-process test server
- **Type:** Tooling · **Severity:** Low · **Status:** Workaround · **Found:** 2026-12-19, Step 4, PC `MEH-D`
- **Symptom:** A functional test that posted a 64 KiB+ source description through `PostAsJsonAsync` (no `Content-Length`) reached the endpoint instead of getting `413`.
- **Root cause:** `Microsoft.AspNetCore.TestHost` has no `IHttpMaxRequestBodySizeFeature`, so only a declared length is checked there. Kestrel has the feature, and `RequestBodyLimitMiddleware` sets it per request (D-044).
- **Workaround:** The ingestion endpoint counts bytes as it reads, so its limit holds on every host (functional test with an undeclared length). Functional tests of other endpoints declare the length; the E2E tier proves that Kestrel refuses undeclared bodies over both limits (`IngestionWorkflowTests.Kestrel_…`).

### IS-021: "Retry after 1 seconds"
- **Type:** Bug · **Severity:** Low · **Status:** Fixed (2026-12-19, before commit) · **Found:** 2026-12-19, Step 4, PC `MEH-D`
- **Symptom:** The `429` problem's detail would have read "Retry after 1 seconds." for a one-second wait (the default bucket refills every second).
- **Fix:** Singular for 1 second. **Verification:** `RateLimitTests` checks the detail text.

### IS-020: A second project's test run saturated the shared Docker VM
- **Type:** Env · **Severity:** Medium · **Status:** Workaround · **Found:** 2026-12-19, Step 3, PC `MEH-D`
- **Symptom:** During CP-03 verification, `MeTests.Me_DescribesTheSignedInPerson(mfa: True)`, `MeTests.ConfiguredSuperAdministrator_…` and `StartupTests.ApplyMigrationsOnStartup_…` failed after 19–34 s (the status was not `200`); a rerun passed 13/13. The E2E run, which builds the API image through the Docker API, was still building after 25 minutes and was stopped.
- **Root cause:** A Stryker.NET run of another project on the same PC kept starting test processes, each with its own PostgreSQL container, on the Docker VM that has only 2 CPUs and 2.8 GiB (IS-004). Database connections and the image build starved; no product or test defect was found.
- **Workaround:** Build the API image once with the Docker CLI (`docker build -f properties/docker/Dockerfile -t observability-platform-api:e2e -t observability-platform-api:dev .`), run E2E with `E2E_API_IMAGE=observability-platform-api:e2e`, and rerun a tier that failed only by timeout once the VM is free. Don't stop the other project's processes or containers.
- **Fix (optional):** Give Docker more resources (`%UserProfile%\.wslconfig`: `memory=6GB`, `processors=4`, then `wsl --shutdown`), or avoid running two projects' container test suites at once.

### IS-019: An HTTPS-only metadata check would have broken real deployments
- **Type:** Bug · **Severity:** Medium · **Status:** Fixed (2026-12-19, before the first Step 3 commit) · **Found:** 2026-12-19, Step 3, PC `MEH-D`
- **Symptom:** A first draft of `AuthenticationSettingsValidator` refused `RequireHttpsMetadata = false` whenever the environment was `Production`.
- **Root cause:** The E2E stack runs the production image against plain-HTTP Keycloak on a Docker network, and a production API behind a TLS-terminating proxy may legitimately read the metadata over an internal HTTP address (`MetadataAddress`).
- **Fix:** Removed the environment check. HTTPS stays the default (`RequireHttpsMetadata = true`, and then the authority and metadata address must be `https`); turning it off is an explicit setting, documented in OPERATIONS "Authentication" and D-041.
- **Verification:** `AuthenticationSettingsTests` (unit) and the E2E tier (production image + Keycloak over HTTP).

### IS-018: Stored audit JSON compared as text
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 3, PC `MEH-D`
- **Symptom:** Three functional tests failed: expected `{"status":"Active"}`, read back `{"status": "Active"}` with keys reordered.
- **Root cause:** `audit_log.before`/`after` are `jsonb`, which stores a parsed form; PostgreSQL prints it with its own spacing and key order.
- **Fix:** Tests parse the stored JSON (`StoredRecords.Json`) and compare properties. The product behavior was correct.
- **Verification:** Functional tier green.

### IS-017: Group root routes keep a trailing slash
- **Type:** Bug · **Severity:** Low · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 3, PC `MEH-D`
- **Symptom:** The "every endpoint is in the authorization matrix" test reported `/api/v1/admin/sources/` as missing, and security records named the endpoint with a trailing slash.
- **Root cause:** `MapGroup("/admin/sources").MapGet(string.Empty, …)` produces the route pattern text `/api/v1/admin/sources/`; ASP.NET Core still matches the path without the slash.
- **Fix:** `PlatformAuthorizationResultHandler.DescribeEndpoint` and the matrix test trim the trailing slash (`/` alone becomes `(no route)`).
- **Verification:** `AccessPolicyTests`, `AccessDecisionTests.Endpoints_AreDescribedByMethodAndRouteTemplate`.

### IS-016: Vulnerable transitive `Microsoft.Bcl.Cryptography` from the JwtBearer package
- **Type:** Security · **Severity:** Medium · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 3, PC `MEH-D`
- **Symptom:** `dotnet build` failed with `NU1903` (warnings are errors) right after adding `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.16.
- **Root cause:** JwtBearer 10.0.16 → `Microsoft.IdentityModel.*` 8.19.2 → `Microsoft.Bcl.Cryptography` 10.0.2, which has advisory GHSA-jhxf-6qff-p2jg.
- **Fix:** `Microsoft.Bcl.Cryptography` 10.0.16 is pinned centrally (`properties/build/Directory.Packages.props`) and referenced directly by the Api project, with comments naming this issue. Remove the pin once JwtBearer brings a fixed version by itself (check with `dotnet list package --vulnerable --include-transitive`).
- **Verification:** Clean build with NuGet auditing on; all tiers green.

### IS-015: Docs overstated who can bypass the append-only triggers
- **Type:** Security (documentation) · **Severity:** Low (no code change needed: production already keeps the owner's credentials out of the API, D-030) · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`, in the final review of the docs
- **Symptom:** ARCHITECTURE §6.4 and OPERATIONS §1.1 said that only a superuser could disable the triggers on `audit_log` and `incident_status_changes`.
- **Root cause:** In PostgreSQL the owner of a table may disable or drop its own triggers (`ALTER TABLE … DISABLE TRIGGER`, `DROP TRIGGER`); only internal triggers need a superuser. Checked on the Compose database as `observability`, which is not a superuser, inside a transaction that was rolled back.
- **Fix:** Both documents now state the limit and the actual protection: no owner credentials in the running application in production (D-030), review of every migration touching these tables, and DDL logging as an option for operators.

### IS-014: The API kept an idle owner connection after migrate-on-startup
- **Type:** Security · **Severity:** Low (development and Compose only; production applies the script) · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`
- **Symptom:** On the Compose stack, `pg_stat_activity` showed a session of `observability` (the schema owner) next to `observability_app` long after startup.
- **Root cause:** The migration context used a pooled connection, so the owner's physical connection stayed open in Npgsql's pool (up to 5 minutes idle by default).
- **Fix:** `ApplyDatabaseMigrationsIfEnabledAsync` turns pooling off for the migrations connection (D-030).
- **Verification:** `DatabaseStartupTests.ApplyMigrationsOnStartup_EmptyDatabase_AppliesEveryMigrationAsTheOwner` waits until no owner session is left; it fails when pooling is switched back on (checked). On Compose, only `observability_app` stays connected.

### IS-013: Text PostgreSQL can't store would fail whole writes
- **Type:** Bug · **Severity:** High (one character in one event would have failed a whole ingestion batch) · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`, by design review before ingestion existed
- **Symptom (would have been):** A batch with `"message": "a\u0000b"` (valid JSON) fails with SQLSTATE `22021`/`22P05`; a display name, title or type name cut in the middle of an emoji leaves a lone surrogate, which Npgsql refuses to encode.
- **Root cause:** PostgreSQL can't store U+0000 in `text` or `jsonb`, and Npgsql's UTF-8 encoder rejects invalid UTF-16. The domain checked lengths but not storability, and cut strings with `[..n]`.
- **Fix:** D-033. `TextRules.ToStorable` replaces U+0000 and lone surrogates with U+FFFD in every free-text entry point; `TextRules.Cut` and `Truncate` never split a surrogate pair; identifiers keep strict validation.
- **Verification:** `StorableTextTests` (every entry point), `TextRulesTests` property tests (seeds 5101 and 5102, strict UTF-8 encoding of every output) and the integration round trip `Event_WithNulAndLoneSurrogates_IsStoredWithReplacementCharacters` against PostgreSQL.
- **Follow-up (Step 4):** JSON with an invalid `\uD800` escape fails deserialization; ingestion must answer it with a clean `400`, not a `500`.

### IS-012: Constraint test expected the wrong SQLSTATE for `RESTRICT`
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`
- **Root cause:** Deleting a row that an `ON DELETE RESTRICT` foreign key references raises `23001 restrict_violation`; `23503` is for a missing referenced row (and `NO ACTION`).
- **Fix:** The test expects `23001`; ARCHITECTURE §6.2 lists the SQLSTATEs that later steps map.

### IS-011: Generated migration failed the build; `migrations remove` needs a database
- **Type:** Tooling · **Severity:** Medium · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`
- **Symptom:** After `dotnet ef migrations add`, the build failed with CA1861, CA1825 and IDE0005 in the migration file (warnings are errors). `dotnet ef migrations remove` then failed with "Failed to connect to 127.0.0.1:5432".
- **Root cause:** Analyzers treat the generated migration as hand-written code. `migrations remove` checks the database to see whether the migration was applied.
- **Fix:** `.editorconfig` marks `Persistence/Migrations/*.cs` as `generated_code = true` (also excluded from coverage). To drop an unapplied migration, delete its files and restore the model snapshot (CONVENTIONS §8.1).

### IS-010: CRLF line endings and BOMs in the working tree
- **Type:** Tooling · **Severity:** Medium (a CRLF init script breaks the Compose database on first start) · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`, before anything ran with the files
- **Symptom:** `git` warned "CRLF will be replaced by LF" for 36 changed files; `file` reported CRLF in `properties/docker/postgres/init/01-create-databases.sh`; the three migration files started with a UTF-8 BOM.
- **Root cause:** Python's text mode on Windows writes `\r\n`, and EF Core's migration generator writes CRLF and a BOM. `.gitattributes` (`eol=lf`) would fix the committed content, but Compose bind-mounts the working-tree file into Linux, where `sh` fails on `\r`.
- **Fix:** All changed files normalized to LF and the BOMs removed; scripted edits now write bytes. CONVENTIONS §8 and §8.1 describe the check. The E2E tier now runs the same init script, so a broken one fails there too.

### IS-009: MSB3277 EF Core version conflict after removing a package
- **Type:** Tooling · **Severity:** High (the solution didn't build) · **Status:** Fixed (2026-12-19, tag `cp-02`) · **Found:** 2026-12-19, Step 2, PC `MEH-D`
- **Symptom:** `MSB3277: Found conflicts between different versions of "Microsoft.EntityFrameworkCore" (10.0.15 vs 10.0.16)` in the Api and Testing projects.
- **Root cause:** Step 2 replaced `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` with its own readiness check. That package had lifted EF Core to 10.0.16 for every consumer. Afterwards only `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets="all"`, so invisible downstream) lifted it inside Infrastructure, while consumers resolved Npgsql's minimum, 10.0.15.
- **Fix:** Infrastructure references `Microsoft.EntityFrameworkCore.Relational` directly (central version 10.0.16), which pins the patch level for every consumer.
- **Verification:** `dotnet build ObservabilityPlatform.slnx`: 0 warnings, 0 errors.

### IS-008: `setup-dev.ps1` echoed the development database password
- **Type:** Security · **Severity:** Low (a random, development-only password on a local console; never committed, CI doesn't run this script) · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 1, PC `MEH-D`
- **Symptom:** Step 4/4 printed `>> dotnet user-secrets set ConnectionStrings:Platform Host=…;Password=<the real value> …`.
- **Root cause:** `Invoke-Native` (`properties/scripts/common.ps1`) echoes every command line before running it, including arguments that carry secrets.
- **Fix:** `Invoke-Native` takes `-Secrets` and masks those values as `***` in the echo and in its error message. `setup-dev.ps1` passes the database password. Rule for new scripts: pass every secret argument through `-Secrets`.
- **Verification:** re-ran `setup-dev.ps1` and compared its output with `.env`: the password no longer appears, and `Password=***` does.
- **Fixing commit:** `6bca58f` (Step 1 scaffold on `step/01-scaffold`, merged at `cp-01`).

### IS-007: Windows reserved host ports needed by the Compose stack
- **Type:** Env · **Severity:** Medium (blocked `docker compose up` until worked around) · **Status:** Workaround · **Found:** 2026-12-19, Step 1, PC `MEH-D`
- **Symptom:** `docker compose up` → `ports are not available: exposing port TCP 127.0.0.1:5432 … bind: An attempt was made to access a socket in a way forbidden by its access permissions`. Nothing was listening on 5432.
- **Root cause:** On this PC the TCP **dynamic port range is 1024–15000** (`netsh int ipv4 show dynamicport tcp`); the Windows default is 49152–65535. WinNAT/Hyper-V (used by Docker Desktop and WSL) reserves blocks of ports inside the dynamic range, and these reservations can move after a reboot. At the time: 5171–5270 (includes **5173**, the usual Vite port), 5357–6057 (includes **5432**) and 50000–50059 (`netsh interface ipv4 show excludedportrange protocol=tcp`). 8080, 8081 and 5080 were free but are inside the range, so a later reboot could block them too.
- **Workaround (in place):** this PC's git-ignored `properties/docker/.env` sets `POSTGRES_PORT=15432` (above 15000, so it can't be reserved here), and `setup-dev.ps1` was re-run so the API's user-secret uses the same port. The defaults stay 5432/8080/8081, because they work on standard setups and 8080/8081 are part of the front-end contract (`hand-off.md` §5, §11).
- **Tooling (commit `6bca58f`):** `setup-dev.ps1` (warning) and `smoke.ps1 -Up` (stop) now detect a reserved host port (`Get-ReservedHostPorts` in `common.ps1` tells "reserved" apart from "in use") and say how to fix it.
- **Front-end impact:** on this PC, port 5173 can't be used by a dev server until the range is fixed; port 3000 is also registered in Keycloak and CORS.
- **Permanent fix (the user's call, needs an administrator):** restore the default dynamic range with `netsh int ipv4 set dynamic tcp start=49152 num=16384` and `netsh int ipv6 set dynamic tcp start=49152 num=16384`, then reboot (Recommended · Cleanest). Or keep per-PC port overrides in `.env` (Fastest).

### IS-006: E2E test expected the wrong status for a refused password grant
- **Type:** Bug (in a test, not in the product) · **Severity:** Low · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 1, PC `MEH-D`
- **Symptom:** `KeycloakRealmTests.UnknownUser_IsRefused` failed: `response.StatusCode should be Unauthorized but was BadRequest`. The other 9 E2E tests passed.
- **Root cause:** The test assumed the `401` that older Keycloak versions returned for invalid user credentials. Keycloak 26.8 returns `400` with `error = invalid_grant`, as RFC 6749 §5.2 prescribes. The test, not the realm, was wrong.
- **Fix:** The test now expects `400` and `invalid_grant`, with a comment citing RFC 6749 §5.2. Lesson for Step 3: assert the OAuth error code first; treat the HTTP status of identity-provider errors as version-specific.
- **Verification:** full E2E tier 10/10 green (image built from the Dockerfile, PostgreSQL, Keycloak 26.8).
- **Fixing commit:** `6bca58f` (Step 1 scaffold on `step/01-scaffold`, merged at `cp-01`).

### IS-005: `dotnet test` refused to run under the VSTest runner
- **Type:** Tooling · **Severity:** High (blocked every test tier) · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 1, PC `MEH-D`
- **Symptom:** `dotnet test tests/ObservabilityPlatform.UnitTests` → `error : Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later` (from `Microsoft.Testing.Platform.MSBuild` 2.5.3).
- **Root cause:** `xunit.v3` 4.x builds every test project as a Microsoft.Testing.Platform (MTP v2) application (`IsTestingPlatformApplication=true`). On the .NET 10 SDK, MTP v2 refuses the legacy VSTest integration of `dotnet test`, which the original plan (`Microsoft.NET.Test.Sdk` + `xunit.runner.visualstudio` + `coverlet.collector`) relied on.
- **Fix:** Opted into the MTP mode of `dotnet test` in `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`) and replaced the three VSTest packages with `coverlet.MTP` 10.1.1 (MIT, same coverlet family). Decision D-029. Consequences: run tests with `dotnet test --project <path>` (a bare path argument no longer works); filters still accept `--filter "FullyQualifiedName~X"`; coverage options are passed by `properties/scripts/coverage.ps1` (no `.runsettings`).
- **Verification:** unit tier 183/183, integration 5/5 and functional 22/22 green with `dotnet test --project …`; coverage collected with `--coverlet`.
- **Fixing commit:** `6bca58f` (Step 1 scaffold on `step/01-scaffold`, merged at `cp-01`).

### IS-004: Docker Desktop resources are tight for E2E
- **Type:** Env · **Severity:** Low · **Status:** Open (watch) · **Found:** 2026-12-19, Step 1, PC `MEH-D`
- **Symptom:** `docker info` reports `CPUs=2` and `Mem≈2.84 GiB`. With the WSL2 backend, these limits come from the WSL VM.
- **Impact:** Not a failure yet. E2E runs that build the API image while Keycloak and PostgreSQL are running may be slow or run out of memory.
- **Mitigation:** E2E tests start containers in sequence and use generous startup timeouts. If memory errors (exit code 137) or timeouts appear, raise the limit in `%UserProfile%\.wslconfig` (`[wsl2]`, `memory=4GB`), run `wsl --shutdown`, and restart Docker Desktop. Record any occurrence here.

### IS-003: GitHub CLI (`gh`) not installed
- **Type:** Tooling · **Severity:** Low · **Status:** Open · **Found:** 2026-12-19, Step 0, PC `MEH-D`
- **Symptom:** `gh --version` → command not found.
- **Impact:** The agent can't create a remote repository or open pull requests from the CLI. Git itself works.
- **Workaround:** The user creates the remote repository in the web UI and provides its URL (see IS-002).
- **Fix (optional):** Install the GitHub CLI and run `gh auth login`. This only matters if the remote is on GitHub and PR automation is wanted.

### IS-002: No git remote configured, so cross-PC continuation is blocked
- **Type:** Infra · **Severity:** Medium (was High) · **Status:** Deferred by user decision · **Found:** 2026-12-19, Step 0, PC `MEH-D`
- **Update 2026-12-19:** The user decided to keep the repository local for now and push it to GitHub later (D-028). Checkpoints are merged and tagged locally until then. When the remote is added: push `main`, all `step/*` branches and all `cp-*` tags, then confirm the first GitHub Actions run is green (the CI workflow from Step 1 hasn't run yet).
- **Symptom:** The repository was initialized locally (`git init -b main`) and has no `origin`.
- **Impact:** Another PC can't pull the project or its docs, so D-003 ("push at checkpoints") can't be carried out yet.
- **Fix:** The user creates an **empty private** repository (GitHub, GitLab or Azure DevOps) and provides its URL. Then run `git remote add origin <url>`, `git push -u origin main`, and `git push origin --tags`.
- **Verification:** `git ls-remote origin` lists `main`, and a fresh clone on another PC shows the docs.

### IS-001: Docker engine not running, so container-based tests and Compose can't run
- **Type:** Env · **Severity:** Medium · **Status:** Fixed (2026-12-19) · **Found:** 2026-12-19, Step 0, PC `MEH-D`
- **Resolution:** The user started Docker Desktop. Verified with `docker version`: server and client 29.10.1, `OperatingSystem=Docker Desktop`. If it happens again on any PC, start Docker Desktop before running integration, functional or E2E tests.
- **Symptom:** `docker version` → `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine`. Docker Desktop is installed per user (`%LOCALAPPDATA%\Programs\DockerDesktop`), but its WSL distro `docker-desktop` is **Stopped**. The CLI context is `desktop-linux`.
- **Impact:** Integration, functional and E2E tests (Testcontainers) and `docker compose up` fail on this PC. **This blocks Step 1's exit criteria.**
- **Workaround:** Start Docker Desktop before running those test tiers. `docker info` must succeed.
- **Fix:** Start Docker Desktop, and optionally enable "Start Docker Desktop when you sign in". Re-check with `docker info` at the start of Step 1.
