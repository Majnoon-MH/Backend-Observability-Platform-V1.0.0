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
