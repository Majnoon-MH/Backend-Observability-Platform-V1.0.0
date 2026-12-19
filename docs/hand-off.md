# Front-end Hand-off: Backend Observability & Operations Platform

> **Audience:** the agent or developer building the web dashboard (spec P1) against this backend.
> **Backend status:** under construction. Check [ROADMAP.md](ROADMAP.md) → "▶ Current position" to see what exists today. Anything marked *planned* below may still change.
> **Source of truth, in order:** (1) the live OpenAPI document of a running backend that has reached the relevant checkpoint, (2) this file, (3) [ARCHITECTURE.md](ARCHITECTURE.md). If they disagree, the higher one wins. Report the mismatch in §14.

---

## 1. The product in one minute

Backend applications send **events** to the platform: completed requests, warnings, errors and exceptions. The platform:

- **stores** them safely, removing secrets before anything is saved;
- lets people **search** them by time, severity, endpoint, error category, source and correlation ID;
- **groups** repeated exceptions into **incidents**, each with a review status and a history;
- shows a **summary** for a chosen period: event counts by severity, the top 10 failing endpoints, and p95 request duration;
- lets administrators manage **who** may use it (people) and **which applications** may send data (sources), with a full **audit** trail.

It is deliberately focused. It is **not** a log explorer, a full APM suite, or a health or availability monitor (spec §3). The UI must never suggest otherwise.

Full spec: [Features.md](Features.md). The dashboard is spec item **P1**. Its screens are listed in §8.

## 2. People, roles and what they may do

There are four human roles. A person can hold several, and they add up. The backend is the authority. The UI uses `GET /api/v1/me` to decide what to show, but must still handle `403` and `404` everywhere.

| Role | Purpose | Key permissions |
|---|---|---|
| **Operator** | Investigates failures and reviews incidents | read events (with exception details), read incidents and their history, change incident status, read metrics |
| **Auditor** | Read-only reviewer | read events (exception details hidden for now, P-002), incidents, history, metrics, audit, security activity |
| **Administrator** | Manages users (non-privileged roles) and sources | read and manage users and sources, read audit and security activity, **with MFA** |
| **SuperAdministrator** | Highest level; very few people | everything, including granting admin roles and security settings, **with MFA** |

Reporting applications (sources) are **not people**. They never sign in to the UI.

**Permission catalog** (strings returned by `/me`; the backend may add more later):
`events.read`, `events.read-exception-details`, `incidents.read`, `incidents.read-history`, `incidents.change-status`, `metrics.read`, `audit.read`, `security-events.read`, `sources.read`, `sources.manage`, `users.read`, `users.manage`, `users.manage-privileged`, `settings.security.manage`.

## 3. When each API area becomes real

| Checkpoint | What you can integrate | Notes |
|---|---|---|
| **CP-01** ✅ | Local stack (`docker compose`), health endpoints, OpenAPI document, Keycloak realm with test users | **Reached 2026-12-19.** No business endpoints yet |
| **CP-03** | Sign-in, `GET /me`, permissions and MFA rules, **source administration** (sources and API keys) | Start real auth integration here |
| **CP-04** | Event ingestion (only for generating test data; the UI doesn't call it) | Use it to seed realistic data |
| **CP-05** | **Events** list, filters and details | |
| **CP-06** | **Incidents** list, details, related events, status changes and history | |
| **CP-07** | **Overview** summary metrics | |
| **CP-08** | **Users** administration, **audit** log, **security activity** | |
| **CP-10** | Contract frozen as `v1` (OpenAPI snapshot published in `docs/api/`) | Breaking changes after this need a new version |

Before a checkpoint is reached, build that area against **mocks** that follow the sketches in §10, then switch to types generated from the OpenAPI document.

## 4. Decisions that affect the front-end

| ID | Topic | Status |
|---|---|---|
| D-001 | People sign in with **OpenID Connect at Keycloak** (MFA, lockout and recovery are handled there) | Decided |
| D-002 | Incident statuses: `New`, `Reviewed`, `Muted`, `Reopened`; **changed only by people**, never automatically | Decided |
| D-007 | REST/JSON under `/api/v1`, OpenAPI 3.1, RFC 9457 errors | Decided |
| D-013 | Permission-based access, source scope, MFA for admin permissions, `404` for out-of-scope records | Decided |
| D-019 | Offset paging (`page`, `pageSize`) with `totalCount` | Decided |
| **P-006** | **Token handling in the browser:** BFF with cookies (Recommended · Cleanest) or browser-only front-end with PKCE and tokens in memory (Fastest) | **Open: ask the user before building auth** |
| **P-007** | **Where the front-end code lives:** separate repository (Recommended · Cleanest) or `src/web/` in this repository (Fastest) | **Open: ask the user first** |

Present open questions to the user with the **Recommended / Cleanest / Fastest** labels; this is a standing rule from the product owner.

## 5. Authentication

- **Provider:** Keycloak, realm **`observability`**. Locally, the issuer is `http://localhost:8081/realms/observability` (verified at CP-01) and discovery is at `{issuer}/.well-known/openid-configuration`.
- **Client for the UI:** `observability-web`, a **public** client using **Authorization Code + PKCE (S256)**. Allowed local redirect and web origins are `http://localhost:5173` and `http://localhost:3000`. Tell the backend agent if you need another origin (§14).
- **Audience:** access tokens include `aud = observability-api`. The API rejects tokens without it.
- **Calling the API:** `Authorization: Bearer <access token>`. Tokens are short-lived (about 5 minutes), so refresh them silently.
- **Sign-out:** use the OIDC end-session endpoint (`end_session_endpoint` from discovery) with `id_token_hint` and a registered `post_logout_redirect_uri`, and drop all tokens.
- **MFA and step-up:** admin permissions require an MFA-authenticated token. If the API returns **`403` with `code = "mfa-required"`**, start a new sign-in that requests a higher authentication level (`acr_values`; the exact value is finalized at CP-03), then retry.
- **Disabled accounts:** `403` with `code = "account-disabled"`. Show a dedicated "your access has been disabled" page and sign the user out.
- **Token safety, if P-006 goes browser-only:** keep tokens **in memory only** (never in `localStorage` or `sessionStorage`), use a strict CSP, never log tokens, and never put tokens in URLs. With a BFF, the BFF holds the tokens server-side, and the browser gets an HttpOnly, Secure, SameSite cookie plus CSRF protection.
- **What the UI must not do:** manage users through the Keycloak Admin API. User, role and source management goes through the platform's own admin endpoints, which also write the audit trail.

## 6. API conventions (binding)

| Topic | Convention |
|---|---|
| Base URL | `http://localhost:8080/api/v1` locally (the server has answered on `:8080` since CP-01; the first `/api/v1` endpoints arrive at CP-03) |
| JSON | camelCase properties; `null` fields may be omitted |
| Enums | PascalCase strings (`"Critical"`, `"Reviewed"`); query values are case-insensitive |
| Time | ISO-8601 UTC (`2026-12-19T10:15:30.123Z`). **Show local time with the time zone visible.** Periods are half-open `[from, to)` |
| Durations | milliseconds, `durationMs` / `p95Ms` (numbers) |
| IDs | UUID strings. Treat them as opaque, never parse them |
| Paging | `?page=1&pageSize=50` (max 200; `page × pageSize ≤ 10,000`) returns `{ items, page, pageSize, totalCount, totalPages }` |
| Errors | RFC 9457 ProblemDetails: `type` (`urn:observability:problem:<code>`), **`code`**, `title`, `status`, `detail`, `traceId`, `correlationId`, and `errors: { field: [messages] }` for validation |
| Correlation | Every response carries `X-Correlation-ID`. Show `traceId` and `correlationId` on error screens ("quote this to support") |
| Rate limits | `429` with `Retry-After` (seconds). Back off; don't retry in a loop |
| Concurrency | Incident status changes send `expectedVersion`. A `409` with `concurrency-conflict` means someone else changed it first: reload and let the user retry |
| Out of scope | Records outside your access return **`404`**, not `403`. Say "not found or you don't have access" |

**Error code → UI behavior**

| `code` | Typical status | UI behavior |
|---|---|---|
| `validation-failed` | 400 | Show `errors[field]` next to the matching inputs |
| `bad-request` | 400 | Generic "the request was invalid" with `detail` |
| `unauthorized` | 401 | Token missing or expired: refresh, or send to sign-in |
| `forbidden` | 403 | Hide or disable the action; explain that permission is missing |
| `mfa-required` | 403 | Step-up sign-in (§5) |
| `account-disabled` | 403 | Access-disabled page, then sign out |
| `not-found` | 404 | "Not found or you don't have access" |
| `conflict` | 409 | The request clashes with existing data (for example, a source name already in use): show `detail` |
| `concurrency-conflict` | 409 | Reload the record and show what changed |
| `invalid-status-transition` | 409 | Reload; only offer allowed transitions (§9) |
| `payload-too-large`, `unsupported-media-type`, `method-not-allowed` | 413/415/405 | Treat as a front-end bug: log it with the `traceId` |
| `rate-limited` | 429 | Wait `Retry-After`, then retry once |
| `internal-error`, `service-unavailable` | 500/503 | Generic error with `traceId`; never show raw details |

## 7. Permissions → UI

- Build navigation and actions from `GET /me` → `permissions`: hide what the user can never use, disable with a tooltip what is temporarily unavailable.
- `events.read-exception-details` missing: event details come **without** `exception.message` and `exception.stackTrace`. Show "Exception details hidden: requires permission".
- `incidents.change-status` missing: show status and history read-only.
- Admin screens need their `*.read` permission to view and `*.manage` to act. Expect `mfa-required` on admin actions.
- **Never** treat hidden UI as security. The backend checks every request.

## 8. Screens (spec P1) → endpoints

| Screen | Endpoints (planned) | Permission | Checkpoint |
|---|---|---|---|
| Sign-in, profile, sign-out | OIDC + `GET /me` | any signed-in user | CP-03 |
| **Overview** | `GET /metrics/summary` | `metrics.read` | CP-07 |
| **Events** list | `GET /events` | `events.read` | CP-05 |
| **Event details** | `GET /events/{id}` | `events.read` (+ details permission) | CP-05 |
| **Incidents** list | `GET /incidents` | `incidents.read` | CP-06 |
| **Incident details** | `GET /incidents/{id}`, `GET /incidents/{id}/events`, `GET /incidents/{id}/history`, `POST /incidents/{id}/status-changes` | `incidents.read` / `incidents.read-history` / `incidents.change-status` | CP-06 |
| Admin: **Sources** | `GET/POST /admin/sources`, `GET /admin/sources/{id}`, `POST …/disable` `…/enable` `…/revoke`, `POST …/keys`, `POST …/keys/{keyId}/revoke` | `sources.read` / `sources.manage` | CP-03 |
| Admin: **Users** | `GET /admin/users`, `GET /admin/users/{id}`, `PUT …/roles`, `PUT …/source-access`, `POST …/disable` `…/enable` | `users.read` / `users.manage` (`users.manage-privileged` for admin roles) | CP-08 |
| Admin: **Audit** | `GET /audit` | `audit.read` | CP-08 |
| Admin: **Security activity** | `GET /security/activity` | `security-events.read` | CP-08 |

## 9. Product rules the UI must reflect

**Events (F2, F3)**
- The default period is the **last 24 hours** and the sort is **newest first**. The maximum period is **30 days**, so the date picker must not allow more. Always show the **total count** and the effective period, which the API echoes back.
- Filters: period, severity (multi), endpoint, error category (multi), source (multi), correlation ID. Sort: `newest` or `longest` (slowest requests first).
- Clicking a correlation ID should filter to that correlation ID ("related activity").
- Values may contain **`[REDACTED]`**, and `redactionCount > 0` means secrets were removed. Show the values as they are, with a short explanation. There is no "unmask".
- Text may contain **`�`** (U+FFFD) where a source sent a character that can't be stored, such as U+0000 (backend D-033). Show it as is.
- **Endpoints are normalized templates**, never raw URLs: `POST /api/orders/{id}` (method uppercased, path segments lowercased except existing `{placeholders}`, IDs and tokens replaced by `{id}`, query string and host removed), or an operation name such as `job:send-invoices`, kept as sent except that runs of whitespace are collapsed and a query string is removed. Filter and group by the exact stored value.
- **Attribute values are always strings** (backend D-032), even when a source sent a number or a boolean (`"42"`, `"true"`). At most 32 per event.

**Incidents (F4, F5, D-002)**
- Show title, exception type, endpoint, source, severity (the **highest ever seen**), first seen, last seen, occurrence count, status, and for reviewed incidents **"N occurrences since review"** (`occurrencesSinceReview`, `lastReviewedAt`).
- Allowed status changes. Only offer these:

  | Current | Can change to |
  |---|---|
  | New | Reviewed, Muted |
  | Reviewed | Muted, Reopened |
  | Muted | Reviewed, Reopened |
  | Reopened | Reviewed, Muted |

- A status change may include an optional note (max 1,000 characters) and must send `expectedVersion`.
- Wording (spec §10): **Reviewed ≠ fixed** ("someone reviewed it"); **Muted ≠ deleted** (still visible and filterable); **Reopened** = needs attention again. Grouping is **not proof of a shared root cause**, so always offer a path to the individual events.
- The history shows from, to, when, who (if known) and the note. It is append-only.

**Overview (F6)**
- Always show the **exact period** the numbers cover, plus "generated at …" and whether the result came from the cache (`fromCache`). The **Refresh** button calls with `refresh=true`.
- Show `p95Ms` together with its `sampleSize` ("p95 of N requests"). With 0 samples, show "no request durations in this period", not 0 ms.
- Never label it as "health" or "availability". Every number links to the matching filtered events or incidents.

**Administration (F7, F8, Workflow D)**
- A new API key is shown **once** in the response to `POST …/keys`. Display it with a copy button and a clear "you won't see it again" warning, and never store it.
- Disabling, revoking and role changes are sensitive. Use confirmation dialogs; the backend audits them.
- Only a SuperAdministrator may grant or remove Administrator or SuperAdministrator. Nobody can change their own roles. The last SuperAdministrator can't be removed (the API returns `409`).
- **Source names** are 1 to 100 characters: ASCII letters and digits, space, `.`, `_` and `-`, starting with a letter or digit (surrounding spaces are trimmed and inner runs of spaces collapsed). They are **unique ignoring case**: `Orders API` and `orders api` can't both exist (a duplicate returns `409`). Descriptions are up to 500 characters, key labels up to 100. A source has at most 10 usable keys at a time.

## 10. Payload sketches (planned, used for mocks)

```jsonc
// GET /api/v1/me
{ "id": "0193…", "displayName": "Dana Operator", "email": "dana@example.com",
  "roles": ["Operator"],
  "permissions": ["events.read", "events.read-exception-details", "incidents.read", "incidents.read-history", "incidents.change-status", "metrics.read"],
  "sourceScope": { "allSources": false, "sourceIds": ["0193…"] },
  "mfaAuthenticated": false }

// GET /api/v1/events?from=…&to=…&severity=Error&severity=Critical&page=1&pageSize=50
{ "period": { "from": "2026-12-18T10:00:00Z", "to": "2026-12-19T10:00:00Z" },
  "items": [ { "id": "0193…", "eventId": "9f1c…", "sourceId": "0193…", "sourceName": "orders-api",
               "occurredAt": "2026-12-19T09:58:01.120Z", "receivedAt": "2026-12-19T09:58:01.410Z",
               "severity": "Error", "environment": "production", "endpoint": "POST /api/orders",
               "httpStatus": 500, "durationMs": 812.4, "message": "Order creation failed",
               "errorCategory": "Database", "correlationId": "c0a8…", "incidentId": "0193…",
               "hasException": true, "redactionCount": 0 } ],
  "page": 1, "pageSize": 50, "totalCount": 1234, "totalPages": 25 }

// GET /api/v1/events/{id}: the list item fields plus:
{ "exception": { "type": "Npgsql.PostgresException", "location": "Orders.OrderService.CreateAsync",
                 "message": "…", "stackTrace": "…" },   // message and stackTrace only with the details permission
  "exceptionDetailsHidden": false,
  "attributes": { "release": "2026.12.3", "region": "eu-1" } }

// GET /api/v1/incidents (items)
{ "id": "0193…", "title": "PostgresException at Orders.OrderService.CreateAsync (POST /api/orders)",
  "sourceId": "0193…", "sourceName": "orders-api", "environment": "production",
  "exceptionType": "Npgsql.PostgresException", "location": "Orders.OrderService.CreateAsync",
  "endpoint": "POST /api/orders", "severity": "Critical", "status": "Reviewed", "statusVersion": 3,
  "firstSeenAt": "…", "lastSeenAt": "…", "occurrenceCount": 1840,
  "lastReviewedAt": "…", "occurrencesSinceReview": 37 }

// POST /api/v1/incidents/{id}/status-changes
{ "status": "Muted", "note": "Known issue, fix scheduled", "expectedVersion": 3 }   // returns the updated incident

// GET /api/v1/incidents/{id}/history (items)
{ "id": "0193…", "fromStatus": "New", "toStatus": "Reviewed", "changedAt": "…",
  "changedBy": { "userId": "0193…", "displayName": "Dana Operator" }, "note": null }

// GET /api/v1/metrics/summary?from=…&to=…
{ "period": { "from": "…", "to": "…" }, "generatedAt": "…", "fromCache": false,
  "eventsBySeverity": { "Information": 9120, "Warning": 310, "Error": 95, "Critical": 4 },
  "topFailingEndpoints": [ { "endpoint": "POST /api/orders", "errorCount": 61 } ],
  "requestDuration": { "p95Ms": 812.5, "sampleSize": 10342 } }

// POST /api/v1/admin/sources/{id}/keys  (shown once)
{ "keyId": "k7Q2…", "apiKey": "obs_k7Q2…_…", "label": "orders-api prod", "expiresAt": null }

// ProblemDetails
{ "type": "urn:observability:problem:validation-failed", "code": "validation-failed",
  "title": "One or more validation errors occurred.", "status": 400,
  "errors": { "to": ["The period cannot exceed 30 days."] },
  "traceId": "00-…", "correlationId": "…" }
```

**Enum values**
- `Severity`: `Information`, `Warning`, `Error`, `Critical`
- `ErrorCategory`: `Validation`, `Database`, `Timeout`, `ExternalService`, `Authentication`, `Authorization`, `NotFound`, `Conflict`, `RateLimited`, `Internal`, `Other`
- `IncidentStatus`: `New`, `Reviewed`, `Muted`, `Reopened`
- `SourceStatus`: `Active`, `Disabled`, `Revoked`
- `UserStatus`: `Active`, `Disabled`
- `Role`: `Operator`, `Auditor`, `Administrator`, `SuperAdministrator`
- `AuditCategory`: `Incident`, `Administration`, `Security`
- `ActorType`: `User`, `Source`, `System`, `Anonymous`

## 11. Local development environment (available since CP-01)

```powershell
powershell -File properties/scripts/setup-dev.ps1                      # once: hooks, tools, .env with random dev passwords
docker compose -f properties/docker/compose.yaml up -d --build --wait  # API + PostgreSQL + Keycloak, returns when healthy
docker compose -f properties/docker/compose.yaml down                  # stop (data is kept in a volume)
```

- **Since CP-02 the database setup changed** (the API now connects with a least-privilege role). If your stack was created before CP-02, run `setup-dev.ps1` again (it adds the new password to `.env`), then recreate the volume once: `docker compose -f properties/docker/compose.yaml down -v`, then `up -d --build --wait`. This deletes local dev data, which is only test data. Symptom of an old volume: the `api` container never becomes healthy.

| Service | URL |
|---|---|
| API | `http://localhost:8080` (health at `/health/ready`) |
| OpenAPI document / UI (Development) | `http://localhost:8080/openapi/v1.json` / `http://localhost:8080/scalar` |
| Keycloak | `http://localhost:8081` (realm `observability`) |

- **Dev test users** (dev realm only, never valid anywhere else): `e2e-operator`, `e2e-auditor`, `e2e-admin`, `e2e-superadmin`. Their passwords are in `properties/docker/keycloak/realm-observability.dev.json`. Platform roles for them are seeded by the backend's development seeding (CP-03); roles live in the platform, not in Keycloak.
- **CORS:** the API allows `http://localhost:5173` and `http://localhost:3000` in development (config `Cors:AllowedOrigins`).
- **Ports:** host ports are set in `properties/docker/.env` (`API_PORT`, `KEYCLOAK_PORT`, `POSTGRES_PORT`). On some Windows PCs the OS reserves port ranges, so binding fails with "forbidden by its access permissions" (backend issue IS-007). On the main dev PC, **5173 is currently reserved**, so run the dev server on **3000**, which is also registered in Keycloak and CORS. If you need another origin, ask in §14.
- **Test data:** from CP-04 on, create a source and key through the admin API and post events to `/api/v1/ingest/events`, or use the backend's seed script (Step 5).

## 12. Working agreement between the agents

1. The backend agent updates **§13** in the same push as any API contract change (enforced by the docs-sync rule).
2. The front-end agent records its needs in **§14**, or, if it works in another repository, gives them to the user to forward. The backend agent reviews §14 at the start of each session.
3. Never treat a planned endpoint as working. Mock it until its checkpoint is reached (spec rule 10).
4. No direct database access, and no Keycloak Admin API calls from the UI.
5. Ask the user about P-006 and P-007, with labels, before building auth or creating the repository.

## 13. Contract change log (backend → front-end)

| Date | Checkpoint | Change |
|---|---|---|
| 2026-12-19 | CP-00 | Initial planned contract (this document) |
| 2026-12-19 | CP-01 | Error table: added the generic `conflict` code (409), which was defined but missing from the table. A unit test now keeps this table in sync with the API's error codes. |
| 2026-12-19 | CP-01 | CP-01 reached: the local stack (§11), health endpoints, the OpenAPI document (Development) and the Keycloak realm are real and tested; the issuer is verified as `http://localhost:8081/realms/observability`. Note on reserved ports added to §11. No endpoint contract changed. |
| 2026-12-19 | CP-02 | Domain model and database exist; still no business endpoint. Data rules now fixed and tested, added to §9: endpoints are normalized templates, attribute values are always strings, `�` may replace characters that can't be stored, source-name rules (unique ignoring case). §11: the local database must be recreated once (`down -v`) after updating to CP-02. `/health/ready` now also returns `503` while the database schema isn't up to date. |

## 14. Open requests (front-end → backend)

| Date | Request | Status |
|---|---|---|
| — | — | — |
