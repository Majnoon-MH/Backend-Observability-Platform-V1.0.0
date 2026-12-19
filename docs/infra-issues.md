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
| IS-004 | Docker Desktop has only 2 CPUs and about 2.8 GiB RAM, which is tight for E2E (Keycloak + PostgreSQL + image build) | Env | Low | Open (watch) | 2026-12-19 · Step 1 · MEH-D |
| IS-003 | GitHub CLI (`gh`) not installed | Tooling | Low | Open | 2026-12-19 · Step 0 · MEH-D |
| IS-002 | No git remote configured, so cross-PC continuation is blocked | Infra | Medium | Deferred (user: local for now, GitHub later) | 2026-12-19 · Step 0 · MEH-D |
| IS-001 | Docker engine not running, so container-based tests and Compose can't run | Env | Medium | Fixed (2026-12-19) | 2026-12-19 · Step 0 · MEH-D |

## Details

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
