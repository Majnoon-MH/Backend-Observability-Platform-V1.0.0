# properties/

All **non-code** project assets live here (decision D-004). The repository root keeps only files that tools require there.

| Folder | Contents | Created in |
|---|---|---|
| `build/` | Shared MSBuild props imported by the root `Directory.Build.props`: compiler and analyzer settings, central package versions | Step 1 |
| `docker/` | `compose.yaml`, `.env.example`, Keycloak realm import, PostgreSQL init scripts | Step 1 |
| `scripts/` | `setup-dev.ps1`, `build.ps1`, `test.ps1`, `coverage.ps1`, `smoke.ps1` | Step 1 |
| `testing/` | Coverage settings and thresholds (`coverage-thresholds.json`) | Step 1 |
| `git-hooks/` | Versioned git hooks (`pre-push` docs-sync guard). Enable with `git config core.hooksPath properties/git-hooks` | Step 0 |
