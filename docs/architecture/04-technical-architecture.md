# Technical Architecture

## Stack

| Layer | Technology |
|-------|------------|
| Backend runtime | .NET 10, ASP.NET Core Web API |
| Language | C# |
| ORM | Entity Framework Core |
| Database | PostgreSQL 18.x (major pinned per [ADR-0031](../decisions/0031-postgresql-major-version.md); shared schema + RLS isolation; ADR-0003) |
| Cache & coordination | **`InMemoryCacheService` now; Valkey 8.x via Dapr State Store after its trigger** (Linux-Foundation BSD-3 fork per [ADR-0030](../decisions/0030-redis-compatible-store-valkey.md); [29-dapr-integration.md](29-dapr-integration.md), [ADR-0038](../decisions/0038-cross-cutting-port-and-event-contracts.md)) |
| Pub/Sub | **`InProcessEventBus` now; Apache Kafka via Dapr Pub/Sub after its trigger** ([29-dapr-integration.md](29-dapr-integration.md), [ADR-0038](../decisions/0038-cross-cutting-port-and-event-contracts.md)) |
| Secrets | **`ConfigurationSecretProvider` now; HashiCorp Vault via Dapr Secret Store after its trigger** ([ADR-0035](../decisions/0035-demand-gated-infrastructure.md); every mode resolves the configuration-backed default today) |
| Distributed runtime | **Dapr 1.17.7** in the gated local stack; sidecar target for pub/sub, state, and secrets |
| Object storage | SeaweedFS (local), S3-compatible (production) |
| Background jobs | Hangfire (Postgres storage) |
| Search | PostgreSQL full-text search for the first tenant search in Phase 04. Meilisearch follows its demand trigger. The marketplace has a proposed public listing projection. [Tenant search](20-search.md) · [Marketplace scoping](34-course-marketplace-scoping.md) |
| Auth | Keycloak (self-hosted OIDC) — two realms: `learnstack` (tenant users) + `learnstack-hub` (operators); ADR-0004 Amendment 1 |
| Live classroom | LiveKit behind a provider adapter. LiveKit Cloud is the initial deployment target, with a self-hosted OSS path using coturn. [Phase 08c deployment plan](../roadmap/phase-08c-classroom.md#deployment-posture-which-livekit-and-when) |
| Frontend | Next.js (App Router), React and TypeScript. `apps/web` serves institution sites, Studio and portals and is the planned home of the marketplace. The Hub operator portal is a separate app in `learnstack-hub`. [Frontend architecture](14-frontend-architecture.md) |
| API gateway | **Apache APISIX** (standalone mode) — JWT validation, rate limit, CORS, correlation ID; [30-api-gateway.md](30-api-gateway.md), [ADR-0015](../decisions/0015-api-gateway-apisix.md) |
| API contract | REST + OpenAPI + RFC 7807 Problem Details; GraphQL only if a clear frontend requirement appears |
| Observability | OpenTelemetry (traces + metrics + logs), Sentry, Grafana + Tempo + Loki + Prometheus |
| Container runtime | Docker; Docker Compose locally; Kubernetes (Helm chart) in production |
| **Control plane (Hub)** | **`learnstack-hub`** — separate codebase + separate Keycloak realm + separate Postgres schema. Manages tenant lifecycle, plans, subscriptions, entitlements, custom domains, compliance caps. [24-learnstack-hub.md](24-learnstack-hub.md), [ADR-0019](../decisions/0019-learnstack-hub.md) |
| Deployment | **SaaS / Dedicated / Self-Hosted** (online + air-gapped) all from one codebase; hybrid license model with phone-home + RSA-signed key + 30-day grace; [25-deployment-models.md](25-deployment-models.md), [ADR-0020](../decisions/0020-triple-deployment-hybrid-license.md) |

## High-Level Architecture

This is the target topology. Phase 09a owns marketplace host admission, account
authority, listing projection and commerce boundaries. See the
[pilot decision register](../roadmap/phase-09a-course-marketplace-pilot.md#decision-register)
before extending current tenant ingress. [ADR-0035](../decisions/0035-demand-gated-infrastructure.md)
governs activation of the demand-gated infrastructure.

```mermaid
flowchart LR
  subgraph clients["Clients"]
    web[Institution Sites / Studio / Portals<br/>Proposed Marketplace<br/>Next.js apps/web]
    hubweb[Hub Operator Portal<br/>Next.js operator-portal]
  end

  subgraph edge["Edge"]
    cdn[CDN]
    apisix[APISIX gateway<br/>JWT + Rate limit + CORS + Correlation]
  end

  subgraph backend["LearnStack Backend"]
    api[ASP.NET Core API<br/>Modular Monolith + OutboxProcessor]
    daprd1[Dapr sidecar]
    workers[Hangfire Workers<br/>background jobs]
  end

  subgraph hubplane["LearnStack Hub (separate codebase)"]
    hubapi[Hub API]
    daprd2[Hub Dapr sidecar]
  end

  subgraph data["Data Plane"]
    pg[(PostgreSQL)]
    redis[(Valkey)]
    seaweedfs[(SeaweedFS / S3)]
    meili[(Meilisearch after trigger)]
    kafka[(Kafka)]
    vault[(HashiCorp Vault)]
  end

  subgraph realtime["Realtime / Live"]
    lk[LiveKit Cloud or OSS]
    egress[LiveKit Egress<br/>recording]
    turn[coturn<br/>TURN / STUN]
  end

  subgraph identity["Identity"]
    kc_main[Keycloak realm: learnstack<br/>tenant users]
    kc_hub[Keycloak realm: learnstack-hub<br/>operators]
  end

  web --> cdn --> apisix --> api
  hubweb --> apisix
  apisix -- "host: hub.learnstack.dev" --> hubapi
  web -. WebRTC .-> lk
  lk -. self-hosted path .-> turn

  api <-.-> daprd1
  daprd1 --> kafka
  daprd1 --> redis
  daprd1 --> vault

  hubapi <-.-> daprd2
  daprd2 --> kafka
  daprd2 --> redis
  daprd2 --> vault

  api --> pg
  api --> seaweedfs
  api -. demand-gated .-> meili
  api --> kc_main
  api --> lk
  workers --> pg
  workers --> seaweedfs
  egress --> seaweedfs
  lk --> egress

  hubapi -- "mTLS + signed JWT + HMAC<br/>POST /api/internal/*" --> api
  api -- "mTLS + JWT + HMAC<br/>POST /api/v1/internal/license/verify" --> hubapi
  hubapi --> kc_hub
  hubapi --> pg
```

The product web app and Hub operator app front separate APIs. LearnStack's API
and workers use PostgreSQL and reach additional services as their deployment
profiles and activation gates allow. The web app connects to the live classroom
through the selected LiveKit target.

## Architecture Style

**Modular monolith first.**

This gives the project:
- Faster local development.
- Simpler deployment.
- Stronger refactoring while the domain is still forming.
- Clear extraction paths for future services.

Potential future service candidates: Billing, Notifications, Analytics ingestion, Search indexing, Media processing, Live Classroom egress.

Module boundaries and dependency rules are in [Module Boundaries](03-module-boundaries.md).

## Backend Layering

| Layer | Responsibility |
|-------|----------------|
| `Api` | HTTP endpoints, auth middleware, request binding, OpenAPI emission, tenant resolution middleware. |
| `Application` | Use cases (MediatR commands/queries), validation, transactions, pipeline behaviors. |
| `Domain` | Entities, aggregates, value objects, domain services, domain events. |
| `Infrastructure` | EF Core, Valkey, SeaweedFS, Hangfire, OpenTelemetry, external adapters. |
| `Modules.*` | Bounded feature areas, each with their own `Application` / `Domain` / `Infrastructure` internals and a public `Application.Contracts` surface. |

## Multi-Tenancy

| Decision | Initial choice |
|----------|----------------|
| Database | **Single PostgreSQL**, **shared schema**, `tenant_id` column on tenant-owned tables. |
| Tenant resolution | Host header → tenant id resolver, with explicit override for admin/studio and for background jobs. |
| Application enforcement | EF Core global query filter rewriting every tenant-owned query. |
| Defense-in-depth | PostgreSQL Row Level Security (RLS) on every tenant-owned table from day 1. |
| Architecture tests | Automated tests fail the build if a tenant-owned entity is missing the filter / column / policy. |

Full details: [Tenant Isolation](09-tenant-isolation.md).

Future options (deferred): schema-per-tenant for enterprise tenants, read replicas, reporting projections.

## API Strategy

- **REST + OpenAPI** from day one. OpenAPI is generated, not handwritten, and consumed by the frontend SDK.
- **Problem Details (RFC 7807)** for all error responses.
- **Cursor pagination** for list endpoints. Offset pagination is allowed only for admin-bounded lists.
- **Idempotency keys** for `POST` operations that have external side effects (payments, webhooks, send-notification).
- **Optimistic concurrency** for any mutable entity, on an explicit `row_version bigint` column ([ADR-0039](../decisions/0039-optimistic-concurrency-token.md)). `xmin` is not used as a concurrency token.
- **API versioning** via URL prefix: `/api/v1/...`. Breaking changes bump to `/api/v2/...`; non-breaking additions stay on the existing version. See [ADR-0024](../decisions/0024-api-versioning-policy.md), which fixed exactly this `/v1/` vs `/api/v1/` inconsistency.
- **Authentication** via OIDC bearer tokens issued by Keycloak. The native web
  BFF uses openid-client and owns server-side token custody under
  [ADR-0070](../decisions/0070-owned-tenant-bff-sessions.md).
- **Authorization** layered: tenant scope → role/permission → resource ownership where applicable.

GraphQL is not in scope for the MVP. Revisit only when a frontend surface (e.g. studio query workload) demonstrably needs it.

## Database Conventions

| Concern | Rule |
|---------|------|
| Naming | `snake_case` for tables/columns; plural table names (`users`, `course_versions`). |
| Primary keys | Strongly-typed ids backed by `uuid`. |
| Tenant column | `tenant_id uuid not null` on every tenant-owned table; RLS policy enforces it. |
| Audit columns | All six on every `AuditableEntity<TId>` table: `created_at`, `created_by`, `updated_at` (null until the first update), `updated_by` (null), `deleted_at`, `deleted_by`. See [Database Standards § Audit Columns](../standards/05-database.md). |
| Concurrency | `row_version bigint` (CLR `long`) on mutable entities, per [ADR-0039](../decisions/0039-optimistic-concurrency-token.md). Not `xmin`. |
| Migrations | EF Core migrations; every PR includes a paired migration if the schema changes. |
| Soft delete | The **columns** are unconditional (see above); what is opt-in per aggregate is whether it is ever soft-deleted and whether its query filter excludes deleted rows. |

See [Database Standards](../standards/05-database.md).

## Background Jobs and Outbox

```mermaid
flowchart LR
  trans[Module transaction]
  outbox[(outbox table)]
  dispatcher[API OutboxProcessor<br/>BackgroundService]
  bus[In-process event bus]
  ledger[(Shared delivery ledger)]
  consumer[API DeliveryProcessor]
  executor[App-role delivery executor]
  handlers[Integration event handlers]

  trans -- domain change + integration event row --> outbox
  dispatcher -- claim one admitted row --> outbox
  dispatcher -- dispatch --> bus
  bus -- durable acceptance --> ledger
  consumer -- claim one subscription --> ledger
  consumer --> executor
  executor -- inbox before construction --> handlers
  outbox -. mark processed .- dispatcher
```

- All side-effects beyond the database transaction are deferred to **integration events** written to a transactional `outbox` table in the same transaction as the domain change.
- The API-host `OutboxProcessor` polls the outbox and publishes admitted events
  through `IEventBus`. P02b-2 Step 3 implements hosted execution, with
  both independent review rounds complete. P02b-3 Steps 1–5 implement durable
  acceptance and independent subscriber execution with both real defaults Active.
  The [packet record](../roadmap/phase-02b-delivery-log.md#p02b-3-step-6--production-enforcement-and-pr-closeout-2026-10-13)
  owns current enforcement, validation and review status.
- Publication is at-least-once. The transport-owned shared inbox and business
  completion commit together for ordinary database effects; external effects need
  their own idempotency contract under ADR-0046.

Full details: [Events & Outbox](15-event-and-outbox.md).

## Frontend Strategy

- Next.js (App Router) for institution sites, Studio, learner and instructor
  portals, and the proposed marketplace.
- Server Components by default; Client Components only where interactivity needs it.
- On institution sites the API resolves tenant and organization scope from the
  verified host. Web middleware admits public paths using live bootstrap and
  carries no tenant or organization IDs.
- Generated OpenAPI types back four injected SDK GET wrappers. The web app's private
  configured caller owns the trusted API hop.

P02d-4 delivers G25/G31's public API and SDK boundary; P02d-5 delivers G35/G36's
configured caller and middleware admission under
[ADR-0053](../decisions/0053-trusted-public-server-rendering.md).
[Frontend Architecture](14-frontend-architecture.md) owns their detailed contracts.

Detailed conventions: [Frontend Architecture](14-frontend-architecture.md) and [Frontend Architecture Standards](../standards/07-frontend-architecture.md).

## Local Infrastructure

`make dev` brings up the default profile of
[`infra/compose/dev.yml`](../../infra/compose/dev.yml), which
[its README](../../infra/compose/README.md) describes service by service:

```
postgres
seaweedfs            # single dev binary: master + volume + filer + S3 gateway
mailpit
meilisearch
keycloak
livekit
coturn
```

`make dev-gated` adds the `gated` profile — Valkey, Kafka, kafka-ui, Vault, APISIX and
the two Dapr containers ([ADR-0035](../decisions/0035-demand-gated-infrastructure.md)).

Application projects run **outside** containers during active development for fast iteration. CI runs identical container versions.

P02d-5 delivers G33's paired loopback API and native TLS web ingress, with isolated
real-API production-rendering fixtures. The
[accepted local setup](../roadmap/phase-02d-delivery-log.md#local-setup-and-ingress-details)
owns host, certificate and private configuration preparation. P02d-7 delivers
G45's `make demo` lifecycle and browser evidence; the
[Step 4 record](../roadmap/phase-02d-delivery-log.md#p02d-7-step-4--ci-enforcement-and-phase-exit-2026-10-11)
owns completed reviews, CI enforcement and phase-exit verification.

## Observability

Three signals, one correlation id:
- **Structured logs** via Serilog → OTLP → collector.
- **Distributed traces** via OpenTelemetry SDK.
- **Metrics** via OpenTelemetry → Prometheus-compatible exporter.

A `traceparent` header binds frontend → API → background jobs → LiveKit events. Errors surface in Sentry; performance and infra metrics in Grafana.

Full details: [Observability Standards](../standards/10-observability.md).

## Security

- All HTTP behind TLS.
- Strict secure headers (HSTS, CSP, X-Content-Type-Options, Referrer-Policy, etc.).
- Secrets via environment + sealed-secret / cloud secret manager; never in repo.
- Rate limiting on auth and write endpoints.
- File upload validation (MIME sniff + extension + size + virus scan hook).
- Webhook signature verification on every inbound provider webhook.
- LiveKit join tokens scoped per-user, per-room, short TTL.

Full details: [Security Standards](../standards/11-security.md).

## Performance Budgets (initial)

| Surface | Budget |
|---------|--------|
| Public landing page (TTFB) | < 200 ms server, < 1.5 s Largest Contentful Paint |
| Course catalog list | < 300 ms server |
| Lesson player initial load | < 500 ms server |
| API p95 (read) | < 200 ms |
| API p95 (write) | < 500 ms |
| LiveKit join time (token + room) | < 1.5 s |

These are reviewed quarterly. See [Performance Standards](../standards/15-performance.md).
