# Backend Observability & Operations Platform

A self-hosted service that collects operational events from backend applications, turns repeated failures into trackable incidents, and gives teams a clear place to investigate and review them, with security and privacy built in.

> **Status: Step 1 (engineering baseline).** The solution builds, runs in Docker Compose and has all five test tiers with coverage gates; no business feature is implemented yet. See [docs/ROADMAP.md](docs/ROADMAP.md) for exact progress. Planned features are not completed features.

## Tech at a glance

- **Backend:** C# / .NET 10 (LTS), ASP.NET Core Minimal APIs, Clean Architecture with feature slices
- **Data:** PostgreSQL 18 + EF Core 10
- **Identity:** OpenID Connect (Keycloak) for people; per-source API keys for reporting applications
- **Tests:** unit, integration, functional, end-to-end and smoke tiers, with coverage gates
- **Runtime:** Docker image and Docker Compose

The reasons behind each choice are in [docs/DECISIONS.md](docs/DECISIONS.md).

## Repository layout

```text
docs/         product spec, roadmap, decisions, architecture, testing, issue log, session log
properties/   all non-code assets: build settings, docker, scripts, test settings, git hooks
src/          production code
tests/        unit, integration, functional, e2e and smoke tests
```

## Getting started

Start with [docs/README.md](docs/README.md): it has the new-PC setup and the resume protocol. In short (Windows PowerShell, Docker Desktop running):

```powershell
powershell -File properties/scripts/setup-dev.ps1                       # hooks, tools, local .env, user-secrets
dotnet build ObservabilityPlatform.slnx
powershell -File properties/scripts/test.ps1 -Tier all
docker compose -f properties/docker/compose.yaml up -d --build --wait   # API :8080, Keycloak :8081, PostgreSQL :5432
powershell -File properties/scripts/seed.ps1                            # optional: 100,000 realistic events to search
```

## For agents

Read [CLAUDE.md](CLAUDE.md) first.
