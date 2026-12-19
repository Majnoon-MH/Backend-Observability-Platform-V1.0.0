# src/

Production code (see [docs/ARCHITECTURE.md §4](../docs/ARCHITECTURE.md#4-solution-structure)). The dependency rule between these projects is enforced by the architecture tests.

| Project | Responsibility |
|---|---|
| `ObservabilityPlatform.Domain` | Entities, value objects and domain rules. No dependencies. |
| `ObservabilityPlatform.Application` | Use cases organized by feature, ports, validation, sanitization |
| `ObservabilityPlatform.Infrastructure` | EF Core, SQL, migrations, key hashing, caching, adapters |
| `ObservabilityPlatform.Contracts` | HTTP request and response models, error codes |
| `ObservabilityPlatform.Api` | Host: endpoints, authentication and authorization, middleware, OpenAPI |

The API's container image is built by [`properties/docker/Dockerfile`](../properties/docker/Dockerfile).
