# properties/

All **non-code** project assets live here (decision D-004). The repository root keeps only files that tools require there.

| Folder | Contents |
|---|---|
| `build/` | Shared MSBuild props imported by the root `Directory.Build.props`: compiler and analyzer settings (`Common.props`, `*.globalconfig`), test-project settings (`Tests.props`), central package versions (`Directory.Packages.props`) |
| `docker/` | API `Dockerfile` (build context = repository root), `compose.yaml`, `.env.example`, Keycloak dev realm import, PostgreSQL init scripts |
| `scripts/` | `setup-dev.ps1`, `build.ps1`, `test.ps1`, `coverage.ps1`, `smoke.ps1` (+ `common.ps1` helpers). Windows PowerShell 5.1-compatible |
| `testing/` | Coverage gates (`coverage-thresholds.json`) |
| `git-hooks/` | Versioned git hooks (`pre-push` docs-sync guard). Enable with `git config core.hooksPath properties/git-hooks` (done by `setup-dev.ps1`) |
