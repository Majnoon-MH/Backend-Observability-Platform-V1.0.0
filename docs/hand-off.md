# Front-end Hand-off: Backend Observability & Operations Platform

> **Audience:** the agent or developer building the web dashboard (spec P1) against this backend.
> **Backend status:** the MVP is complete (`v1.0.0`, CP-10). Every endpoint below is real and tested, and the contract is frozen as `v1`.
> **Source of truth, in order:** (1) [`docs/api/openapi.json`](api/openapi.json), which a test keeps equal to what the API serves, (2) this file, (3) [ARCHITECTURE.md](ARCHITECTURE.md). If they disagree, the higher one wins. Report the mismatch in §14.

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
| **Auditor** | Read-only reviewer | read events (exception details hidden, D-036), incidents, history, metrics, audit, security activity |
| **Administrator** | Manages users (non-privileged roles) and sources | read users and sources, read audit and security activity; **managing** users and sources needs **MFA** |
| **SuperAdministrator** | Highest level; very few people | everything, including granting admin roles and security settings; managing needs **MFA** |

Reporting applications (sources) are **not people**. They never sign in to the UI.

**Permission catalog** (strings returned by `/me`; the backend may add more later):
`events.read`, `events.read-exception-details`, `incidents.read`, `incidents.read-history`, `incidents.change-status`, `metrics.read`, `audit.read`, `security-events.read`, `sources.read`, `sources.manage`, `users.read`, `users.manage`, `users.manage-privileged`, `settings.security.manage`.

## 3. When each API area becomes real

| Checkpoint | What you can integrate | Notes |
|---|---|---|
| **CP-01** ✅ | Local stack (`docker compose`), health endpoints, OpenAPI document, Keycloak realm with test users | **Reached 2026-12-19.** No business endpoints yet |
| **CP-03** ✅ | Sign-in, `GET /me`, permissions and MFA rules, **source administration** (sources and API keys) | **Reached 2026-12-19.** Start real auth integration here |
| **CP-04** ✅ | Event ingestion (only for generating test data; the UI doesn't call it) | **Reached 2026-12-19.** Use it to seed realistic data (§11) |
| **CP-05** ✅ | **Events** list, filters and details | **Reached 2026-12-20.** Real data from the seed script (§11) |
| **CP-06** ✅ | **Incidents** list, details, related events, status changes and history | **Reached 2026-12-20.** The seed script creates incidents too (§11) |
| **CP-07** ✅ | **Overview** summary metrics | **Reached 2026-12-20** |
| **CP-08** ✅ | **Users** administration, **audit** log, **security activity** | **Reached 2026-12-22** |
| **CP-10** ✅ | Contract frozen as `v1`: [`docs/api/openapi.json`](api/openapi.json) | **Reached 2026-12-22.** `v1` may gain endpoints and optional fields; anything else needs a new version |

Generate your types from `docs/api/openapi.json` (no running backend needed), for example with `openapi-typescript`. Ignore fields you don't know, because `v1` may add some.

## 4. Decisions that affect the front-end

| ID | Topic | Status |
|---|---|---|
| D-001 | People sign in with **OpenID Connect at Keycloak** (MFA, lockout and recovery are handled there) | Decided |
| D-002 | Incident statuses: `New`, `Reviewed`, `Muted`, `Reopened`; **changed only by people**, never automatically | Decided |
| D-007 | REST/JSON under `/api/v1`, OpenAPI 3.1, RFC 9457 errors | Decided |
| D-013 | Permission-based access, source scope, MFA for admin permissions, `404` for out-of-scope records | Decided |
| D-019 | Offset paging (`page`, `pageSize`) with `totalCount` | Decided |
| D-036 | Auditors don't see exception messages and stack traces | Decided |
| D-037 | A multi-factor sign-in is recognized from the token's `amr` claim; Keycloak asks `platform-admins` members for a one-time code. No `acr_values` step-up | Decided |
| D-039 | The first SuperAdministrator and initial roles come from backend configuration; everyone else starts with no roles | Decided |
| D-048 | Event search: strict ISO times with an offset (`+` as `%2B`), repeated parameters for several values, exact normalized endpoint, every invalid value explained per parameter | Decided |
| D-051 | Event totals stop at 10,000 (`totalCountCapped`); show "10,000+" | Decided |
| D-053 | `GET /me/sources` gives the source picker's choices (the user's own sources) | Decided |
| D-055 | Incident list filters and orders, `allowedNextStatuses`, `expectedVersion` with `409` answers, history newest first | Decided |
| D-056 | Response times are UTC written as `+00:00`; parse them as ISO-8601 | Decided |
| D-057 | Summary metrics: default period ends at the next whole minute, zero-filled severities, top 10 failing endpoints, p95 with sample size | Decided |
| D-059 | Failed sign-ins at Keycloak are not in the security view; they stay in Keycloak | Decided |
| D-060 | User administration: whole sets with `PUT`, only a SuperAdministrator changes admins, nobody changes themselves, one SuperAdministrator always stays | Decided |
| D-061 | Audit and security views: period of at most 30 days, newest first, totals capped at 10,000; security numbers count requests | Decided |
| **P-006** | **Token handling in the browser:** BFF with cookies (Recommended · Cleanest) or browser-only front-end with PKCE and tokens in memory (Fastest) | **Open: ask the user before building auth** |
| **P-007** | **Where the front-end code lives:** separate repository (Recommended · Cleanest) or `src/web/` in this repository (Fastest) | **Open: ask the user first** |

Present open questions to the user with the **Recommended / Cleanest / Fastest** labels; this is a standing rule from the product owner.

## 5. Authentication

- **Provider:** Keycloak, realm **`observability`**. Locally, the issuer is `http://localhost:8081/realms/observability` (verified at CP-01) and discovery is at `{issuer}/.well-known/openid-configuration`.
- **Client for the UI:** `observability-web`, a **public** client using **Authorization Code + PKCE (S256)**. Allowed local redirect and web origins are `http://localhost:5173` and `http://localhost:3000`. Tell the backend agent if you need another origin (§14).
- **Audience:** access tokens include `aud = observability-api`. The API rejects tokens without it.
- **Calling the API:** `Authorization: Bearer <access token>`. Tokens are short-lived (about 5 minutes), so refresh them silently.
- **Sign-out:** use the OIDC end-session endpoint (`end_session_endpoint` from discovery) with `id_token_hint` and a registered `post_logout_redirect_uri`, and drop all tokens.
- **MFA (D-037):** the 🔐 permissions (`sources.manage`, `users.manage`, `users.manage-privileged`, `settings.security.manage`) need a token from a multi-factor sign-in. Keycloak asks every member of the `platform-admins` group for a one-time code (TOTP) at sign-in and records it in the token's `amr` claim; `GET /me` returns it as **`mfaAuthenticated`**. Reading needs no MFA. If the API answers **`403` with `code = "mfa-required"`**, the token came from a sign-in without a second factor: say "This action needs a sign-in with your authenticator app" and offer **Sign in again** (an authorization request with `prompt=login`), then retry. If it happens again, the account has no second factor set up: an administrator must add it to `platform-admins` in Keycloak. There is no `acr_values` step-up.
- **New people:** anyone who signs in is registered by the platform **without roles** (D-039): `GET /me` works and returns `roles: []`, `permissions: []`. Show a "you don't have access yet; ask an administrator" page.
- **Disabled accounts:** `403` with `code = "account-disabled"`. Show a dedicated "your access has been disabled" page and sign the user out.
- **Token safety, if P-006 goes browser-only:** keep tokens **in memory only** (never in `localStorage` or `sessionStorage`), use a strict CSP, never log tokens, and never put tokens in URLs. With a BFF, the BFF holds the tokens server-side, and the browser gets an HttpOnly, Secure, SameSite cookie plus CSRF protection.
- **What the UI must not do:** manage users through the Keycloak Admin API. User, role and source management goes through the platform's own admin endpoints, which also write the audit trail.

## 6. API conventions (binding)

| Topic | Convention |
|---|---|
| Base URL | `http://localhost:8080/api/v1` locally (`/me` and source administration since CP-03, events since CP-05) |
| JSON | camelCase properties; `null` fields may be omitted |
| Enums | PascalCase strings (`"Critical"`, `"Reviewed"`); query values are case-insensitive. Several values of one filter: repeat the parameter (`severity=Error&severity=Critical`) |
| Time | ISO-8601. Responses are UTC written with an offset (`2026-12-19T10:15:30.123+00:00`), so parse them as ISO-8601 instead of expecting `Z`. Requests must include an offset or `Z`, and **`+` must be sent as `%2B`** in a query string. **Show local time with the time zone visible.** Periods are half-open `[from, to)` |
| Durations | milliseconds, `durationMs` / `p95Ms` (numbers) |
| IDs | UUID strings. Treat them as opaque, never parse them |
| Paging | `?page=1&pageSize=50` (max 200; `page × pageSize ≤ 10,000`) returns `{ items, page, pageSize, totalCount, totalPages }`. Event search also returns `totalCountCapped`: when `true`, more than 10,000 events match; show "10,000+" |
| Errors | RFC 9457 ProblemDetails: `type` (`urn:observability:problem:<code>`), **`code`**, `title`, `status`, `detail`, `traceId`, `correlationId`, and `errors: { field: [messages] }` for validation |
| Correlation | Every response carries `X-Correlation-ID`. Show `traceId` and `correlationId` on error screens ("quote this to support") |
| Contract | [`docs/api/openapi.json`](api/openapi.json), frozen as `v1` since CP-10. `x-required-permission` and `x-requires-mfa` on each operation say who may call it |
| Rate limits | 10 requests per second per person, bursts of up to 40, over all endpoints together (since CP-09). Beyond that `429` with `Retry-After` (seconds). Back off; don't retry in a loop |
| Duration | A request that takes longer than 30 s is cancelled and gets `504` with `timeout` (since CP-09) |
| Body size | At most 64 KiB per request (`413 payload-too-large`); only ingestion accepts more |
| Concurrency | Incident status changes send `expectedVersion`. A `409` with `concurrency-conflict` means someone else changed it first: reload and let the user retry |
| Out of scope | Records outside your access return **`404`**, not `403`. Say "not found or you don't have access" |

**Error code → UI behavior**

| `code` | Typical status | UI behavior |
|---|---|---|
| `validation-failed` | 400 | Show `errors[field]` next to the matching inputs |
| `bad-request` | 400 | Generic "the request was invalid" with `detail` |
| `unauthorized` | 401 | Token missing, expired or invalid (the response has `WWW-Authenticate: Bearer`, without details): refresh, or send to sign-in |
| `forbidden` | 403 | Hide or disable the action; explain that permission is missing |
| `mfa-required` | 403 | Offer "Sign in again" with the second factor (§5) |
| `account-disabled` | 403 | Access-disabled page, then sign out |
| `not-found` | 404 | "Not found or you don't have access" |
| `conflict` | 409 | The request clashes with existing data (for example, a source name already in use): show `detail` |
| `concurrency-conflict` | 409 | Reload the record and show what changed |
| `invalid-status-transition` | 409 | Reload; only offer allowed transitions (§9) |
| `payload-too-large`, `unsupported-media-type`, `method-not-allowed` | 413/415/405 | Treat as a front-end bug: log it with the `traceId` |
| `rate-limited` | 429 | Wait `Retry-After`, then retry once |
| `timeout` | 504 | "This took too long": offer to try again, and suggest a shorter period for searches and the summary. After a change, reload first: it may have been saved |
| `internal-error`, `service-unavailable` | 500/503 | Generic error with `traceId`; never show raw details |

## 7. Permissions → UI

- Build navigation and actions from `GET /me` → `permissions`: hide what the user can never use, disable with a tooltip what is temporarily unavailable.
- `events.read-exception-details` missing: event details come **without** `exception.message` and `exception.stackTrace`. Show "Exception details hidden: requires permission".
- `incidents.change-status` missing: show status and history read-only.
- Admin screens need their `*.read` permission to view and `*.manage` to act. Expect `mfa-required` on admin actions; when `/me` says `mfaAuthenticated: false`, show the actions with a hint that they need a sign-in with the second factor.
- **Never** treat hidden UI as security. The backend checks every request.

## 8. Screens (spec P1) → endpoints

| Screen | Endpoints (planned) | Permission | Checkpoint |
|---|---|---|---|
| Sign-in, profile, sign-out | OIDC + `GET /me` | any signed-in user | CP-03 ✅ |
| **Overview** | `GET /metrics/summary` | `metrics.read` | CP-07 ✅ |
| **Events** list | `GET /events`; source filter choices from `GET /me/sources` | `events.read` | CP-05 ✅ |
| **Event details** | `GET /events/{id}` | `events.read` (+ details permission) | CP-05 ✅ |
| **Incidents** list | `GET /incidents` | `incidents.read` | CP-06 ✅ |
| **Incident details** | `GET /incidents/{id}`, `GET /incidents/{id}/events`, `GET /incidents/{id}/history`, `POST /incidents/{id}/status-changes` | `incidents.read` / `incidents.read-history` / `incidents.change-status` | CP-06 ✅ |
| Admin: **Sources** | `GET/POST /admin/sources`, `GET /admin/sources/{id}`, `POST /admin/sources/{id}/disable` `…/enable` `…/revoke`, `POST /admin/sources/{id}/keys`, `POST /admin/sources/{sourceId}/keys/{id}/revoke` (the key's `id`, not its `keyId`) | `sources.read` / `sources.manage` | CP-03 ✅ |
| Admin: **Users** | `GET /admin/users`, `GET /admin/users/{id}`, `PUT …/roles`, `PUT …/source-access`, `POST …/disable` `…/enable` | `users.read` / `users.manage` (`users.manage-privileged` for admin roles) | CP-08 ✅ |
| Admin: **Audit** | `GET /audit` | `audit.read` | CP-08 ✅ |
| Admin: **Security activity** | `GET /security/activity` | `security-events.read` | CP-08 ✅ |

## 9. Product rules the UI must reflect

**Events (F2, F3)**
- The default period is the **last 24 hours** and the sort is **newest first**. The maximum period is **30 days**, so the date picker must not allow more. Always show the **total count** ("10,000+" when `totalCountCapped`) and the effective period, which the API echoes back in UTC.
- **Search parameters (real since CP-05, D-048):** `from`, `to`, `severity` (repeat for several), `errorCategory` (repeat), `sourceId` (repeat, at most 50), `endpoint`, `correlationId`, `sort` (`Newest`, the default, or `Longest`: slowest first, events without a duration last), `page`, `pageSize`. Several values of one filter add up; different filters must all match. Blank values are ignored.
- **Endpoint filter:** send what the user typed; the API normalizes it the way stored endpoints are normalized (below), then matches exactly. `get /api/orders/42` finds `GET /api/orders/{id}`. There is no partial or wildcard match: offer the endpoints seen in the results as suggestions. **Correlation ID** matches exactly, case-sensitively.
- **Invalid criteria** return `400 validation-failed` with **every** problem at once, keyed by parameter name (`from`, `to`, `severity`, `errorCategory`, `sourceId`, `endpoint`, `correlationId`, `sort`, `page`, `pageSize`). Show each next to its input and keep the previous results visible. A `page` or `pageSize` that isn't a number gets the generic `400 bad-request`.
- **Source picker:** `GET /me/sources` lists the sources the user can see (`id`, `name`, `status`), by name and paged (`pageSize` up to 200); disabled and revoked sources are included, with their status, because their events stay searchable. A `sourceId` outside the user's access (or unknown) gets `400` with the same message, "The source … doesn't exist or isn't one you can see."
- Clicking a correlation ID should filter to that correlation ID ("related activity").
- **Exception details:** list items say `hasException` and `exceptionType`. In the details, without `events.read-exception-details` the exception's `message` and `stackTrace` are `null` and `exceptionDetailsHidden` is `true`: show "Exception details hidden: requires permission". `type` and `location` are always there.
- `incidentId` is `null` until incidents exist (CP-06).
- Values may contain **redaction markers** such as `[REDACTED:secret]` or `[REDACTED:attribute]`, and e-mail local parts become `***`; `redactionCount > 0` means secrets were removed. Show the values as they are, with a short explanation. There is no "unmask".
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

- A status change may include an optional note (max 1,000 characters) and must send `expectedVersion`: the `statusVersion` the user saw. Offer only `allowedNextStatuses` from the details. `409 concurrency-conflict` means someone changed it first (reload and show the new status); `409 invalid-status-transition` means the move isn't allowed from the current status (reload). The answer to a change is the updated incident.
- **List (real since CP-06, D-055):** filters `status`, `severity` (the highest the incident has seen) and `sourceId` (repeat for several), `endpoint` (normalized, exact), `from`/`to` on the last time it was seen (optional, either one alone, no maximum); `sort` = `LastSeen` (default) or `Occurrences`. Without filters every incident of the user's sources is listed. Invalid values come back as `validation-failed` with every problem under its parameter, as for events.
- **"N occurrences since review"** counts occurrences that **happened** after the last review; a late report of an older occurrence doesn't count. The status never changes by itself (D-002).
- **Related events:** `GET /incidents/{id}/events` lists the incident's events newest first (same items as the events list); link each one to its event details. The incident's `occurrenceCount` is exact, while this list's total stops at 10,000 (`totalCountCapped`).
- Wording (spec §10): **Reviewed ≠ fixed** ("someone reviewed it"); **Muted ≠ deleted** (still visible and filterable); **Reopened** = needs attention again. Grouping is **not proof of a shared root cause**, so always offer a path to the individual events.
- The history shows from, to, when, who (if known) and the note. It is append-only.

**Overview (F6)**
- Always show the **exact period** the numbers cover, plus "generated at …" and whether the result came from the cache (`fromCache`). The **Refresh** button calls with `refresh=true`.
- **Real since CP-07 (D-057, D-058):** `GET /metrics/summary?from&to&sourceId&refresh`. Without `to`, the period is the 24 hours ending at the **next whole minute**, so it can end slightly in the future; show the period the answer echoes, not the one you asked for. Results are reused for up to 30 s (server setting) for the same period and sources; `generatedAt` is when they were computed. `sourceId` works as in the events list (repeat, your own sources only).
- **Drill-down:** a leading endpoint links to the events list with the same period, `endpoint` and `severity=Error&severity=Critical` (its count equals `errorCount`) and to the incidents list with that `endpoint`; a severity count links to the events list with that `severity`.
- Show `p95Ms` together with its `sampleSize` ("p95 of N requests"). With 0 samples, show "no request durations in this period", not 0 ms.
- Never label it as "health" or "availability". Every number links to the matching filtered events or incidents.

**Administration (F7, F8, Workflow D)**
- A new API key is shown **once** in the response to `POST …/keys`. Display it with a copy button and a clear "you won't see it again" warning, and never store it.
- Disabling, revoking and role changes are sensitive. Use confirmation dialogs; the backend audits them.
- **Users (real since CP-08, D-060):** people appear after their first sign-in, without roles; there is no invitation. The list filters by `query` (part of the name or e-mail address), `status` and `role`, and is ordered by name. Every change answers with the updated person.
  - `PUT …/roles` and `PUT …/source-access` **replace** the whole set, so send everything the person should have. Changes work from the person's next request on, without a new sign-in.
  - Only a SuperAdministrator may grant or remove Administrator or SuperAdministrator, or change anything about someone who has one of those roles. Nobody can change their own roles, source access or status. Hide or disable those controls; the API answers `403 forbidden` with the reason in `detail`.
  - `409 conflict`: disabling a disabled person (or enabling an active one), or taking away the last active SuperAdministrator. Reload and show `detail`.
  - Roles that need a second factor (`x-requires-mfa`) are useless to someone who isn't in Keycloak's `platform-admins` group: tell the administrator to add them there too (the platform can't, and doesn't know).
- **Audit (real since CP-08, D-061):** always show the echoed period (default the last 24 hours, at most 30 days) and "10,000+" when `totalCountCapped`. `actor.display` is the name **at that time**. `before` and `after` are small JSON objects whose fields depend on the action: show them as a generic list of changed fields. Link `target` to the source, incident or user when its type is `source`, `incident` or `user`; `targetId` in a search needs `targetType`. Entries never contain secrets, and nothing can be edited or deleted.
- **Security activity (real since CP-08):** the numbers in `totals`, `topActors` and `topClientIps` count **requests**; one entry in `items` stands for `occurrenceCount` refusals within one minute. An `Anonymous` actor's `id` is the key ID that was presented, or `null`. Don't call it "sign-in failures": wrong passwords are only in Keycloak (D-059).
- **Sources (real since CP-03):** the list is ordered by name (ignoring case) and can be filtered with `?status=Active|Disabled|Revoked` and paged. `activeKeyCount` counts keys that are neither revoked nor expired. Disable and enable are reversible; **revoke is permanent** and revokes every key of the source (confirm with the source name). Every action returns the updated source details. A key's `status` is `Active`, `Expired` or `Revoked`; an expiry (`expiresAt`) is optional and must be in the future. Revoking a key or disabling a source takes effect on the source's next request.
- **Source names** are 1 to 100 characters: ASCII letters and digits, space, `.`, `_` and `-`, starting with a letter or digit (surrounding spaces are trimmed and inner runs of spaces collapsed). They are **unique ignoring case**: `Orders API` and `orders api` can't both exist (a duplicate returns `409`). Descriptions are up to 500 characters, key labels up to 100. A source has at most 10 usable keys at a time.

## 10. Payload sketches (planned, used for mocks)

```jsonc
// GET /api/v1/me
{ "id": "0193…", "displayName": "Dana Operator", "email": "dana@example.com",
  "roles": ["Operator"],
  "permissions": ["events.read", "events.read-exception-details", "incidents.read", "incidents.read-history", "incidents.change-status", "metrics.read"],
  "sourceScope": { "allSources": false, "sourceIds": ["0193…"] },
  "mfaAuthenticated": false }

// GET /api/v1/events?from=2026-12-18T10:00:00Z&to=2026-12-19T10:00:00Z&severity=Error&severity=Critical&page=1&pageSize=50
// (real since CP-05)
{ "period": { "from": "2026-12-18T10:00:00+00:00", "to": "2026-12-19T10:00:00+00:00" },
  "items": [ { "id": "0193…", "eventId": "9f1c…", "sourceId": "0193…", "sourceName": "Orders API",
               "occurredAt": "2026-12-19T09:58:01.12+00:00", "receivedAt": "2026-12-19T09:58:01.41+00:00",
               "severity": "Error", "environment": "production", "endpoint": "POST /api/orders",
               "httpStatus": 500, "durationMs": 812.4, "message": "Order creation failed",
               "errorCategory": "Database", "correlationId": "c0a8…", "incidentId": null,
               "hasException": true, "exceptionType": "Npgsql.PostgresException", "redactionCount": 0 } ],
  "page": 1, "pageSize": 50, "totalCount": 1234, "totalPages": 25, "totalCountCapped": false }
// environment, endpoint, httpStatus, durationMs, message, errorCategory, correlationId, exceptionType: null when not sent

// GET /api/v1/me/sources?page=1&pageSize=200   (real since CP-05): the choices for source filters
{ "items": [ { "id": "0193…", "name": "Orders API", "status": "Active" },
             { "id": "0193…", "name": "Payments API", "status": "Disabled" } ],
  "page": 1, "pageSize": 200, "totalCount": 2, "totalPages": 1 }

// GET /api/v1/events/{id}: the list item fields plus:
{ "exception": { "type": "Npgsql.PostgresException", "location": "Orders.OrderService.CreateAsync",
                 "message": "…", "stackTrace": "…" },   // null without the details permission; "exception": null without an exception
  "exceptionDetailsHidden": false,
  "attributes": { "release": "2026.12.3", "region": "eu-1" } }   // {} when there are none

// GET /api/v1/incidents?status=New&status=Reopened&sort=LastSeen&page=1&pageSize=50   (real since CP-06)
{ "items": [ { "id": "0193…", "title": "PostgresException at Orders.OrderService.CreateAsync (POST /api/orders)",
               "sourceId": "0193…", "sourceName": "Orders API", "environment": "production",
               "exceptionType": "Npgsql.PostgresException", "location": "Orders.OrderService.CreateAsync",
               "endpoint": "POST /api/orders", "severity": "Critical", "status": "Reviewed", "statusVersion": 3,
               "firstSeenAt": "…", "lastSeenAt": "…", "occurrenceCount": 1840,
               "lastReviewedAt": "…", "occurrencesSinceReview": 37 } ],
  "page": 1, "pageSize": 50, "totalCount": 1, "totalPages": 1 }
// environment, exceptionType, location, endpoint, lastReviewedAt: null when unknown or none

// GET /api/v1/incidents/{id}: the list item fields plus:
{ "statusChangedAt": "…", "statusChangedBy": { "userId": "0193…", "displayName": "Dana Operator" },   // null until the first change
  "allowedNextStatuses": ["Muted", "Reopened"] }

// POST /api/v1/incidents/{id}/status-changes
{ "status": "Muted", "note": "Known issue, fix scheduled", "expectedVersion": 3 }   // returns the updated incident (as GET /incidents/{id})

// GET /api/v1/incidents/{id}/history?page=1&pageSize=50   (newest first)
{ "items": [ { "id": "0193…", "fromStatus": "New", "toStatus": "Reviewed", "changedAt": "…",
               "changedBy": { "userId": "0193…", "displayName": "Dana Operator" }, "note": null } ],
  "page": 1, "pageSize": 50, "totalCount": 1, "totalPages": 1 }

// GET /api/v1/incidents/{id}/events?page=1&pageSize=50   (newest first; items as in GET /events)
{ "items": [ … ], "page": 1, "pageSize": 50, "totalCount": 1840, "totalPages": 37, "totalCountCapped": false }

// GET /api/v1/metrics/summary?from=…&to=…&sourceId=…&refresh=false   (real since CP-07)
{ "period": { "from": "2026-12-19T10:16:00+00:00", "to": "2026-12-20T10:16:00+00:00" }, "generatedAt": "…", "fromCache": false,
  "eventsBySeverity": { "Information": 9120, "Warning": 310, "Error": 95, "Critical": 4 },   // always all four, in this order
  "topFailingEndpoints": [ { "endpoint": "POST /api/orders", "errorCount": 61 } ],      // at most 10; Error + Critical
  "requestDuration": { "p95Ms": 812.5, "sampleSize": 10342 } }                          // p95Ms null when sampleSize is 0

// GET /api/v1/admin/sources?status=Active&page=1&pageSize=50   (real since CP-03)
{ "items": [ { "id": "0193…", "name": "Orders API", "description": "Takes and tracks orders.", "status": "Active",
               "createdAt": "…", "activeKeyCount": 1, "lastUsedAt": "…" } ],   // lastUsedAt: latest use of any key, or null
  "page": 1, "pageSize": 50, "totalCount": 1, "totalPages": 1 }

// GET /api/v1/admin/sources/{id}; also the response of POST /admin/sources (201, Location header),
// of …/disable, …/enable, …/revoke and of POST …/keys/{id}/revoke (200)
{ "id": "0193…", "name": "Orders API", "description": "Takes and tracks orders.", "status": "Active",
  "createdAt": "…", "createdByUserId": "0193…", "statusChangedAt": null, "statusChangedByUserId": null,
  "keys": [ { "id": "0193…", "keyId": "kQ7x2mP9aB3cD4eF", "label": "CI", "status": "Active",
              "createdAt": "…", "expiresAt": null, "revokedAt": null, "lastUsedAt": null } ] }   // newest key first

// POST /api/v1/admin/sources            body: { "name": "Orders API", "description": "optional" }
// POST /api/v1/admin/sources/{id}/keys  body (optional): { "label": "orders-api prod", "expiresAt": null }
// → 201, the only time the full key is shown:
{ "id": "0193…", "keyId": "kQ7x2mP9aB3cD4eF", "apiKey": "obs_kQ7x2mP9aB3cD4eF_…", "label": "orders-api prod",
  "createdAt": "…", "expiresAt": null }

// GET /api/v1/admin/users?query=dana&status=Active&role=Operator&page=1&pageSize=50   (real since CP-08)
{ "items": [ { "id": "0193…", "displayName": "Dana Operator", "email": "dana@example.com", "status": "Active",
               "roles": ["Operator"], "allSources": false, "sourceCount": 2, "createdAt": "…", "lastSeenAt": "…" } ],
  "page": 1, "pageSize": 50, "totalCount": 1, "totalPages": 1 }

// GET /api/v1/admin/users/{id}; also the response of every change below (200)
{ "id": "0193…", "displayName": "Dana Operator", "email": "dana@example.com",
  "issuer": "https://…/realms/observability", "subject": "6a0e…", "status": "Active",
  "roles": ["Operator"], "permissions": ["events.read", "…"], "allSources": false,
  "sources": [ { "id": "0193…", "name": "Orders API", "status": "Active" } ],   // empty when allSources is true
  "createdAt": "…", "lastSeenAt": "…", "statusChangedAt": null, "statusChangedByUserId": null }

// PUT /api/v1/admin/users/{id}/roles           body: { "roles": ["Operator", "Auditor"] }                    ([] removes them all)
// PUT /api/v1/admin/users/{id}/source-access   body: { "allSources": false, "sourceIds": ["0193…"] }   (true: leave sourceIds out)
// POST /api/v1/admin/users/{id}/disable and …/enable: no body

// GET /api/v1/audit?from=…&to=…&category=Administration&action=user.roles_changed&actorId=…&targetType=user&targetId=…&page=1&pageSize=50
// (real since CP-08; targetType: incident, source, source_key, user, endpoint; the actions are listed in ARCHITECTURE §9.6)
{ "period": { "from": "…", "to": "…" },
  "items": [ { "id": "0193…", "occurredAt": "…", "category": "Administration", "action": "user.roles_changed",
               "actor": { "type": "User", "id": "0193…", "display": "Ada Administrator" },
               "target": { "type": "user", "id": "0193…" },
               "before": { "roles": [] }, "after": { "roles": ["Operator"] }, "note": null,
               "outcome": "Success", "correlationId": "c0a8…", "clientIp": "203.0.113.7", "occurrenceCount": 1 } ],
  "page": 1, "pageSize": 50, "totalCount": 1, "totalPages": 1, "totalCountCapped": false }

// GET /api/v1/security/activity?from=…&to=…&action=security.access_denied&page=1&pageSize=50   (real since CP-08)
{ "period": { "from": "…", "to": "…" },
  "totals": { "security.authentication_failed": 72, "security.access_denied": 3, "security.mfa_required": 1, "security.rate_limited": 0 },
  "topActors": [ { "type": "Anonymous", "id": "kQ7x2mP9aB3cD4eF", "display": null, "count": 65 } ],   // at most 10
  "topClientIps": [ { "clientIp": "198.51.100.9", "count": 65 } ],                                     // at most 10
  "items": [ … ],   // as in GET /audit, with occurrenceCount > 1 for repeats within a minute
  "page": 1, "pageSize": 50, "totalCount": 5, "totalPages": 1, "totalCountCapped": false }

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
- `AuditOutcome`: `Success`, `Failure` (a failed authentication), `Denied` (a refused request)

## 11. Local development environment (available since CP-01)

```powershell
powershell -File properties/scripts/setup-dev.ps1                      # once: hooks, tools, .env with random dev passwords
docker compose -f properties/docker/compose.yaml up -d --build --wait  # API + PostgreSQL + Keycloak, returns when healthy
docker compose -f properties/docker/compose.yaml down                  # stop (data is kept in a volume)
```

- **Since CP-02 the database setup changed** (the API now connects with a least-privilege role). If your stack was created before CP-02, run `setup-dev.ps1` again (it adds the new password to `.env`), then recreate the volume once: `docker compose -f properties/docker/compose.yaml down -v`, then `up -d --build --wait`. This deletes local dev data, which is only test data. Symptom of an old volume: the `api` container never becomes healthy.

- **Since CP-03 the dev realm changed** (one-time codes for admins, fixed user IDs that the backend gives roles to). Keycloak only imports a realm that doesn't exist yet, so recreate the volume once more after updating to CP-03 (`down -v`, then `up -d --build --wait`). Symptom of an old realm: you can sign in, but `GET /api/v1/me` returns no roles and admins are never asked for a code.

| Service | URL |
|---|---|
| API | `http://localhost:8080` (health at `/health/ready`) |
| OpenAPI document / UI (Development) | `http://localhost:8080/openapi/v1.json` / `http://localhost:8080/scalar` |
| Keycloak | `http://localhost:8081` (realm `observability`) |

- **Dev test users** (dev realm only, never valid anywhere else): `e2e-operator` (Operator), `e2e-auditor` (Auditor), `e2e-admin` (Administrator), `e2e-superadmin` (SuperAdministrator), `e2e-admin-nootp` (Administrator without a second factor, to see `mfa-required`) and, since CP-08, `e2e-newcomer` (no roles until an administrator gives them some). Their passwords are in `properties/docker/keycloak/realm-observability.dev.json`. Their platform roles come from the backend's development settings (`appsettings.Development.json`, `Bootstrap`) on first sign-in; roles live in the platform, not in Keycloak.
- **One-time codes for the dev admins:** `e2e-admin` and `e2e-superadmin` are in `platform-admins`, so Keycloak asks for a TOTP code. Add them to an authenticator app as a manual key (TOTP, SHA-1, 6 digits, 30 s): `e2e-admin` → `IUZEKQLENVUW4VDPORYFGZLDOJSXIMRQGI3HQ`, `e2e-superadmin` → `IUZEKU3VOBSXEVDPORYFGZLDOJSXIMRQGI3HQ` (dev realm only).
- **CORS:** the API allows `http://localhost:5173` and `http://localhost:3000` in development (config `Cors:AllowedOrigins`).
- **Ports:** host ports are set in `properties/docker/.env` (`API_PORT`, `KEYCLOAK_PORT`, `POSTGRES_PORT`). On some Windows PCs the OS reserves port ranges, so binding fails with "forbidden by its access permissions" (backend issue IS-007). On the main dev PC, **5173 is currently reserved**, so run the dev server on **3000**, which is also registered in Keycloak and CORS. If you need another origin, ask in §14.
- **Test data:** `powershell -File properties/scripts/seed.ps1` (since CP-05; incidents since CP-06) adds 100,000 realistic events over the last 30 days from three seed sources (`-Events 1000000` for a big set, about 4 minutes); sign in as `e2e-operator` to search them. Details in the backend's TESTING.md §8. You can also create a source and key through the admin API and post your own events to `/api/v1/ingest/events`.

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
| 2026-12-19 | CP-04 | **Ingestion is real:** `POST /api/v1/ingest/events` with `Authorization: ApiKey obs_<keyId>_<secret>` (contract in ARCHITECTURE §7.1; the UI doesn't call it, use it to create test data, §11). Stored text may contain redaction markers such as `[REDACTED:secret]`, and e-mail local parts become `***`: show them as they are. New security-log action `security.rate_limited` (actor: a source), for the security view in CP-08. Every request body is limited to 64 KiB (`413 payload-too-large`). The OpenAPI document now declares the `Bearer` and `ApiKey` schemes, and each operation carries `x-required-permission` and `x-requires-mfa`, which generated clients and the UI can use to hide actions. |
| 2026-12-19 | CP-03 | **First real endpoints:** `GET /me` and source administration (§8, §10 sketches now real). MFA is recognized from `amr` (D-037), with **no `acr_values` step-up**: on `mfa-required`, offer a new sign-in (§5). New people get no roles (§5). The key-revoke route is `POST /admin/sources/{sourceId}/keys/{id}/revoke` with the key's `id` (not its public `keyId`). `401` answers carry `WWW-Authenticate: Bearer`. Auditors don't get exception details (D-036). Dev users: `e2e-admin-nootp` added; TOTP keys for the dev admins in §11. **Recreate the local volume once** so Keycloak imports the new realm (§11). |
| 2026-12-20 | CP-05 | **Events are real:** `GET /api/v1/events` and `GET /api/v1/events/{id}` (§8, rules in §9, payloads in §10). Compared with the planned sketch: list items add `exceptionType`; the response adds `totalCountCapped` (the count stops at 10,000); `environment` and other optional fields are `null` when the sender gave none; `incidentId` stays `null` until CP-06; several values are sent by repeating a parameter; `sort` is `Newest` or `Longest`. Without `events.read-exception-details`, `exception.message` and `exception.stackTrace` are `null` and `exceptionDetailsHidden` is `true`. **Correction:** response times are UTC written as `+00:00`, not `Z` (§6, since CP-03; backend IS-029). New `GET /api/v1/me/sources` for the source picker (§9, §10; D-053). Seed script for realistic data (§11). |
| 2026-12-20 | CP-06 | **Incidents are real:** `GET /api/v1/incidents`, `GET /incidents/{id}`, `GET /incidents/{id}/events`, `GET /incidents/{id}/history` and `POST /incidents/{id}/status-changes` (§8; rules in §9; payloads in §10; D-055). Compared with the sketch: list responses are paged objects; details add `statusChangedAt`, `statusChangedBy` and `allowedNextStatuses`; `exceptionType`, `location`, `environment` and `endpoint` are `null` when unknown; the related-events list has `totalCountCapped`. Event list items now carry their `incidentId` for new exception events. The seed script also creates incidents. |
| 2026-12-20 | CP-07 | **Summary metrics are real:** `GET /api/v1/metrics/summary` (§8, rules in §9, payload in §10; D-057, D-058). As sketched, plus: the default period ends at the next whole minute; `sourceId` narrows the summary to some of your sources; `refresh=true` recomputes; `p95Ms` is `null` without durations; ties among failing endpoints are ordered by name, byte by byte. |
| 2026-12-22 | CP-08 | **User administration, audit and security views are real:** `GET /admin/users`, `GET /admin/users/{id}`, `PUT …/roles`, `PUT …/source-access`, `POST …/disable`, `…/enable`, `GET /audit` and `GET /security/activity` (§8; rules in §9; payloads in §10; D-059 to D-061). Every planned MVP endpoint now exists. New dev user `e2e-newcomer` without any roles (§11), to try giving someone access; **recreate the local volume once** so that Keycloak imports it. |
| 2026-12-22 | CP-09 | **Hardening (D-062, D-063):** new error code `timeout` (504, §6); people are rate-limited too (§6), so load a page's data in few requests and don't poll faster than every few seconds; new audit action `retention.cleanup` (category `Administration`, actor `System`, no target; `after` has the removed counts); `security.rate_limited` can now name a person. CORS allows `GET`, `POST` and `PUT` only, which is every method the API has. No other endpoint changed. |

| 2026-12-22 | CP-10 | **Contract frozen as `v1` and published:** [`docs/api/openapi.json`](api/openapi.json) (D-066). No endpoint behaves differently, but the document is now exact: numbers are only numbers (they were "number or string"), enums are typed strings, error bodies include `code`, `traceId` and `correlationId`, and every operation lists `401`, `403`, `429` and `504` where they apply. In production a proxy stands in front of the API: its own `429` (more than 100 requests per second from one address) and `404` (unknown paths) have a plain-text body instead of ProblemDetails, so don't assume JSON in every error. |

## 14. Open requests (front-end → backend)

| Date | Request | Status |
|---|---|---|
| — | — | — |
