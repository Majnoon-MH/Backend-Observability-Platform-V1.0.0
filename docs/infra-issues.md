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
| IS-051 | A plan test for combined filters passed or failed by chance | Flaky-test | Medium | Fixed (2026-12-22) | 2026-12-22 · Step 10 · MEH-D |
| IS-050 | A measuring script's own delay (Windows tries `localhost` over IPv6 first) looked like 2 s of API time | Env | Low | Fixed (2026-12-22) | 2026-12-22 · Step 10 · MEH-D |
| IS-049 | Some filter combinations in the event search took up to 30 s (`504`) at 10M events | Bug (performance) | High | Fixed (2026-12-22, before release; D-068) | 2026-12-22 · Step 10 · MEH-D |
| IS-048 | The 30-day summary ended with `504` at 10M events | Bug (performance) | High | Fixed (2026-12-22, before release; D-067) | 2026-12-22 · Step 10 · MEH-D |
| IS-047 | A route check in the production rehearsal passed `--noproxy *` unquoted: the shell expanded it to file names, and the check hung | Env | Low | Fixed (2026-12-22) | 2026-12-22 · Step 10 · MEH-D |
| IS-046 | The production proxy started without any route: a comment in its configuration contained a template expression, which Traefik evaluates too | Bug | High | Fixed (2026-12-22, before release; found by the rehearsal) | 2026-12-22 · Step 10 · MEH-D |
| IS-045 | The production proxy couldn't start ("Address already in use"): Keycloak, started first as documented, had been given its fixed address | Bug | High | Fixed (2026-12-22, before release; found by the rehearsal) | 2026-12-22 · Step 10 · MEH-D |
| IS-044 | A failed build went unnoticed because its output was piped into `tail`, so the unit tests that followed ran on the previous binaries and passed | Env | Low | Fixed (2026-12-22) | 2026-12-22 · Step 9 · MEH-D |
| IS-043 | A new retention test expected the database owner to be called `observability`; in the test container it is `postgres` | Bug (test) | Low | Fixed (2026-12-22, before commit) | 2026-12-22 · Step 9 · MEH-D |
| IS-042 | A PC restart stopped a mutation run and an integration run; the integration run left its PostgreSQL container behind | Env | Low | Fixed (2026-12-22) | 2026-12-22 · Step 9 · MEH-D |
| IS-041 | After the NuGet cache moved to D:, `reportgenerator` failed ("Run dotnet tool restore…") although `dotnet tool restore` succeeded, so `coverage.ps1` stopped before the gates | Env | Medium | Fixed (2026-12-22) | 2026-12-22 · Step 8 · MEH-D |
| IS-040 | Three new Step 8 tests had wrong expectations (someone with two roles missing from a role filter, the outcome of a failed authentication, the parameter that a too-long period is reported under) | Bug (test) | Low | Fixed (2026-12-22, before commit) | 2026-12-22 · Step 8 · MEH-D |
| IS-039 | `GET /admin/users` always failed: its ordering couldn't be translated to SQL | Bug | High | Fixed (2026-12-22, before release; found by the first integration run) | 2026-12-22 · Step 8 · MEH-D |
| IS-038 | Docker Desktop didn't start after its disk image moved: "device /dev/sdd is not usable: device or resource busy" | Env | Medium | Fixed (2026-12-22: `wsl --shutdown`, then start Docker Desktop) | 2026-12-22 · Step 8 · MEH-D |
| IS-037 | Drive C: of MEH-D filled up: Docker Desktop's engine stopped answering and no command could run | Env | High | Fixed (2026-12-22: Docker's disk, NuGet caches and scratch files moved to D:) | 2026-12-20 · Step 8 · MEH-D |
| IS-036 | A plan test expected the summary's percentile to use the duration index on the 60,000-event seed; there the planner rightly reads the small table | Bug (test) | Low | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 7 · MEH-D |
| IS-035 | The summary's 95th percentile took 6–8.6 s over 30 days at 1M events (whole-table scan, sort spilled to disk) | Bug (performance) | Medium | Fixed (2026-12-20, before commit); cold times solved in Step 10, IS-048 | 2026-12-20 · Step 7 · MEH-D |
| IS-034 | Five new Step 6 tests had wrong expectations (a test model counted a re-sent event twice, a dictionary compared in order, list order and review timing assumed wrongly, a changed stored event) | Bug (test) | Low | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 6 · MEH-D |
| IS-033 | EF Core logged handled conflicts (a duplicate source name, two first sign-ins at once) as two errors each | Bug | Low | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 5 · MEH-D |
| IS-032 | EF Core logged a warning for every new event-search shape, and one per start for loading a person | Bug | Low | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 5 · MEH-D |
| IS-031 | An E2E request was reset, and integration tests timed out opening connections, while another project's database used most of the Docker VM | Env | Medium | Workaround (60 s connection timeout in tests; E2E retries a request reset before any answer) | 2026-12-20 · Step 5 · MEH-D |
| IS-030 | E2E reused each user's token for the whole run, but tokens expire after 5 minutes and slow runs take longer | Flaky-test | Medium | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 5 · MEH-D |
| IS-029 | hand-off §6 showed response timestamps ending in `Z`; the API writes UTC as `+00:00` | Bug (docs) | Low | Fixed (2026-12-20) | 2026-12-20 · Step 5 · MEH-D |
| IS-028 | After a PC restart Docker Desktop wasn't running, and the integration run that was in progress was lost | Env | Low | Workaround (start Docker Desktop after a restart) | 2026-12-20 · Step 5 · MEH-D |
| IS-027 | A plan test expected the endpoint index for a busy endpoint; PostgreSQL rightly preferred the time index | Bug (test) | Low | Fixed (2026-12-19, before commit) | 2026-12-19 · Step 5 · MEH-D |
| IS-026 | The paging-depth message followed the server's culture (`10'000` on MEH-D) | Bug | Low | Fixed (2026-12-20, before commit) | 2026-12-20 · Step 5 · MEH-D |
| IS-025 | Integration tests timed out connecting to PostgreSQL while the 60,000-event seed ran next to them | Flaky-test | Medium | Fixed (2026-12-20, before commit) | 2026-12-19 · Step 5 · MEH-D |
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
| IS-007 | Windows reserved host port 5432 (and 5173; after a restart also 8080 and 8081), so `docker compose up` failed: "access forbidden by its access permissions" | Env | Medium | Workaround (port overrides in this PC's `.env`) | 2026-12-19 · Step 1 · MEH-D |
| IS-006 | E2E test expected `401` for a wrong password at Keycloak's token endpoint; Keycloak 26.8 answers `400 invalid_grant` | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-005 | `dotnet test` refused to run: xUnit v3 4.x (Microsoft.Testing.Platform v2) no longer supports VSTest mode on the .NET 10 SDK | Tooling | High | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-004 | Docker Desktop has only 2 CPUs and about 2.8 GiB RAM, which is tight for E2E (Keycloak + PostgreSQL + image build) | Env | Low | Open (watch) | 2026-12-19 · Step 1 · MEH-D |
| IS-003 | GitHub CLI (`gh`) not installed | Tooling | Low | Open | 2026-12-19 · Step 0 · MEH-D |
| IS-002 | No git remote configured, so cross-PC continuation is blocked | Infra | Medium | Deferred (user: local for now, GitHub later) | 2026-12-19 · Step 0 · MEH-D |
| IS-001 | Docker engine not running, so container-based tests and Compose can't run | Env | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 0 · MEH-D |

## Details

### IS-051: A plan test that passed or failed by chance
- **Type:** Flaky-test · **Severity:** Medium · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 10, PC `MEH-D`
- **Symptom:** `EventSearchPlanTests.CombinedFilters_AreCheckedInsideTheIndex` passed once and then failed, alone and in the full run: PostgreSQL chose a bitmap scan instead of an index-only scan.
- **Root cause:** Testcontainers starts PostgreSQL with `synchronous_commit=off`. A `VACUUM` right after the seed then can't yet see the seed's commit as final and leaves pages without the "all visible" mark (627 of 2,385). Index-only scans looked more expensive, the two plans cost almost the same (3,059 and 3,107), and the sampled statistics decided. A server with normal settings marks every page, so production isn't affected.
- **Fix:** `SeedScript` commits with `synchronous_commit = on`.
- **Verification:** all 2,385 pages marked in three runs, and the test passed each time.

### IS-050: Two seconds that weren't the API's
- **Type:** Env · **Severity:** Low · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 10, PC `MEH-D`
- **Symptom:** Every request of a measuring script took at least 2.0 s, whatever it asked for.
- **Root cause:** On Windows, Python and other clients try the IPv6 address of `localhost` first and wait two seconds before using IPv4.
- **Fix:** Measure through `127.0.0.1`; `performance.ps1` does.

### IS-049: Combined filters read events that don't match
- **Type:** Bug (performance) · **Severity:** High · **Status:** Fixed (2026-12-22, before release) · **Found:** 2026-12-22, Step 10, performance check with 10,000,000 events
- **Symptom:** Category and source took 2.3 s (p95 8 s). An endpoint with a source that never uses it, and "longest first" for a category of fast requests, took more than 30 s and ended with `504`. At 1,000,000 events (Step 5) none of this was visible.
- **Root cause:** An index had only its own filter; the second one was checked by reading each candidate event. People with limited source access always have a second filter.
- **Fix:** D-068: the indexes hold every filter and sort key, and a page is found by its IDs first.
- **Verification:** 21 combinations measured again (ARCHITECTURE §6.1); `EventSearchPlanTests.CombinedFilters_AreCheckedInsideTheIndex`.

### IS-048: The summary timed out at 10M events
- **Type:** Bug (performance) · **Severity:** High · **Status:** Fixed (2026-12-22, before release) · **Found:** 2026-12-22, Step 10, performance check with 10,000,000 events
- **Symptom:** `GET /metrics/summary` over 30 days answered `504`; its three queries together needed 83 s.
- **Root cause:** Counting reads every event, and most of them came from the disk.
- **Fix:** D-067: hourly counts, kept exact by triggers.
- **Verification:** 56 ms warm and 0.7 s cold; equal to plain counting on all 10,000,000 events and in `MetricsQueriesTests.AnyPeriodScopeAndSources_GiveExactlyWhatCountingTheEventsGives`; `HourlyCountTests`.

### IS-047: An unquoted star stopped a check
- **Type:** Env · **Severity:** Low · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 10, PC `MEH-D`
- **Symptom:** A shell check of the rehearsal's routes ran into its time limit; `curl` tried to download addresses named after local files.
- **Root cause:** `curl $OPTIONS` with `--noproxy *` inside an unquoted variable: the shell replaces `*` with the names in the folder.
- **Fix:** The check quotes it (`--noproxy '*'`). No project file was affected.

### IS-046: The production proxy loaded no routes
- **Type:** Bug · **Severity:** High · **Status:** Fixed (2026-12-22, before release) · **Found:** 2026-12-22, Step 10, production rehearsal
- **Symptom:** Traefik ran, but every request got `404`; its log said `template: /etc/traefik/dynamic.yaml:1: unexpected <.> in operand`.
- **Root cause:** Traefik runs its configuration file through Go templates before reading the YAML, comments included. The first comment showed the template syntax as an example.
- **Fix:** Reworded the comment. `ProductionStackTests.TheProxyRoutes_HaveNoTemplateExpressionInAComment` keeps it so, and OPERATIONS §6.4 says to look for `ERR` lines.
- **Verification:** The rehearsal's routes, smoke tests and sign-in work.

### IS-045: The proxy's fixed address was taken
- **Type:** Bug · **Severity:** High · **Status:** Fixed (2026-12-22, before release) · **Found:** 2026-12-22, Step 10, production rehearsal
- **Symptom:** `docker compose up -d` failed with `failed to set up container networking: Address already in use`.
- **Root cause:** The API and Keycloak trust forwarded addresses only from `172.30.90.2`, the proxy's fixed address. Docker gives automatic addresses from the start of the same range, so Keycloak, started first, got it. That would also have made Keycloak a trusted proxy.
- **Fix:** Automatic addresses come from the upper half of the network (`ip_range`). A unit test checks both.
- **Verification:** Starting in the documented order works; the containers got `.129` and `.130`, the proxy `.2`.

### IS-044: A piped build hid its failure
- **Type:** Env · **Severity:** Low · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 9, PC `MEH-D`
- **Symptom:** `dotnet build … | tail && dotnet test --no-build` reported 1,352 passing tests right after a compile error; the new tests were missing from the count.
- **Root cause:** In a shell, a pipeline has the exit code of its last command, here `tail`.
- **Fix:** `set -o pipefail` before such commands. The project's own scripts aren't affected: `Invoke-Native` checks every exit code.
- **Prevention:** Compare the number of tests with the expected one before trusting a result.

### IS-043: Wrong owner name in a retention test
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-22, before commit) · **Found:** 2026-12-22, Step 9
- **Symptom:** `RetentionCleanupTests.Committed_ItRemovesExactlyWhatIsPastItsPeriod_AndRecordsItself` expected "run as database role observability" in the audit note and got "postgres".
- **Root cause:** The test container's owner is its superuser `postgres`; only Compose and production name the owner `observability`.
- **Fix:** The test reads the name from the owner's connection string.
- **Verification:** All 6 retention tests pass.

### IS-042: Test runs lost in a PC restart
- **Type:** Env · **Severity:** Low · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 9, PC `MEH-D`
- **Symptom:** After the restart a stopped PostgreSQL container with a random name was left, the Application mutation run had no result, and the work of Step 9 was still uncommitted.
- **Root cause:** Testcontainers' cleanup container (Ryuk) stops together with Docker, so it couldn't remove the database container.
- **Fix:** The container was removed with its volume, after its labels (`org.testcontainers`) and creation time showed that it came from the interrupted run. No file was damaged (checked for zero bytes, BOM and line endings), and both runs were repeated.
- **Prevention:** Commit work in progress on the step branch before long runs. To find such leftovers: `docker ps -a --filter label=org.testcontainers=true`. Other projects on this PC use Testcontainers too, so check the creation time first.

### IS-041: Local .NET tools still pointed at the old package folder
- **Type:** Env · **Severity:** Medium · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 8, PC `MEH-D`
- **Symptom:** `coverage.ps1` ran every test, then `dotnet tool run reportgenerator` answered `Run "dotnet tool restore" to make the "reportgenerator" command available`, right after a restore that reported success.
- **Root cause:** The .NET CLI keeps the path of each local tool in `%USERPROFILE%\.dotnet\toolResolverCache`. The entries still named `C:\Users\…\.nuget\packages`, which moved to D: (IS-037). `restore` trusts the cache and doesn't repair the path.
- **Fix:** The entries were repointed to the new folder, after checking that every target exists there (this also covers the tools of other projects on this PC). Deleting the folder and running `dotnet tool restore` in each project works too.
- **Verification:** `dotnet tool run reportgenerator` and `dotnet-ef` run; `coverage.ps1` reports the gates.

### IS-040: Wrong expectations in new Step 8 tests
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-22, before commit) · **Found:** 2026-12-22, Step 8, PC `MEH-D`
- **Symptom:** Three failures in new tests: the role filter `Operator` also returned "Alice Admin"; `security.authentication_failed` had the outcome `Failure`, not `Denied`; a period of more than 30 days was explained under `to`, not `from`.
- **Root cause:** The tests, not the product: Alice holds both Operator and Administrator, and the other two behave as documented since Steps 2 and 3.
- **Fix:** The expectations were corrected; the hand-off now lists the `AuditOutcome` values with their meaning.
- **Verification:** Integration and functional tiers green.

### IS-039: The user list couldn't be ordered
- **Type:** Bug · **Severity:** High · **Status:** Fixed (2026-12-22, before release) · **Found:** 2026-12-22, Step 8, PC `MEH-D`
- **Symptom:** The first integration run of `UserQueries.ListAsync` threw `InvalidOperationException`: "The LINQ expression … could not be translated".
- **Root cause:** `OrderBy(user => user.DisplayName.ToUpperInvariant())`. EF Core translates `ToUpper()` but not `ToUpperInvariant()`; it compiles, and unit tests with a fake port can't notice. (The analyzer rule CA1304/CA1311 rejects `ToUpper()` without a culture, which led to it.)
- **Fix:** `EF.Functions.Collate(user.DisplayName, "und-x-icu")`: PostgreSQL's language-neutral ICU collation, with which case and accents only break ties, whatever the database's own collation (D-060).
- **Verification:** `UserAdministrationTests.People_AreListedByName_AndFoundByPartOfTheirNameOrEmail_WithWildcardsTypedLiterally` (integration) and `UserAdministrationTests.TheList_IsSearchedByNameAndEmail_AndFilteredByStatusAndRole` (functional).

### IS-038: Docker Desktop didn't start after the disk image moved
- **Type:** Env · **Severity:** Medium · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-22, Step 8, PC `MEH-D`
- **Symptom:** Docker Desktop reported `running wslexec … device /dev/sdd is not usable: device or resource busy`.
- **Root cause:** The idle WSL virtual machine still had Docker's data disk attached from before the restart, so the new start couldn't mount it.
- **Fix:** `wsl --shutdown` (stops every WSL distribution, so close other WSL work first), then start Docker Desktop. No data was lost.
- **Verification:** `docker info` answers; every container tier ran afterwards.

### IS-037: Drive C: full on MEH-D
- **Type:** Env · **Severity:** High · **Status:** Fixed (2026-12-22) · **Found:** 2026-12-20, Step 8, PC `MEH-D`
- **Resolution (2026-12-22):** The user moved Docker Desktop's disk image to drive D:. With the user's approval, the NuGet package and HTTP caches and the working files moved to D: as well, and this project's untagged images were removed. Drive C: went from full to 46 GB free. Measured afterwards: this project uses about 4.5 GB in Docker (its development database and images); the largest part, about 19 GB of unnamed volumes, belongs to another project and was not touched.
- **To keep it from coming back:** check free space before heavy Docker runs, and remove this project's untagged images at each checkpoint (`docker image prune` also touches other projects; list with `docker images -f dangling=true` and remove this project's by ID). Docker's disk file grows but never shrinks by itself.
- **Symptom:** During Step 8, every container test failed with `DockerUnavailableException`, `docker info` and `docker version` hung for minutes, and then no shell command could start at all: "this computer's disk is full (ENOSPC) on the volume holding C:\Users\mehdm\AppData\Local\Temp\claude".
- **Root cause (likely):** Drive C: ran out of space. Docker Desktop keeps its VM disk (`docker_data.vhdx`/WSL) on C:, so when it can't grow, the engine stops answering. Today's work added to it: about ten image builds of the API (old layers and build cache stay until pruned), a Compose database with 1,000,000 seeded events (about 700 MB in its volume), Testcontainers runs, and a Docker Desktop update that was downloaded in the background. Another project's test runs used the same Docker VM.
- **What is needed (the user's call; nothing was deleted):** free space on C:, for example by removing unused Docker data from Docker Desktop (Troubleshoot → Clean / purge data, or `docker builder prune` and `docker image prune` once the engine answers; both remove only data that can be rebuilt, but they also affect the other project's images), by moving Docker Desktop's disk image to drive D: (Settings → Resources → Advanced → Disk image location), or by freeing other space on C:. Then restart Docker Desktop if `docker info` still hangs.
- **State of the work:** Step 8 is uncommitted in the working tree of `step/08-admin-audit` (ROADMAP ▶ Current position lists what is done and what is left). Nothing was lost.

### IS-036: A plan test that only holds on large tables
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 7, PC `MEH-D`
- **Symptom:** A new `EventSearchPlanTests` case expected an index-only scan of `ix_events_duration_sort_occurred_at_id` for the summary's percentile; on the 60,000-event seed the plan had none.
- **Root cause:** An aggregate over the whole period reads every row of the period; on a small table, scanning the table is cheaper than the index, and the planner knows it. At 1,000,000 events it does choose the index. Unlike the page queries (which stop after 50 rows), this can't be pinned on a small seed.
- **Fix:** The test was removed. The plan at 1,000,000 events is recorded in ARCHITECTURE §7.6, and Step 10 measures again at 10,000,000.
- **Verification:** Integration tier green.

### IS-035: The summary's percentile was slow over 30 days
- **Type:** Bug (performance) · **Severity:** Medium · **Status:** Fixed (2026-12-20, before commit); cold times solved in Step 10 (IS-048) · **Found:** 2026-12-20, Step 7, PC `MEH-D`
- **Symptom:** Measuring the new summary at 1,002,011 seeded events: `percentile_cont(0.95)` over 30 days took 6.1–8.6 s; with the other two queries a cold 30-day summary took well over 10 s.
- **Root cause:** The query read `duration_ms` from the whole table (282 MB) and sorted about 960,000 values with the default 4 MB `work_mem`, spilling to disk.
- **Fix:** The percentile reads `duration_sort` with `duration_sort >= 0`, which is exactly "has a duration" (D-050), so an index-only scan of the duration index is enough; the summary's transaction sets `work_mem` to 64 MB, so the sort stays in memory. Results are identical (checked on the 1M database: 1,562.68 ms over 963,185 samples both ways), and the integration tests of `percentile_cont`'s definition still pass.
- **Verification:** Warm: 0.56–0.98 s for the percentile, about 2.2 s for the whole 30-day summary (ARCHITECTURE §7.6). Still open: cold, the failing-endpoints query took 20.8 s reading the table under the VM's load. The cache hides it for repeated views; Step 10 measures the 10M target and decides between a covering index and rollups.

### IS-034: Wrong expectations in new Step 6 tests
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 6, PC `MEH-D`
- **Symptom:** On their first runs: `IncidentUpsertTests.EverySubmission_…` expected 8 occurrences where the database had 7; `ConcurrentSubmissions_…` reported different dictionaries; `EventStoreTests.EveryField_IsStored_…` found an `IncidentId` on the stored event; `IncidentTests.RepeatedFailures_…` got the other incident first; `IncidentTests.AReview_…` expected an occurrence to count since the review but it didn't.
- **Root cause:** All in the tests. The random test's model iterated the submission before removing an event sent twice in it, so it counted that event twice; Shouldly compared two dictionaries in insertion order; storing an exception event now links it to its incident (the intended change); the list is ordered by last seen and the other failure was seen last; the late occurrence was dated 5 s in the past, before the review, so rightly didn't count.
- **Fix:** The model iterates the de-duplicated submission; `ignoreOrder: true`; the field test ignores `IncidentId` and checks the link separately; the list test picks the incident by its count; the late occurrence is dated 2 s after the review.
- **Verification:** The integration and functional tiers green (CP-06 block).

### IS-033: Handled database conflicts logged as errors
- **Type:** Bug · **Severity:** Low · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** The E2E API log showed `Microsoft.EntityFrameworkCore.Database.Command[20102]` and `Microsoft.EntityFrameworkCore.Update[10000]` at Error for `23505 … ux_platform_users_issuer_subject`, although the request succeeded: two first requests of the same person raced, and the loser reloaded the winner's record (handled and tested since Step 3). A duplicate source name (`409`) logged the same two errors.
- **Root cause:** EF Core logs every failed command and save at Error before the exception reaches the unit of work, which turns unique-key and concurrency failures into `409` answers.
- **Fix:** `PlatformDbContextFactory` logs those two EF events at Debug. Failures that aren't handled still reach `GlobalExceptionHandler`, which logs them at Error with the exception (event 1000).
- **Verification:** `SourceAdministrationTests.Register_WithANameTakenIgnoringCase_Returns409` checks that the `409` leaves no EF Core error in the log.

### IS-032: EF Core warnings in the API log
- **Type:** Bug · **Severity:** Low · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** The Compose API logged `Microsoft.EntityFrameworkCore.Query[10102]` ("row limiting operator without OrderBy") for each new combination of search filters, and `[20504]` ("no QuerySplittingBehavior configured") once per start, on the first request that loaded a person.
- **Root cause:** 10102 comes from the capped count (D-051), which takes any 10,001 matching rows on purpose. 20504 comes from loading a person with two owned collections (roles, source grants) in one query, since Step 3, without saying that a single query is intended. Neither was wrong; both filled the log with warnings an operator would chase.
- **Fix:** `PlatformDbContextFactory` sets `QuerySplittingBehavior.SingleQuery` explicitly and logs 10102 at Debug. Every list query orders explicitly, which its tests check.
- **Verification:** `EventSearchTests.SearchesAndDetails_LogNoDatabaseWarnings` (no EF Core warning in the captured log after searches, details and `/me/sources`); the Compose API log after the E2E class ran against it.

### IS-031: An E2E request reset under another project's load
- **Type:** Env · **Severity:** Medium · **Status:** Workaround · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** In the final CP-05 E2E run (8 min instead of about 4), `EventInvestigationWorkflowTests.AnAuditor_…` failed after 51 s: the administrator's `GET /api/v1/events` on a fresh connection got "An existing connection was forcibly closed by the remote host"; the other 28 tests passed.
- **Root cause:** Not found in the product: that request is a plain `403` that the matrix and E2E check everywhere else. At that time another project's test database used 106–174 % CPU of the 2-CPU Docker VM (as in IS-020), and Docker Desktop forwards published ports through that VM.
- **Workaround:** Rerun the tier when the VM is less busy; don't stop the other project's containers. Giving Docker more CPUs (IS-020's optional fix) would remove the contention. The same load then made 9 integration tests fail while opening connections (Npgsql's 15 s default), so test connections now allow 60 s (`PostgresServerFixture.ConnectTimeoutSeconds`; tests only, the product keeps its settings).
- **Recurrence (Step 6, 2026-12-20):** the same reset hit ingestion requests in two tests of the CP-06 E2E run while the other project's database again used 100–170 % CPU. E2E clients (`ApiClient`, Keycloak token requests) now go through `ConnectionResetRetryHandler`, which sends a request again, at most twice, only when the connection was reset before any answer. That can't apply a change twice unnoticed: ingestion is idempotent, and repeating any other change gets a visible `409`.
- **Verification:** see the reruns in the CP-05 and CP-06 blocks of ROADMAP.

### IS-030: E2E tokens could expire during a slow run
- **Type:** Flaky-test · **Severity:** Medium · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** None yet; found while analysing IS-031. `E2EEnvironment.AccessTokenAsync` signed each user in once per run and reused the token, but the dev realm's tokens live 300 s and the run took 8 minutes, so a late test could have sent an expired token and got `401`.
- **Root cause:** The cache had no expiry. It exists because an admin signing in twice within one 30-second one-time-code period is refused (a reused code), and repeated failures lock the user.
- **Fix:** Each user's token is kept with its expiry (`expires_in`) and the user signs in again when less than a minute is left, at most one test at a time per user (a semaphore). The new sign-in happens minutes after the previous one, so the one-time code is always new.
- **Verification:** E2E tier green after the change (CP-05 block).

### IS-029: Response timestamps documented with `Z`
- **Type:** Bug (docs) · **Severity:** Low · **Status:** Fixed (2026-12-20) · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** hand-off §6 and the §10 sketches showed response times such as `2026-12-19T10:15:30.123Z`, while every response since CP-03 writes `2026-12-19T10:15:30.123+00:00` (found while pinning the echoed period in `EventSearchTests.AnExplicitPeriod_IsEchoedInUtc`).
- **Root cause:** System.Text.Json writes a `DateTimeOffset` with its offset; the doc was written before the first endpoint existed and never checked against a response.
- **Fix:** hand-off §6 and §10 now show `+00:00` and say to parse times as ISO-8601 (both forms are UTC); requests still accept either. Contract change log row for CP-05. The API is unchanged.
- **Verification:** `EventSearchTests.AnExplicitPeriod_IsEchoedInUtc` pins the format.

### IS-028: Docker Desktop not running after a restart
- **Type:** Env · **Severity:** Low · **Status:** Workaround · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** After the PC restarted, `docker info` failed (`dockerDesktopLinuxEngine` pipe missing), and the integration run started before the restart had no result.
- **Root cause:** Docker Desktop on MEH-D is installed per user (`%LOCALAPPDATA%\Programs\DockerDesktop`) and doesn't start at sign-in; a background test run doesn't survive a restart (like IS-023).
- **Workaround:** Start `%LOCALAPPDATA%\Programs\DockerDesktop\Docker Desktop.exe` (or enable "Start Docker Desktop when you sign in"), wait for `docker info`, and rerun the lost tier. No data was lost: the Compose volume survived.
- **Verification:** Docker 29.10.1 came up within a minute; all tiers were rerun.

### IS-027: A plan test expected the wrong index for a busy endpoint
- **Type:** Bug (test) · **Severity:** Low · **Status:** Fixed (2026-12-19, before commit) · **Found:** 2026-12-19, Step 5, PC `MEH-D`
- **Symptom:** `EventSearchPlanTests` case "one endpoint over 30 days" failed: the page used `ix_events_occurred_at_id`, not the endpoint index.
- **Root cause:** The seeded endpoint is in about 7 % of events, so walking the time index and stopping after 50 matches is cheaper than reading the endpoint's rows and sorting. The plan was right; the expectation wasn't.
- **Fix:** The busy-endpoint case accepts either index, and a new case with an endpoint that never occurs must use the endpoint index. Adding the severity and category indexes (D-050) widened two more cases the same way.
- **Verification:** `EventSearchPlanTests` green (all 12 cases with both scope kinds).

### IS-026: The paging-depth message followed the server's culture
- **Type:** Bug · **Severity:** Low · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-20, Step 5, PC `MEH-D`
- **Symptom:** The new `EventSearchCriteriaTests.PagingRules_AreThoseOfEveryList` got "Results are available up to item 10'000" instead of "10,000".
- **Root cause:** `PageRequest` formatted `{MaxDepth:N0}` with the current culture. MEH-D runs `en-US` with a customized group separator (`'`), which .NET honours; a server with a German culture would have written `10.000`. Ingestion's messages already used the invariant culture; this one (from Step 3) didn't. The container image wasn't affected (invariant globalization), `dotnet run` on a host was.
- **Fix:** `PageRequest.DepthMessage` is built once with `CultureInfo.InvariantCulture`. A search of `src/` found no other culture-dependent number format in a message.
- **Verification:** `PagingAndAuditJsonTests.TheDepthMessage_ReadsTheSame_WhateverTheServersCulture` (de-CH, fr-FR, fa-IR) and the unit tier green.

### IS-025: Integration tests starved by the seeded plan tests
- **Type:** Flaky-test · **Severity:** Medium · **Status:** Fixed (2026-12-20, before commit) · **Found:** 2026-12-19, Step 5, PC `MEH-D`
- **Symptom:** In the first full integration run with the plan tests, `SourceStoreTests.TheRepository_LoadsKeys_AndStoresAKeyAddedToALoadedSource` and `PlatformUserStoreTests.TwoFirstSignInsAtOnce_…` failed after about 17 s with `NpgsqlException: The operation has timed out` while opening a connection. Earlier the same day, a fixture's migration connection timed out once while the Compose stack and another project's test database also ran.
- **Root cause:** `SeededEventsFixture` generates 60,000 events and runs `VACUUM ANALYZE` in the shared PostgreSQL container, which has 2 CPUs (IS-004). Test classes run in parallel, so other classes couldn't open connections within Npgsql's 15 s timeout.
- **Fix:** `EventSearchPlanTests` belongs to the `HeavyDatabaseWork` collection (`DisableParallelization = true`), so xUnit runs it alone after the parallel classes. Future heavy classes use the same collection.
- **Verification:** Full integration tier 130/130 (1 min 18 s), twice.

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
- **Update 2026-12-20 (Step 5):** after a restart the reservations moved to 7322–8180, which covers **8080 and 8081**, so Keycloak couldn't bind. This PC's `.env` now also sets `API_PORT=18080` and `KEYCLOAK_PORT=18081`, and `setup-dev.ps1` was re-run so `dotnet run` trusts tokens from 18081. Locally on MEH-D, the API is at `http://localhost:18080` and Keycloak at `http://localhost:18081` until the permanent fix; other PCs keep the defaults. E2E is unaffected (Testcontainers picks free ports).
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
