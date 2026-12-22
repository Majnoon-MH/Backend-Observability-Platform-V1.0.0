# Project docs: start here

This folder is the project's **memory**. Everything needed to continue on another PC, or with another agent, lives in the repository, never only on one machine.

## Resume in 5 steps

1. `git pull` on the branch named in [ROADMAP.md](ROADMAP.md) → **▶ Current position**.
2. Read [`CLAUDE.md`](../CLAUDE.md) at the repository root (working rules).
3. Read ROADMAP **▶ Current position**: the step, branch, next action and blockers.
4. Check [infra-issues.md](infra-issues.md) for open issues that may affect you, especially `Env` issues for the PC you are on.
5. Read the newest entry of [SESSION-LOG.md](SESSION-LOG.md), then continue with "Next action".

## Index

| File | What it holds | Update when |
|---|---|---|
| [Features.md](Features.md) | Product specification, the source of truth for behavior | Only when the product owner changes scope |
| [ROADMAP.md](ROADMAP.md) | Steps, tasks, checkpoints, **current position** | Every finished task, every session end, every checkpoint |
| [DECISIONS.md](DECISIONS.md) | Every decision with Recommended / Cleanest / Fastest labels, plus pending questions | A decision is made, changed or becomes due |
| [ARCHITECTURE.md](ARCHITECTURE.md) | How the system is built: layers, data, flows, API, security | The design changes |
| [TESTING.md](TESTING.md) | Test tiers, coverage gates, acceptance traceability | Strategy or gates change; acceptance tests land |
| [CONVENTIONS.md](CONVENTIONS.md) | Git workflow, checkpoint and session protocols, docs-sync rule, coding rules | The workflow changes |
| [infra-issues.md](infra-issues.md) | **Every** bug and infra/environment problem | Found, status changed or fixed |
| [SESSION-LOG.md](SESSION-LOG.md) | Journal of work sessions (newest first) | End of every session |
| [hand-off.md](hand-off.md) | Brief for the front-end agent (contract, auth, conventions, screens) | Every API contract change (its §13 change log); review §14 requests at session start |
| [DATA-RETENTION.md](DATA-RETENTION.md) | How long each kind of data is kept, legal holds, the controlled cleanup | A table, a period or the cleanup script changes |
| [THREAT-MODEL.md](THREAT-MODEL.md) | What could go wrong, the mitigation and the test for each, accepted risks | A new endpoint, data flow or external system |
| [OPERATIONS.md](OPERATIONS.md) | Running the backend: settings, production on one server, backup and restore, rotating keys | Anything an operator must do changes |
| [api/openapi.json](api/openapi.json) | The API contract, frozen as `v1` (D-066) | An intended contract change: `properties/scripts/openapi.ps1`, plus a hand-off §13 row |
| [images/](images/) | Screenshots shown in the root [README.md](../README.md) | What they show changes visibly |
| [CHANGELOG.md](CHANGELOG.md) | Release notes: what each version brings and what an operator must know | Every release |

## New PC setup

1. Install the prerequisites:
   - .NET SDK **10.0** (any 10.0.1xx or later feature band; `global.json` requires at least 10.0.100).
   - Git.
   - **Docker Desktop, running** (needed for integration, functional and E2E tests and Compose).
   - PowerShell: Windows PowerShell 5.1 works, PowerShell 7+ is recommended.
2. Clone the repository and enable the docs-sync hook (once per clone):

   ```powershell
   git clone <remote-url> backend-observability-platform
   cd backend-observability-platform
   git config core.hooksPath properties/git-hooks
   ```

3. Run the one-time setup, then build and test:

   ```powershell
   powershell -File properties/scripts/setup-dev.ps1      # hooks, local tools, properties/docker/.env, user-secrets
   dotnet build ObservabilityPlatform.slnx                # must report 0 warnings
   powershell -File properties/scripts/test.ps1 -Tier all # integration/functional/E2E need Docker running
   powershell -File properties/scripts/smoke.ps1 -Up      # local stack (API :8080, Keycloak :8081) + smoke tests
   ```
4. `properties/docker/.env` is per PC and never committed. If setup warns that Windows has reserved a host port (IS-007), set a free port there (for example `POSTGRES_PORT=15432`) and re-run `setup-dev.ps1` so the user-secrets follow. Re-running it also adds keys that newer versions of `.env.example` introduced.
5. **Existing PC with an older Compose volume** (from before CP-03): the database init script (Step 2) and the Keycloak dev realm (Step 3) changed, and both are applied only to a new volume, so recreate it once: `docker compose -f properties/docker/compose.yaml down -v`, then `up -d --build --wait` ([OPERATIONS.md §1.3](OPERATIONS.md#13-development-database-docker-compose)). This deletes local dev data only.
6. If anything fails on this PC, log it in [infra-issues.md](infra-issues.md) as type `Env` with the PC name.
7. Continue with "Resume in 5 steps" above.
