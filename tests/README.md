# tests/

Test projects, one per tier. The strategy, coverage gates, commands and acceptance traceability are in [docs/TESTING.md](../docs/TESTING.md).

| Project | Tier | Needs |
|---|---|---|
| `ObservabilityPlatform.Testing` | Shared test kit: PostgreSQL template-database fixtures, in-process API factory (later: builders, test token issuer, canary secrets) | — |
| `ObservabilityPlatform.UnitTests` | Unit tests and architecture tests | nothing |
| `ObservabilityPlatform.IntegrationTests` | Persistence against real PostgreSQL (Testcontainers) | Docker |
| `ObservabilityPlatform.FunctionalTests` | Features through HTTP, in process, with a real database | Docker |
| `ObservabilityPlatform.E2ETests` | Spec workflows A–E against the containerized stack with real Keycloak | Docker |
| `ObservabilityPlatform.SmokeTests` | Post-deployment health and critical-path checks | `SMOKE_BASE_URL` |

Run a tier with `dotnet test --project tests/<Project>` or `powershell -File properties/scripts/test.ps1 -Tier <tier>`.
