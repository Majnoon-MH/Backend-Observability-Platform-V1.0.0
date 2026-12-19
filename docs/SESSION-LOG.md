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

## 2026-12-19: Session 2 · PC MEH-D · CP-00 → Step 1 · branch step/01-scaffold

**Done**
- The user **approved ROADMAP.md**, started Docker Desktop (IS-001 fixed, verified with server 29.10.1), and decided to **stay local for now and push to GitHub later** (D-028; IS-002 deferred; CI will be GitHub Actions, which resolves P-004).
- Wrote `docs/hand-off.md` for the front-end agent: roles, checkpoint unlock table, auth flow, API conventions, error codes → UI behavior, screens → endpoints, product rules, payload sketches, local environment, working agreement.
- Doc fixes made during planning: `global.json` minimum 10.0.100 (D-005 amendment); tool-required root entries `.config/`, `.dockerignore`, `.github/` (D-004 clarification); ProblemDetails `type` URN + `code` (D-025); new pending P-007 (front-end repository location); CORS moved into the Step 1 baseline; test JWT issuer and OTP moved to Step 3; new IS-004 (Docker has 2 CPUs / 2.8 GiB).
- CP-00 merged and tagged locally (`cp-00`).

**State at end:** *(updated at the end of this session)*

**Next:** Step 1 tasks, from the top.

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
