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
