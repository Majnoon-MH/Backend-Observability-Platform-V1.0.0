# Operations

How to run the platform's backend. Sections 1 to 5 explain each part and its settings; **section 6 puts them together for production on one server**, section 7 covers backup and restore, and section 8 rotating keys and passwords. Sections 6 and 7 were rehearsed on 2026-12-22 with exactly these commands ([ROADMAP](ROADMAP.md), CP-10).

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
| `ConnectionStrings__Platform` | Required. The application role, e.g. `Host=db;Port=5432;Database=observability;Username=observability_app;Password=…;SSL Mode=VerifyFull;Root Certificate=/certs/db-ca.pem` |
| `Database__RequireTls` | `true` by default: the API doesn't start unless every connection string has `SSL Mode` `Require`, `VerifyCA` or `VerifyFull` (D-063). `VerifyFull` also checks that it talks to the right server. Set `false` only when PostgreSQL is reachable solely over a private network on the same host, as in Docker Compose. |
| `ConnectionStrings__PlatformMigrations` | Only with migrate-on-startup: the owner role. Without it, migrations use `Platform`, which fails for `observability_app` (it can't create tables). |
| `Database__ApplyMigrationsOnStartup` | `true` in Development and Compose only. Production applies the script below. |

- Never grant table privileges by hand: they are part of the migrations, and an integration test checks them.
- Keep the owner's credentials (and any superuser's) away from the running application in production; use the owner only to apply migrations. As the owner of the tables, it can disable or drop the append-only triggers on `audit_log` and `incident_status_changes` (ARCHITECTURE section 6.4). To keep a record of such schema changes, set `log_statement = 'ddl'` on the server.

### 1.2 Applying migrations in production

1. Generate the idempotent script: `powershell -File properties/scripts/migrations-script.ps1` writes `artifacts/migrations/observability-schema.sql`.
2. Apply it as the owner: `psql "host=<host> dbname=observability user=observability" -v ON_ERROR_STOP=1 -f artifacts/migrations/observability-schema.sql`. Each migration runs only if it isn't applied yet, so the same script works for an empty database and for any older version, and can be run again safely.
3. Start or restart the API. `/health/ready` returns `200` only when the schema has no pending migration; until then it returns `503`.

**Migration notes.** Most migrations are quick. These ones need a quiet window:

| Migration (checkpoint) | What happens | Measured |
|---|---|---|
| `EventSearchIndexes` (CP-05) | Adds the stored column `events.duration_sort`, which **rewrites the whole `events` table under an exclusive lock**, then builds three indexes. Ingestion requests and searches wait until it finishes; sources that time out retry, and their retries are stored once (duplicates are safe). | 71 s for 1,000,000 events on the main dev PC (Docker Desktop, 2 CPUs) |
| `HourlyEventCounts` (CP-10) | Counts all stored events once into two new tables. Ingestion waits until it commits; searches go on. | 69 s for 10,000,000 events, including an index that is now part of the next one |
| `CoveringSearchIndexes` (CP-10) | Rebuilds six indexes of `events`. **Searches and ingestion wait** until it commits. Needs free disk space of about half the size of `events` with its indexes. | about 4 minutes for 10,000,000 events, index by index |

### 1.3 Development database (Docker Compose)

- `properties/docker/postgres/init/01-create-databases.sh` creates both roles, the `observability` database and Keycloak's database, but **only when the data volume is created**. After that script changes (Step 2 added `observability_app`), recreate the volume. This deletes the development data, including Keycloak's, which is imported again from the realm file:
  ```powershell
  powershell -File properties/scripts/setup-dev.ps1      # adds new keys to properties/docker/.env, refreshes user-secrets
  docker compose -f properties/docker/compose.yaml down -v
  docker compose -f properties/docker/compose.yaml up -d --build --wait
  ```
- Symptom of an old volume: the API container doesn't become healthy, and its log shows `role "observability_app" does not exist`.
- The same goes for the **Keycloak dev realm**: Keycloak imports `realm-observability.dev.json` only while the realm doesn't exist. After the realm file changes (Step 3 added the MFA flows, the `platform-admins` group and fixed user IDs), recreate the volume as above, or delete the `observability` realm in the Keycloak admin console and restart Keycloak. Symptom of an old realm: people can sign in, but `GET /api/v1/me` shows no roles and admins are never asked for a one-time code.
- `dotnet run --project src/ObservabilityPlatform.Api` on the host uses the same database through user-secrets (`ConnectionStrings:Platform` and `ConnectionStrings:PlatformMigrations`, set by `setup-dev.ps1`).
- **Realistic data:** `powershell -File properties/scripts/seed.ps1 [-Events 100000] [-Days 30]` adds generated events from three seed sources (TESTING §8, D-049). It is for development databases only: it writes as the owner and bypasses ingestion.

## 2. Authentication and the first administrator

### 2.1 People's tokens (D-001, D-041)

| Setting | Value |
|---|---|
| `Authentication__Authority` | Required. The realm URL exactly as it appears in the tokens' `iss`, e.g. `https://id.example.com/realms/observability`. |
| `Authentication__MetadataAddress` | Optional. Where the API reads the OIDC metadata and signing keys when that differs from the authority, e.g. an internal address: `http://keycloak:8080/realms/observability/.well-known/openid-configuration`. |
| `Authentication__RequireHttpsMetadata` | `true` by default: the authority and metadata address must then be `https`. Set `false` only when the metadata is read over a trusted private network (Docker Compose, the E2E stack). |
| `Authentication__Audience` | `observability-api` (default). Keycloak adds it to tokens through the realm's audience mapper. |
| `Authentication__ClockSkew` | `00:00:30` (default and maximum). |
| `Authentication__Mfa__AcceptedAmrValues__0..n` | Which `amr` values prove a second factor (default `otp`, `mfa`, `hwk`). |
| `Authentication__Mfa__AcceptedAcrValues__0..n` | Optional `acr` values that also count as a second factor (default none). |

- The API starts only with valid settings (missing authority, an `http` authority while HTTPS is required, clock skew over 30 s, or no MFA value at all stop it with a clear message).
- **Keycloak realm, production:** start from `properties/docker/keycloak/realm-observability.dev.json` but **remove the dev users and the `observability-e2e` client**, set real redirect URIs and web origins on `observability-web`, and keep the `browser with mfa` flow, the `mfa-required` role on the `platform-admins` group, and the `amr` mappers (D-037). Put every administrator in `platform-admins`. Leave `otpPolicyCodeReusable` at `false` (the dev realm allows reuse only so the E2E tests can sign in twice within 30 seconds).
- **Docker Compose:** tokens carry the browser-facing issuer `http://localhost:<KEYCLOAK_PORT>/realms/observability`, and the API reads the keys over the Compose network (`MetadataAddress`); Keycloak's `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` makes the metadata it serves on `keycloak:8080` point back to that address. `dotnet run` on the host uses the user-secret `Authentication:Authority` that `setup-dev.ps1` sets from `KEYCLOAK_PORT`.

### 2.2 The first SuperAdministrator and initial roles (D-039)

| Setting | Value |
|---|---|
| `Bootstrap__SuperAdministratorSubject` | The `sub` of the person who becomes SuperAdministrator when they sign in, **only while no active SuperAdministrator exists**. In Keycloak, the user's ID. |
| `Bootstrap__Users__<n>__Subject`, `__Roles__<m>`, `__AllSources`, `__SourceIds__<m>` | Optional initial roles and source scope, applied when that person signs in for the first time. Later changes go through user administration (`/api/v1/admin/users`). |

1. Create the person in Keycloak, add them to `platform-admins`, and let them set up OTP.
2. Set `Bootstrap__SuperAdministratorSubject` to their user ID and restart the API.
3. They sign in; the grant is audited as `bootstrap.super_administrator_applied`. The setting can stay: it does nothing while an active SuperAdministrator exists, and it restores access if every SuperAdministrator is ever disabled.

- People not listed get no roles: they can sign in and call `GET /api/v1/me`, nothing else.
- Development (`appsettings.Development.json`) and the E2E stack give the dev realm's users their roles (`e2e-operator` Operator, `e2e-auditor` Auditor, `e2e-admin` and `e2e-admin-nootp` Administrator, `e2e-superadmin` SuperAdministrator). `e2e-newcomer` has none, to try user administration.

### 2.3 Security records and key usage (D-040)

- Refused requests are written to `audit_log` by a background service every 10 seconds, one row per minute and group with `occurrence_count`, and everything left at shutdown. A crash can lose the counts of the last minute or so; the audit of changes is not affected.
- Warning `111` ("Writing security audit rows or key usage failed") means the database refused the write; the data stays in memory and the next run retries.

### 2.4 Behind a reverse proxy (D-063)

The API speaks plain HTTP and expects a reverse proxy in front of it that terminates TLS. The production stack (§6) brings Traefik, configured as described here; the settings below are for another proxy (nginx, Caddy, a cloud load balancer).

| Setting | Default | Meaning |
|---|---|---|
| `ReverseProxy__KnownProxies__0..n` | none | IP addresses of the proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` are believed |
| `ReverseProxy__KnownNetworks__0..n` | none | The same for whole networks, e.g. `172.18.0.0/16` |
| `ReverseProxy__ForwardLimit` | `1` | How many proxies stand in a row (1 to 10) |
| `AllowedHosts` | `*` | Set it to the public host name, e.g. `observability.example.com`; other `Host` values then get `400`. Health probes and smoke checks must use that name too, or list theirs as well, separated by `;` |
| `RequestLimits__Timeout` | `00:00:30` | How long a request may take (1 s to 10 min) before it gets `504` |
| `RateLimits__People__TokenLimit`, `__TokensPerPeriod`, `__ReplenishmentPeriod` | `40`, `10`, `00:00:01` | Requests per signed-in person: burst, and how many come back every period |

The proxy must:
1. Redirect HTTP to HTTPS, and offer TLS 1.2 or newer.
2. Append the client's address to `X-Forwarded-For` and set `X-Forwarded-Proto`. Without the settings above, security records show the proxy's address for everyone, and browsers don't get `Strict-Transport-Security`.
3. Limit requests per client address. The API's own limits apply to known people and sources; floods without valid credentials are the proxy's job.
4. Allow bodies of 5 MiB for ingestion (§3.1) and wait longer than `RequestLimits__Timeout` for an answer, e.g. 40 s.

Don't publish the API's own port to the internet. A database command stops after 30 s (Npgsql's default); when `RequestLimits__Timeout` is longer than that, add `Command Timeout=<seconds>` to the connection string.

### 2.5 Secrets

- Pass secrets (connection strings, with their passwords) as environment variables or from a secret store. Never put them into `appsettings.json`, an image or the repository.
- Give each environment its own passwords, and change them when someone who knew them leaves. Reporting applications' keys are created and revoked in the platform; the platform can't show a key again.
- Startup errors name the broken setting but never quote a connection string.

## 3. Event ingestion

### 3.1 Limits and settings (ARCHITECTURE §9.5)

| Setting | Default | Meaning |
|---|---|---|
| `RequestLimits:MaxBodyBytes` | `65536` | Largest request body for every endpoint without its own limit (D-044) |
| `RequestLimits:MaxIngestionBodyBytes` | `5242880` | Largest body for `POST /api/v1/ingest/events` |
| `RateLimits:Ingestion:TokenLimit` | `40` | Burst per source (D-045) |
| `RateLimits:Ingestion:TokensPerPeriod` | `20` | Requests a source gets back every period |
| `RateLimits:Ingestion:ReplenishmentPeriod` | `00:00:01` | The period (at most one day) |
| `Ingestion:MaxFutureSkew` | `00:05:00` | How far in the future `occurredAt` may be (0 to 1 day) |
| `Ingestion:MaxAge` | `7.00:00:00` | How far in the past `occurredAt` may be (up to 366 days) |
| `Ingestion:SensitiveAttributeNames:N` | none | Extra attribute names whose values are always redacted (matched by part, ignoring case and `_ - .`) |
| `Ingestion:AllowedAttributeNames:N` | none | When set, only these attributes are stored; the others are dropped with a warning |

- Body sizes must be between 1 KiB and 100 MiB. The API refuses to start with an invalid value in any of these sections.
- Rate limits are counted per API instance. With several instances behind a load balancer, a source gets that many requests per instance.
- Behind a reverse proxy, keep the proxy's own body limit at least `MaxIngestionBodyBytes`, or sources get the proxy's error instead of the API's `413`.

### 3.2 Logs

- Information `1010`, one line per submission: the source ID and the counts (received, accepted, duplicates, rejected). Payloads, event IDs and keys are never logged.
- Warning `120`: a deadlock or serialization failure aborted the insert, and it is being retried (at most 3 attempts). Occasional lines are harmless; many mean heavy contention on the same events.
- Rate-limited requests are recorded as `security.rate_limited` in the audit log (§2.3), one row per source and minute.

### 3.3 Smoke source

The smoke test's ingestion round trip (TESTING.md §2.1) needs a source set aside for it:
1. Register a source named, for example, `Smoke checks`, and create a key for it (shown once).
2. Give the key to the smoke run as `SMOKE_INGEST_KEY` (with `SMOKE_BASE_URL`). Each run stores one event in environment `smoke`.
3. Without `SMOKE_INGEST_KEY`, that test is skipped and the smoke run stays read-only.
4. To also check that a reported event can be found and opened (since Step 5), create a **smoke user**: an Operator whose source access is only the smoke source (`PUT /api/v1/admin/users/{id}/roles` and `…/source-access` after its first sign-in). Sign it in just before the run and pass its access token as `SMOKE_ACCESS_TOKEN`. The smoke tests never sign in with a password (D-052). Without the token, the read-back test is skipped.
5. Smoke data is easy to find and filter out: environment `smoke`, event IDs starting with `smoke-`.

## 4. Summary metrics

| Setting | Default | Meaning |
|---|---|---|
| `Metrics:CacheSeconds` | `30` | How long a computed summary is reused for the same period, scope and sources (1–3,600). The API refuses to start with another value. |

- Each API instance keeps its own in-memory cache (D-058). A summary can be up to `CacheSeconds` old; its `generatedAt` and `fromCache` say so, and `refresh=true` computes it again.
- Whole hours come from hourly counts that triggers on `events` keep exact (D-067), so the time hardly depends on the number of events (measured: ARCHITECTURE §7.6). Never disable these triggers or load events with `session_replication_role = replica`: the counts would no longer match. If it happened, rebuild both tables as the owner, in one transaction that locks `events`, with the two `INSERT … SELECT` statements of the migration `HourlyEventCounts` after emptying them.

## 5. Retention and cleanup

Periods, legal holds and the monthly procedure are in [DATA-RETENTION.md](DATA-RETENTION.md). In short: copy `properties/scripts/retention-cleanup.sql`, fill in who approved it and any holds, run it as the database owner to see the numbers, then change its last line to `COMMIT` and run it again. Nothing is removed unless someone does this.

## 6. Production on one server (D-065)

`properties/docker/production/` holds a complete stack for one Linux VM: Traefik (TLS, the only published service), the API, Keycloak and PostgreSQL 18.

### 6.1 What you need

- A Linux VM with Docker Engine and Docker Compose v2: 2 CPUs and 4 GB of memory to start, 4 CPUs and 8 GB for millions of events a month. About 0.7 GB of disk per million events, plus room for backups.
- Two DNS names that point to it: one for the API (`observability.example.com`) and one for signing in (`id.example.com`). Ports 80 and 443 open; nothing else.
- A container registry the VM can read, and a workstation with this repository, .NET 10 and Docker.

### 6.2 First deployment

On the workstation:

1. Build the image from a released tag and push it: `docker build -f properties/docker/Dockerfile -t <registry>/observability-platform-api:1.0.0 .`, then `docker push <registry>/observability-platform-api:1.0.0`.
2. Write the schema script: `powershell -File properties/scripts/migrations-script.ps1` (§1.2).
3. Write the realm: `powershell -File properties/scripts/production-realm.ps1 -WebOrigin https://dashboard.example.com`. It keeps the sign-in rules of the development realm and removes everything that is only for development.
4. Copy `properties/docker/postgres/`, `properties/docker/production/` and `artifacts/migrations/observability-schema.sql` to the VM, for example to `/opt/observability/`, keeping `postgres/` and `production/` side by side.

On the VM, in `/opt/observability/production`:

5. `sh init-env.sh` creates `.env` with random passwords, readable only by you. Set the image, the names, `TLS_SOURCE` and `ADMIN_NETWORKS` in it. Keep a copy of `.env` in your password store: the backups are useless without these passwords.
6. Start the database and Keycloak, then apply the schema as its owner:
   ```sh
   docker compose up -d --wait postgres keycloak
   docker compose exec -T postgres psql -q -U observability -d observability -v ON_ERROR_STOP=1 < ../observability-schema.sql
   docker compose up -d --wait
   ```
7. Open `https://<IDENTITY_HOST>/admin` from a network in `ADMIN_NETWORKS`, sign in with `KEYCLOAK_ADMIN` and its password, create a personal administrator in the `master` realm, and delete the first one.
8. In the realm `observability`, create the first person, add them to the group `platform-admins`, and copy their user ID to `SUPER_ADMINISTRATOR_SUBJECT` in `.env`. Run `docker compose up -d` again. They become SuperAdministrator at their first sign-in (§2.2).
9. Check the deployment (§6.4), and set up the daily backup (§7).

### 6.3 Certificates

| `TLS_SOURCE` | What happens |
|---|---|
| `letsencrypt` (default) | Traefik gets and renews certificates by itself. Port 443 must be reachable from the internet, and `ACME_EMAIL` set. |
| `file` | Put the certificate with its chain in `certs/tls.crt` and its key in `certs/tls.key`; both names must be in it. After replacing them: `docker compose restart proxy`. |

With a **private CA**, also put its certificate in `certs/ca.pem` and add the second file to every command: `docker compose -f compose.yaml -f compose.private-ca.yaml …` (or set `COMPOSE_FILE=compose.yaml:compose.private-ca.yaml` in `.env`). The API reads Keycloak's signing keys over HTTPS and must trust that CA.

### 6.4 Checking a deployment

`powershell -File properties/scripts/smoke.ps1 -BaseUrl https://observability.example.com` from any machine with the repository that trusts the certificate. It waits for `/health/ready` and runs the smoke tests; without credentials they only read (§3.3 adds the round trip with a smoke source). Then look at `docker compose ps` and `docker compose logs --since 10m proxy api`: the proxy must log no `ERR` line.

| Request from outside `ADMIN_NETWORKS` | Expected |
|---|---|
| `http://<PUBLIC_HOST>/api/v1/me` | `301` to HTTPS |
| `https://<PUBLIC_HOST>/api/v1/me` | `401` with `Strict-Transport-Security` |
| `https://<IDENTITY_HOST>/realms/observability/.well-known/openid-configuration` | `200`; `issuer` is `https://<IDENTITY_HOST>/realms/observability` |
| `https://<IDENTITY_HOST>/admin/` and `/realms/master/…` | `403` |

After a few refused requests, `GET /api/v1/security/activity` must show the callers' real addresses, not the proxy's.

### 6.5 Upgrading

1. Read the version's entry in [CHANGELOG.md](CHANGELOG.md), and the migration notes (§1.2) for anything that needs a quiet window.
2. Back up: `sh backup.sh` (§7).
3. Apply the new version's schema script as in §6.2 step 6. It runs only what is missing.
4. Set the new `API_IMAGE` in `.env`, run `docker compose up -d --wait`, and check the deployment (§6.4).

**Going back:** set the old `API_IMAGE` and run `docker compose up -d`. The API reports ready with a newer schema as long as the release notes say that the older version works with it. Otherwise restore the backup from step 2; events received since then are lost.

## 7. Backup and restore

`sh backup.sh` writes `observability-<time>.dump` and `keycloak-<time>.dump`, checks that each can be read, and removes the ones older than `BACKUP_KEEP_DAYS` (14 by default, at most 35 so that deleted data leaves the backups too: [DATA-RETENTION.md](DATA-RETENTION.md)). `BACKUP_DIR` chooses the folder. Run it daily, and copy the archives, **encrypted**, to another machine: they hold everything the platform stores.

```
15 3 * * * cd /opt/observability/production && sh backup.sh >> backup.log 2>&1
```

**Restoring** replaces both databases with the state of the backup. On a new server, do §6.2 up to `docker compose up -d --wait postgres` first, with the saved `.env`.

```sh
docker compose stop api keycloak
for database in observability keycloak; do
  docker compose exec -T postgres pg_restore -U postgres -d postgres --clean --if-exists --create --exit-on-error < backups/$database-<time>.dump
done
docker compose up -d --wait
```

The archives carry their owners and privileges, so nothing else needs to be set up again. Practise it now and then on another machine: a backup that was never restored is only a hope.

## 8. Rotating keys and passwords

| What | How | Interruption |
|---|---|---|
| A reporting application's key | Create a second key for the source (`POST /api/v1/admin/sources/{id}/keys`), configure it in the application, watch the new key's `lastUsedAt`, then revoke the old one. A leaked key: revoke first. | None, unless it is revoked first |
| `PLATFORM_APP_DB_PASSWORD` | `docker compose exec postgres psql -U postgres -c "\password observability_app"`, the same value in `.env`, then `docker compose up -d api` | Seconds |
| `PLATFORM_DB_PASSWORD` | `\password observability` and `.env`. Only people applying migrations use it. | None |
| `KEYCLOAK_DB_PASSWORD` | `\password keycloak`, `.env`, `docker compose up -d keycloak` | Signing in stops for about a minute; people already signed in can go on until their token ends |
| `POSTGRES_PASSWORD` | `\password postgres` and `.env` | None |
| Keycloak's signing keys | Admin console, realm `observability`, Realm settings, Keys: add a provider with a higher priority. Keycloak signs new tokens with it, and the API reads the new key when it first sees it. Remove the old provider after an hour. After a leak, remove it at once: everyone signs in again. | None |
| Certificates | §6.3 | None to seconds |

Changing `.env` alone changes no password in PostgreSQL: it reads those values only when its volume is created.
