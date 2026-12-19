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
| IS-008 | `setup-dev.ps1` echoed the development database password to the console | Security | Low | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-007 | Windows reserved host port 5432 (and 5173), so `docker compose up` failed: "access forbidden by its access permissions" | Env | Medium | Workaround (port override in this PC's `.env`) | 2026-12-19 · Step 1 · MEH-D |
| IS-006 | E2E test expected `401` for a wrong password at Keycloak's token endpoint; Keycloak 26.8 answers `400 invalid_grant` | Bug (test) | Low | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-005 | `dotnet test` refused to run: xUnit v3 4.x (Microsoft.Testing.Platform v2) no longer supports VSTest mode on the .NET 10 SDK | Tooling | High | Fixed (2026-12-19) | 2026-12-19 · Step 1 · MEH-D |
| IS-004 | Docker Desktop has only 2 CPUs and about 2.8 GiB RAM, which is tight for E2E (Keycloak + PostgreSQL + image build) | Env | Low | Open (watch) | 2026-12-19 · Step 1 · MEH-D |
| IS-003 | GitHub CLI (`gh`) not installed | Tooling | Low | Open | 2026-12-19 · Step 0 · MEH-D |
| IS-002 | No git remote configured, so cross-PC continuation is blocked | Infra | Medium | Deferred (user: local for now, GitHub later) | 2026-12-19 · Step 0 · MEH-D |
| IS-001 | Docker engine not running, so container-based tests and Compose can't run | Env | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 0 · MEH-D |

## Details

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
