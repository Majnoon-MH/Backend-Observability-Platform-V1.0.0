# Conventions

These rules apply to every contributor, human or agent, on every PC.

## 1. Decision labels (standing rule from the product owner)

Whenever the user has to make a decision, every option is labeled with one or more of:

- **Recommended**: the option we would pick, weighing everything.
- **Cleanest**: the best long-term design and the easiest to maintain.
- **Fastest**: the quickest to deliver.

Labels can be stacked, for example "Fastest · Cleanest". Put the recommended option first. Record the outcome in [DECISIONS.md](DECISIONS.md) with its labels and who decided.

## 2. Branching model

| Branch | Purpose | Created from | Merged into |
|---|---|---|---|
| `main` | Always green; contains only checkpoint merges (plus the bootstrap) | — | — |
| `step/NN-short-name` | All work of roadmap step NN, for example `step/04-ingestion` | `main` | `main` at checkpoint CP-NN (`--no-ff`) |
| `fix/IS-NNN-short-name` | A bug found after its step's checkpoint | `main` | `main` (docs updated, issue marked Fixed) |

- Tags: `cp-NN` on the merge commit of each checkpoint, and `v1.0.0` at CP-10.
- Pushing the step branch at the end of every session lets another PC resume mid-step.

## 3. Commits

- Use [Conventional Commits](https://www.conventionalcommits.org/): `feat(ingestion): …`, `fix(incidents): …`, `test(events): …`, `docs: …`, `refactor(…)`, `build: …`, `ci: …`, `chore: …`.
- The scope is a feature (`ingestion`, `events`, `incidents`, `metrics`, `admin`, `audit`, `identity`) or a layer (`domain`, `infra`, `api`).
- The body references the step and any issues or decisions: `Step: 04`, `Refs: IS-007, D-011`.
- Keep commits small and focused. Never commit secrets, `.env` files, or files in `artifacts/`.
- Commits made by an agent end with its `Co-Authored-By` trailer.

## 4. Checkpoint procedure

Run this when every item of the [ROADMAP checkpoint protocol](ROADMAP.md#checkpoint-protocol-applies-to-every-step) is satisfied.

```powershell
# 1. On the step branch: fill in the step's checkpoint block (date, tag cp-NN, test counts, coverage),
#    move "▶ Current position" to the next step, add the SESSION-LOG entry, update infra-issues.
git add -A
git commit -m "docs: checkpoint CP-NN reached"

# 2. Merge, tag, push
git switch main
git pull --ff-only
git merge --no-ff step/NN-short-name -m "merge: step NN, <name> (CP-NN)"
git tag -a cp-NN -m "Checkpoint NN: <name>"
git push origin main step/NN-short-name
git push origin cp-NN

# 3. Start the next step
git switch -c step/MM-next-name
```

The checkpoint block records the **tag** (`cp-NN`); `git rev-parse cp-NN` gives the exact commit.

## 5. Session protocol

**Start of session (any PC)**
1. `git fetch --all --prune`, then switch to the branch named in ROADMAP "▶ Current position" and `git pull --ff-only`.
2. Read `CLAUDE.md` → ROADMAP "▶ Current position" → open issues in [infra-issues.md](infra-issues.md) → the latest [SESSION-LOG.md](SESSION-LOG.md) entry.
3. On a new PC, do the one-time setup in [README.md](README.md#new-pc-setup) first.

**End of session (always, even if the work is unfinished)**
1. Update ROADMAP: tick finished tasks and rewrite "▶ Current position" (step, branch, next action, blockers).
2. Add a SESSION-LOG entry (newest first).
3. Log any new or changed bug or infra problem in infra-issues.md.
4. Commit (`chore(wip): …` is fine on a step branch) and push the step branch.

## 6. Docs-sync rule

> **Every push that changes code or configuration also carries the matching docs update.**

- A branch is never created, merged or pushed with stale docs. At a minimum, ROADMAP ("▶ Current position" and task boxes) and SESSION-LOG reflect the pushed state.
- If the API contract changes (endpoints, fields, errors, auth), `hand-off.md` is updated in the same push.
- **Enforced** by `properties/git-hooks/pre-push`: a push whose commits change `src/`, `tests/` or `properties/` without changing `docs/` is refused. Enable it once per clone:

  ```powershell
  git config core.hooksPath properties/git-hooks
  ```

- Agents never bypass the hook (`--no-verify`) unless the user explicitly asks.

## 7. Bugs and infra problems

**Every** bug or infra/environment problem goes into [infra-issues.md](infra-issues.md), including ones fixed within minutes. Record the root cause and the fixing commit. The format and ID scheme are described at the top of that file.

## 8. Coding conventions (C#)

- **Language:** C# 14 on .NET 10, with `Nullable` enabled, `ImplicitUsings` enabled, and warnings treated as errors. Use file-scoped namespaces and one top-level type per file.
- **Types:** classes are `sealed` by default. Use `record`/`record struct` for DTOs and value objects, primary constructors for dependency injection, and `required` members for mandatory DTO properties.
- **Async:** async all the way, with a `CancellationToken` on every async public method. Never use `.Result`, `.Wait()` or `async void`.
- **Time and IDs:** inject `TimeProvider` (never call `DateTime.UtcNow` directly). Create IDs with `Guid.CreateVersion7()`.
- **Errors:** return `Result`/`Result<T>` for expected failures and throw only for unexpected ones. Map results to ProblemDetails at the endpoint (D-025).
- **Layering:** `Domain` has no framework dependencies; `Application` talks to the outside only through its ports; endpoints stay thin (bind → handler → map result). See ARCHITECTURE §4.
- **Feature folders:** `Feature/UseCase/{Command|Query}.cs, Handler.cs, Validator.cs`.
- **Security:** every endpoint declares a permission policy or is on the explicit anonymous allowlist. Never log tokens, keys, secrets or raw payloads. Never return internal exception details.
- **Naming:** `PascalCase` for types and members, `_camelCase` for private fields, the `Async` suffix on async methods (Minimal API lambdas are exempt), and test names `Subject_Scenario_ExpectedOutcome`.
- **Style:** `.editorconfig` (Step 1) is the authority; `dotnet format` must leave no diff.

## 9. Package policy

- All versions are set in the central package file under `properties/build/`. Projects never specify versions.
- Only use packages from the approved list in D-020. Adding a significant dependency requires a new DECISIONS entry. Commercially-licensed packages (MediatR ≥ 13, AutoMapper ≥ 15, FluentAssertions ≥ 8, MassTransit ≥ 9) are banned.
- NuGet vulnerability audit warnings fail the build.

## 10. Writing docs

- Use absolute dates (`YYYY-MM-DD`), never "yesterday" or "next week".
- Never describe a feature as working unless a passing test proves it (spec rule 10). Checkpoint blocks contain evidence: commands run, test counts, coverage numbers.
- Keep "▶ Current position" to a few lines. History belongs in SESSION-LOG.
