# Threat model

What could go wrong, what stops it, and which test proves that. Method: STRIDE over the data flows of [ARCHITECTURE](ARCHITECTURE.md). Written in Step 9 (2026-12-22, D-063); review it when a new endpoint, data flow or external system is added.

## 1. What is protected, and from whom

**Assets:** reported events (may contain personal data), API keys and tokens, the audit log, the access rights themselves, and the platform's availability.

**Trust boundaries**

```mermaid
flowchart LR
    subgraph internet [Not trusted]
        P[People's browsers]
        S[Reporting applications]
    end
    subgraph host [Operator's network]
        RP[Reverse proxy, TLS]
        API[API]
        DB[(PostgreSQL)]
        KC[Keycloak]
    end
    P -- "HTTPS, access token" --> RP
    S -- "HTTPS, API key" --> RP
    P -- "sign-in, second factor" --> RP
    RP --> KC
    RP -- "X-Forwarded-For, -Proto" --> API
    API -- "application role, TLS" --> DB
    API -- "signing keys" --> KC
```

**Attackers considered:** an anonymous caller; a reporting application that is compromised or misbehaves; a signed-in person who wants more than their role; a compromised administrator account; someone who reads logs, backups or the database. **Not covered:** a malicious operator of the host or the database superuser.

## 2. Threats and mitigations

Tests are in the functional tier unless another is named.

### Spoofing

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| S1 | Forged, expired or foreign access token | Signature, issuer, audience and lifetime are checked; 30 s clock skew at most | `TokenValidationTests` |
| S2 | Guessed or stolen API key | 256-bit secret, stored as a hash, compared in constant time; keys expire and can be revoked, effective on the next request | `ApiKeyAuthenticationTests` |
| S3 | An application claims to be another source | The source comes only from the API key, never from the payload | `IngestionTests` |
| S4 | Administrator password stolen | Administrative changes need a sign-in with a second factor | `AccessPolicyTests`, E2E `SignedInAccessTests` |
| S5 | A caller hides behind another client address | Forwarded headers count only from configured proxies, and only the proxy's own entry | `ReverseProxyTests` |

### Tampering

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| T1 | Someone changes or deletes audit records | No endpoint for it, no privilege for the application role, and triggers that stop the owner too | `AuditTests`, integration `AppendOnlyTests` |
| T2 | SQL injection | Every value is a parameter; the application role can't change the schema | Integration `ApplicationRoleTests` |
| T3 | Two people overwrite each other's review | Version check; the second one gets `409` | `IncidentTests` |
| T4 | A cleanup removes too much | Rehearsal by default, a named approver, legal holds, one transaction | Integration `RetentionCleanupTests` |
| T5 | A manipulated dependency | Central, pinned versions; the build fails on a known vulnerability, and CI checks weekly | Build (`NuGetAudit`), CI |

### Repudiation

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| R1 | "I didn't change that" | Every change is audited in its own transaction, with person, time, before and after, and correlation ID | `AuditTests` performs every audited action |
| R2 | An attack leaves no trace | Refused requests are recorded, counted per minute | `SecurityRecordTests` |

### Information disclosure

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| I1 | A person reads another team's data | Every query is limited to the person's sources; other IDs answer `404` | `EventSearchTests`, `IncidentTests`, `MetricsSummaryTests` |
| I2 | An endpoint without protection | Deny by default; a test enumerates every endpoint with every role | `AuthorizationMatrixTests` |
| I3 | Secrets arrive inside events | Redacted before they are stored | `IngestionTests`, unit `SecretRedactorTests` |
| I4 | Secrets, payloads or personal data in logs | Never logged by the platform; framework loggers are limited to warnings | `SecurityRecordTests`, `LogHygieneTests` |
| I5 | Errors reveal internals | One error format with safe texts; details only in the log | `ErrorResponseTests` |
| I6 | Eavesdropping | TLS at the proxy with HSTS; the API refuses an unencrypted database connection unless it is explicitly allowed | `ReverseProxyTests`, `StartupTests`, unit `DatabaseOptionsValidatorTests` |
| I7 | A malicious web page uses a person's session | Tokens travel in a header, not in cookies; only configured origins may call; responses can't be framed or embedded | `CorsTests`, `CorrelationAndSecurityHeaderTests` |
| I8 | Exception details reach people who don't need them | Separate permission, which Auditors don't have | `EventSearchTests` |

### Denial of service

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| D1 | One application floods the platform | Limits per source, per batch, per field and per body | `RateLimitTests`, `IngestionTests` |
| D2 | One person or script floods the queries | Limit per person over all endpoints | `PeopleRateLimitTests` |
| D3 | Slow queries pile up | Every request ends after 30 s, in the database too; periods and paging depth are limited | `RequestTimeoutTests`, `EventSearchTests` |
| D4 | Refused requests fill the audit log | Counted in memory, one row per minute and group, at most 5,000 groups | Unit `SecurityEventAggregatorTests` |

### Elevation of privilege

| # | Threat | Mitigation | Proof |
|---|---|---|---|
| E1 | An administrator gives themselves more rights | Nobody changes themselves; only a SuperAdministrator changes administrators | `UserAdministrationTests` |
| E2 | A disabled person keeps working with a valid token | The status is checked on every request | `UserAdministrationTests`, E2E `AccessAdministrationWorkflowTests` |
| E3 | Everyone loses access, or one account can never be removed | One active SuperAdministrator always stays, also when two people act at once | Integration `UserAdministrationTests` |
| E4 | A bug in the API gives an attacker the database | The application role may only read and write rows, not change the schema or delete history. The two trigger functions that run as the owner take no input, fix their `search_path` and only maintain counts (D-067) | Integration `ApplicationRoleTests` |
| E5 | A break-in through the container | Minimal image without a shell, not running as root | `properties/docker/Dockerfile` |
| E6 | Keycloak's admin console is reachable from the internet | The production proxy lets only `ADMIN_NETWORKS` reach it and the `master` realm; encoded separators in paths are refused, so no path slips past that rule (D-065) | Unit `ProductionStackTests`, rehearsal (ROADMAP CP-10) |

## 3. Accepted risks and the operator's part

| Risk | Why accepted, and what to do |
|---|---|
| A flood of requests **without** valid credentials costs CPU and connections: limits apply to known callers | The production proxy limits requests per client address (D-065); another proxy must do the same ([OPERATIONS §2.4](OPERATIONS.md)) |
| Rate limits are counted per API instance | One instance in the MVP; a shared store later (ARCHITECTURE §12) |
| A stolen access token works until it expires | Lifetime of 5 minutes in the realm; disabling the person works at once |
| Personal data in free text isn't always recognized | Short retention ([DATA-RETENTION](DATA-RETENTION.md)), separate permission for exception details |
| The database owner can switch off the append-only protection | Keep the owner's credentials away from the application; log schema changes (`log_statement = 'ddl'`) |
| Failed passwords and codes are visible only in Keycloak | D-059 |
| `AllowedHosts` is `*` by default | The production stack sets it to the public host name; do the same elsewhere ([OPERATIONS §2.4](OPERATIONS.md)) |
