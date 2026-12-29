# Backend Observability & Operations Platform

A self-hosted service that collects operational events from backend applications, turns repeated failures into trackable incidents, and gives teams a clear place to investigate and review them, with security and privacy built in.

> **Status: `v1.0.0`, the complete MVP ([release notes](docs/CHANGELOG.md)).** Applications report events, repeated failures become incidents that people review, and there are search, summary metrics, user administration, an audit log and a security view. The web front-end is a separate project that builds on [docs/hand-off.md](docs/hand-off.md) and the [API contract](docs/api/openapi.json).

## Tech at a glance

- **Backend:** C# / .NET 10 (LTS), ASP.NET Core Minimal APIs, Clean Architecture with feature slices
- **Data:** PostgreSQL 18 + EF Core 10
- **Identity:** OpenID Connect (Keycloak) for people; per-source API keys for reporting applications
- **Tests:** unit, integration, functional, end-to-end and smoke tiers, with coverage gates
- **Runtime:** Docker image and Docker Compose

The reasons behind each choice are in [docs/DECISIONS.md](docs/DECISIONS.md).

## Screenshots

Taken on 2026-12-22 from the development stack with sample data (`seed.ps1`). The sign-in page and the coverage report are browser screenshots. The terminal images are drawn from the real output of the commands, with the test run shortened to its results. There is no web front-end yet, so the API is shown through its answers.

**The development stack** (host ports are set per PC in `properties/docker/.env`)

![The API, Keycloak and PostgreSQL running in Docker Compose](docs/images/stack.png)

**Sign-in with Keycloak**

![Sign-in page of the development realm](docs/images/sign-in.png)

**Repeated failures, grouped into incidents that people review**

![Incidents with source, severity, status and number of occurrences](docs/images/incidents.png)

**Operational summary: events by severity, the most failing endpoints, the 95th percentile of the request duration**

![Summary of the last 14 days](docs/images/summary.png)

**Tests and coverage**

![Unit, integration and functional tests passed, and every coverage gate met](docs/images/tests.png)

![Coverage report: 99.9% of lines and 97.9% of branches](docs/images/coverage.png)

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

## Running it in production

[docs/OPERATIONS.md](docs/OPERATIONS.md), section 6: Docker Compose on one Linux VM, with TLS, backups and upgrades.

## For agents

Read [CLAUDE.md](CLAUDE.md) first.
