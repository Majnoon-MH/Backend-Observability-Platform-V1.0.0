# src/

Production code. The projects are created in Step 1 (see [docs/ARCHITECTURE.md §4](../docs/ARCHITECTURE.md#4-solution-structure)).

| Project | Responsibility |
|---|---|
| `ObservabilityPlatform.Domain` | Entities, value objects and domain rules. No dependencies. |
| `ObservabilityPlatform.Application` | Use cases organized by feature, ports, validation, sanitization |
| `ObservabilityPlatform.Infrastructure` | EF Core, SQL, migrations, key hashing, caching, adapters |
| `ObservabilityPlatform.Contracts` | HTTP request and response models |
| `ObservabilityPlatform.Api` | Host: endpoints, authentication and authorization, middleware, OpenAPI, Dockerfile |
