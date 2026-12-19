# Operations

How to run the platform's backend. **Started in Step 2 with the database section.** Step 10 completes it: deploy, configure, upgrade, back up and restore, rotate keys, bootstrap an administrator, run smoke tests ([ROADMAP](ROADMAP.md#step-10-release-readiness-mvp-acceptance)).

## 1. Database

### 1.1 Roles (D-030)

The platform database has two login roles. Create them once, as a PostgreSQL superuser, before the first migration: the migration grants table privileges to `observability_app` and fails if it doesn't exist.

```sql
-- Owns the schema and applies migrations. The API uses it only for migrate-on-startup (Development, Compose).
CREATE ROLE observability LOGIN PASSWORD '<owner password>';
-- What the API connects as. Its table privileges come from the migrations (ARCHITECTURE section 6.3).
CREATE ROLE observability_app LOGIN PASSWORD '<application password>';

CREATE DATABASE observability OWNER observability;
-- Only the platform's own roles may connect.
REVOKE ALL ON DATABASE observability FROM PUBLIC;
GRANT CONNECT ON DATABASE observability TO observability_app;
```

| Setting | Value |
|---|---|
| `ConnectionStrings__Platform` | Required. The application role, e.g. `Host=db;Port=5432;Database=observability;Username=observability_app;Password=…` |
| `ConnectionStrings__PlatformMigrations` | Only with migrate-on-startup: the owner role. Without it, migrations use `Platform`, which fails for `observability_app` (it can't create tables). |
| `Database__ApplyMigrationsOnStartup` | `true` in Development and Compose only. Production applies the script below. |

- Never grant table privileges by hand: they are part of the migrations, and an integration test checks them.
- Keep the owner's credentials (and any superuser's) away from the running application in production; use the owner only to apply migrations. As the owner of the tables, it can disable or drop the append-only triggers on `audit_log` and `incident_status_changes` (ARCHITECTURE section 6.4). To keep a record of such schema changes, set `log_statement = 'ddl'` on the server.

### 1.2 Applying migrations in production

1. Generate the idempotent script: `powershell -File properties/scripts/migrations-script.ps1` writes `artifacts/migrations/observability-schema.sql`.
2. Apply it as the owner: `psql "host=<host> dbname=observability user=observability" -v ON_ERROR_STOP=1 -f artifacts/migrations/observability-schema.sql`. Each migration runs only if it isn't applied yet, so the same script works for an empty database and for any older version, and can be run again safely.
3. Start or restart the API. `/health/ready` returns `200` only when the schema has no pending migration; until then it returns `503`.

### 1.3 Development database (Docker Compose)

- `properties/docker/postgres/init/01-create-databases.sh` creates both roles, the `observability` database and Keycloak's database, but **only when the data volume is created**. After that script changes (Step 2 added `observability_app`), recreate the volume. This deletes the development data, including Keycloak's, which is imported again from the realm file:
  ```powershell
  powershell -File properties/scripts/setup-dev.ps1      # adds new keys to properties/docker/.env, refreshes user-secrets
  docker compose -f properties/docker/compose.yaml down -v
  docker compose -f properties/docker/compose.yaml up -d --build --wait
  ```
- Symptom of an old volume: the API container doesn't become healthy, and its log shows `role "observability_app" does not exist`.
- `dotnet run --project src/ObservabilityPlatform.Api` on the host uses the same database through user-secrets (`ConnectionStrings:Platform` and `ConnectionStrings:PlatformMigrations`, set by `setup-dev.ps1`).
