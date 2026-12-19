# tests/

Test projects, one per tier. They are created in Step 1. The strategy, coverage gates and acceptance traceability are in [docs/TESTING.md](../docs/TESTING.md).

| Project | Tier |
|---|---|
| `ObservabilityPlatform.Testing` | Shared test kit: builders, PostgreSQL template-database fixture, test token issuer, canary secrets |
| `ObservabilityPlatform.UnitTests` | Unit tests and architecture tests |
| `ObservabilityPlatform.IntegrationTests` | Persistence against real PostgreSQL (Testcontainers) |
| `ObservabilityPlatform.FunctionalTests` | Features through HTTP, in process, with a real database |
| `ObservabilityPlatform.E2ETests` | Spec workflows A–E against the containerized stack with real Keycloak |
| `ObservabilityPlatform.SmokeTests` | Post-deployment health and critical-path checks |
