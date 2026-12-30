<h1 align="center">LearnStack</h1>

<p align="center">
  <strong>A place to learn and teach live online.</strong>
</p>

<p align="center">
  <a href="#quickstart"><strong>Run the demo</strong></a> ·
  <a href="#what-it-does">Product</a> ·
  <a href="docs/roadmap/README.md#execution-order-after-phase-03">Roadmap</a> ·
  <a href=".github/CONTRIBUTING.md">Contribute</a>
</p>

![One foundation. Many ways to teach.](.github/assets/learnstack-banner.svg)

> **Try today.** Browse two branded institution sites in the local demo.
> The paid marketplace pilot is proposed.
> [Current status](#where-it-is-today) · [Pilot plan](docs/roadmap/phase-09a-course-marketplace-pilot.md)

## What it does

LearnStack brings together people who want to learn and people who want to
teach. Through the planned marketplace, learners can find, book and attend
live lessons from independent instructors and institutions. Instructors and
institutions can reach learners and deliver the lessons they offer. Institutions
can also run their own branded education sites on their own domains.

| Who | What you’ll be able to do |
|---|---|
| **Learner** | Find a lesson that fits your goals and schedule, book and pay for it, then join inside LearnStack. |
| **Independent instructor** | Publish lessons under your own name, set your availability and teach online. |
| **Institution** | Reach learners through the marketplace, run a branded site with your own catalog and team, or use both channels. |

The **first paid pilot** is designed around one scheduled, standalone 1:1 online
lesson per order with a group of approved sellers. It tests whether learners can
find a lesson that fits, attend it and book again, and whether sellers can
publish, teach and get paid. Expansion depends on what the pilot proves.
[Platform vision](docs/architecture/01-platform-vision.md) ·
[Proposed product decision](docs/decisions/0049-institution-sites-and-course-marketplace.md)

## Where it is today

- **Available in the local demo.** Explore the English school and yoga studio,
  each with its own branding, locales, catalog, course pages and lesson pages.
  [Two-site delivery](docs/roadmap/phase-02d-walking-skeleton.md)
- **Account and administration.** [Phase 03](docs/roadmap/phase-03-identity-admin.md)
  delivers tenant membership, roles, invitations, Studio administration,
  personal data requests and account closure.
- **Next decision.** [Marketplace pilot feasibility](docs/roadmap/phase-09a-course-marketplace-pilot.md)
  covers one paid, scheduled one-to-one lesson and the seller and payment
  arrangements needed to deliver it. Booking, classroom and checkout remain planned.
  [Execution order](docs/roadmap/README.md#execution-order-after-phase-03)

## Quickstart

Run the seeded institution-site demo from the repository root. It builds the API
and web app locally and prints working links to the demo pages.

### 1. Prepare the tools

Install Docker with **Compose 2.24.4 or newer**, Git, Make, Bash, Python 3, curl, OpenSSL and
[mkcert](https://github.com/FiloSottile/mkcert).

| Tool | Repository requirement |
|---|---|
| .NET SDK | Version floor and roll-forward policy in [backend/global.json](backend/global.json) |
| Node.js | Exactly `22.23.1` per [ADR-0083](docs/decisions/0083-owned-next-response-compression-cleanup.md) |
| pnpm | `9.12.3`, pinned in [frontend/package.json](frontend/package.json) |

<!-- Preserve the original Quickstart link. -->
<a name="3-prepare-local-https-and-start-the-applications"></a>

### 2. Set up local HTTPS

Add these entries to your hosts file.

```text
127.0.0.1 demo-english.learnstack.local demo-yoga.learnstack.local
127.0.0.1 manage.demo-english.learnstack.local manage.demo-yoga.learnstack.local
```

Install local trust and create the leaf certificate. Keep the CA private key
local. The demo uses the ignored leaf and key paths below.

```bash
mkcert -install
mkdir -p .data/tls
mkcert -cert-file .data/tls/public.pem -key-file .data/tls/public-key.pem \
  localhost demo-english.learnstack.local demo-yoga.learnstack.local \
  manage.demo-english.learnstack.local manage.demo-yoga.learnstack.local
```

### 3. Start and explore the demo

```bash
make demo
```

When the terminal prints the links, open the
[English Hero](https://demo-english.learnstack.local:3000/) and
[Anatolia Yoga](https://demo-yoga.learnstack.local:3000/). Compare their catalogs and
open a course and a lesson on each site. The demo starts with public browsing.
For protected account workflows, follow the
[optional tenant sign-in setup](frontend/apps/web/README.md#optional-tenant-sign-in).

Keep the demo running while you browse. Ctrl+C stops the API and web processes
and preserves local infrastructure and data. Run `make down` to stop the
infrastructure as well.

<details>
<summary><strong>Demo lifecycle and seeded data</strong></summary>

`make demo` prepares missing private configuration, including the hop secret,
restores pinned dependencies, checks PostgreSQL before migrations, converges
application data and the development identity realm, then starts the production
build of the API and native HTTPS web. Readiness checks seeded lesson content.
The full inventory belongs to [SeedData](backend/src/LearnStack.Tools.Seeder/SeedData.cs).

Existing values and optional projections must agree. The lifecycle refuses
missing or stale TLS, overlapping runs and foreign listeners. If a hard kill
leaves `.data/demo.lock`, confirm the earlier process tree has stopped before
removing the lock manually.

The demo database grammar accepts `Host`, `Port`, `Database`, `Username` and
`Password`, case-insensitively. Aliases are `Server` for `Host`, `User Name`,
`Userid`, `User Id` and `Uid` for `Username`, and `Pwd` and `Psw` for `Password`.
Quoted values preserve whitespace and semicolons. Double the matching quote to
escape it. Each canonical field may occur once. Host must be `localhost` or
`127.0.0.1`, port defaults to 5432 and must resolve to 5432, and role, password
and database must match the root configuration.
[Validation source](scripts/demo-database.mjs)

`make seed` converges the application data and development realm on their own.
The argument-free .NET Seeder is data-only and requires
`Deployment__Mode=Development`. Use the operator surface for
[production tenant onboarding](docs/runbooks/tenant-onboarding.md).

</details>

<details>
<summary><strong>Existing local configuration and identity secrets</strong></summary>

With an existing private environment, check both secret continuity and private
file permissions before starting the demo. The Keycloak realm guide covers
`KEYCLOAK_WEB_CLIENT_SECRET`, `KEYCLOAK_FEDERATION_ADMIN_SECRET` and
`KEYCLOAK_ACCOUNT_REMOVAL_SECRET`, their matching API values, the stable
authority/issuer pair and recovery for older files. Prepare the private values
before the first `make dev` import and keep them across reruns.
[Realm setup and recovery](infra/keycloak/README.md#secret-continuity-and-recovery)

API startup requires the invitation SMTP settings and encryption key ring,
plus the data export key ring `DataExport__KeyRing`. Migration and API startup
share a separate [Audit witness key](docs/runbooks/data-export.md#provision-the-audit-witness-key).
Keycloak's account verification sender is needed for the full new-recipient journey.
[Invitation configuration](docs/modules/identity/providers.md#configuration-surface-and-source-bindings) ·
[Data export keys](docs/runbooks/data-export.md) ·
[Recipient verification](infra/keycloak/README.md#invitation-email-and-recipient-verification)

</details>

<details>
<summary><strong>Separate processes and CI mode</strong></summary>

Use `make public-api` and `make public-web` in separate terminals for the paired
development workflow. The listeners expose
<http://127.0.0.1:5080/healthz> and <https://localhost:3000/api/healthz>.
They read the same private root source. An optional web `.env.local` projection
must match it. `pnpm dev/start` uses the native web launcher.

Direct API startup uses process or .NET configuration. Set
`ConnectionStrings:Default` (`learnstack_app`),
`ConnectionStrings:OutboxDispatcher` (`learnstack_outbox_admin`),
`Identity:AuthorityId` and `Authentication:Tenant:Issuer`. The API worker checks
dispatcher connectivity at startup. The issuer uses the canonical HTTPS realm
URL, with loopback HTTP allowed in `Development`. Its development default is
`http://localhost:8080/realms/learnstack`.
[Identity deployment](docs/modules/identity/README.md#global-implementation-and-deployment)

To reproduce the CI demo lifecycle, use a fresh checkout with a disposable
configuration and artifact directory. Install the managed Chromium browser
from `frontend/` with `pnpm exec playwright install --with-deps chromium`, then
run `make demo DEMO_MODE=ci` from the root.
[Browser and Lighthouse proof](frontend/README.md#seeded-browser-and-lighthouse-proof)

</details>

[Local setup and troubleshooting](.claude/skills/local-dev-setup/SKILL.md) ·
[Compose services](infra/compose/README.md)

### Everyday commands

On a fresh checkout, `make install` also creates a private root `.env`.
It generates the account removal credential, audit witness key and separate
encryption keys for exports and invitations. Development invitation mail goes
to local Mailpit. Preserve existing files and keys. For an older checkout,
follow the [configuration guide](.claude/skills/local-dev-setup/SKILL.md)
before starting the API.

| Command | Purpose |
|---|---|
| `make help` | List available tasks. |
| `make install` | Enable repository hooks and restore .NET tools, backend dependencies and frontend packages. |
| `make hooks` | Install the optional repository Git hooks. |
| `make demo` | Build/start the seeded production sites; Ctrl+C preserves local data. |
| `make dev` | Start the default local infrastructure. |
| `make migrate` | Apply platform/module migrations and install or verify an explicitly configured [identity authority](docs/modules/identity/README.md#global-implementation-and-deployment). |
| `make test` | Restore dependencies and run backend, frontend and script checks. Requires Docker. |
| `make test-scripts` | Check local demo setup, connection strings, CLI execution and seed administration. |
| `make lint` | Check backend formatting, frontend lint and documentation. |
| `make down` | Stop infrastructure while preserving its data volumes. |

The service inventory and optional `gated` profile live in
[infra/compose/README.md](infra/compose/README.md).

## How it fits together

**A modular monolith** runs in one ASP.NET Core host with explicit module
boundaries and a PostgreSQL `DbContext` per module. One Next.js product app houses
institution sites, Studio and portals. The proposed marketplace uses the same
app with its own public listing projection and commerce authority.
[Technical architecture](docs/architecture/04-technical-architecture.md) ·
[Marketplace boundaries](docs/architecture/34-course-marketplace-scoping.md)

| Layer | Choice | Current scope |
|---|---|---|
| Backend | .NET 10 · ASP.NET Core · EF Core · MediatR | Foundation and domain modules implemented |
| Database | PostgreSQL 18 | Migrations, tenant / organization RLS and integration proofs |
| Frontend | Next.js 15 · React 19 · TypeScript | Localized public pages, bounded protected account surfaces and generated SDK |
| Observability | OpenTelemetry · Serilog → OTLP | Cross-cutting backend instrumentation implemented |
| Identity | Keycloak | Tenant API bearer boundary, real issuance, safe development realm reconciliation and optional native BFF sign-in |
| Storage and search | SeaweedFS · PostgreSQL full-text search | Planned for content and media in [Phase 04](docs/roadmap/phase-04-cms-media-pages.md) |
| Live classroom | LiveKit through a provider adapter | Planned in [Phase 08c](docs/roadmap/phase-08c-classroom.md), with Cloud as the initial target and a self-hosted path |

Infrastructure grows against explicit triggers. The running foundation uses
`InProcessEventBus`, `InMemoryCacheService`, `ConfigurationSecretProvider` and
`NullEntitlementProvider`. Adapter ownership and activation conditions live in
[Infrastructure Stack Standards](docs/standards/20-infrastructure-stack.md) and
[ADR-0035](docs/decisions/0035-demand-gated-infrastructure.md).

**Deployment wiring is distinct from product readiness.** `Development` and `SaaS`
have current backend wiring. `Dedicated`, `SelfHostedOnline` and
`SelfHostedAirGapped` are prepared seams pending
[Phase 11](docs/roadmap/phase-11-production-hardening.md).
[LearnStack Hub](https://github.com/HodeTech/LearnStack-Hub) is the separate operator
control plane. Its boundary is explicit: it stores tenant metadata, never tenant
content, and communication goes through named adapters
([ADR-0034](docs/decisions/0034-hub-contract-surface-invariant.md)).

## How this codebase defends itself

- **Isolation reaches the database.** Tenant context, EF query filters and PostgreSQL
  RLS work together. Isolation tests run as `learnstack_app`, the same non-bypass role
  used by the API. [Database standard](docs/standards/05-database.md).
- **Required business audit records commit with their changes.** The business
  transaction owns durability; unclassified operations fail closed.
  [Audit write path](docs/decisions/0044-audit-write-path.md).
- **Architecture claims have executable checks.** Module boundaries, isolation
  conventions and documentation claims are checked against a named
  [test catalogue](docs/standards/21-architecture-tests-catalogue.md).
- **Verification includes failure cases.** The suites exercise planted violations and
  mutations as well as successful paths. CI rejects skipped backend tests; the
  [workflow](.github/workflows/ci.yml) defines the current checks.

## What is in the repository

```text
backend/
  src/            API, shared kernel, infrastructure and domain modules
  tests/          Unit, architecture, contract and integration suites
  analyzers/      LearnStack Roslyn analyzers
frontend/
  apps/web/       Institution catalog, courses, lessons and protected account flows
  packages/       Shared config, UI and generated API SDK
infra/            Compose stack and service configuration
scripts/          Seed and verification helpers
docs/             Architecture, decisions, standards, roadmap and module specs
```

## Where to start

| Your question | Start here |
|---|---|
| What are we building, and for whom? | [Platform vision](docs/architecture/01-platform-vision.md) · [MVP scope](docs/architecture/05-mvp-scope.md) |
| How will the marketplace work? | [Pilot plan](docs/roadmap/phase-09a-course-marketplace-pilot.md) · [Marketplace scoping](docs/architecture/34-course-marketplace-scoping.md) |
| What works today, and what comes next? | [Execution order](docs/roadmap/README.md#execution-order-after-phase-03) · [Phase 03](docs/roadmap/phase-03-identity-admin.md) |
| How do I contribute? | [Contributing](.github/CONTRIBUTING.md) · [Working agreement](CLAUDE.md) · [Engineering standards](docs/standards/README.md) |
| Why was a decision made? | [ADR index](docs/decisions/README.md) |
| How are institutions isolated? | [Tenant isolation](docs/architecture/09-tenant-isolation.md) · [Tenancy module](docs/modules/tenancy/README.md) |
| How does customization work? | [Customization model](docs/architecture/32-tenant-customization-model.md) · [Module spec](docs/modules/customization/README.md) |
| How are courses and lessons modeled? | [Education module](docs/modules/education/README.md) |
| How is the audit trail built? | [Audit subsystem](docs/architecture/31-audit-subsystem.md) · [Audit module](docs/modules/audit/README.md) |
| What belongs in the Hub? | [Hub architecture](docs/architecture/24-learnstack-hub.md) · [Deployment models](docs/architecture/25-deployment-models.md) |
| What does a term mean here? | [Glossary](docs/glossary.md) |

<details>
<summary><strong>Every architecture document</strong> — browse by topic</summary>

**Strategy and shape** ·
[01 Platform Vision](docs/architecture/01-platform-vision.md) ·
[02 Domain Model](docs/architecture/02-domain-model.md) ·
[03 Module Boundaries](docs/architecture/03-module-boundaries.md) ·
[04 Technical Architecture](docs/architecture/04-technical-architecture.md) ·
[05 MVP Scope](docs/architecture/05-mvp-scope.md) ·
[06 Extension Model](docs/architecture/06-extension-model.md) ·
[11 Extension Points](docs/architecture/11-extension-points.md) ·
[19 MVP Vertical Slice](docs/architecture/19-mvp-vertical-slice.md)

**Platform substrate** ·
[09 Tenant Isolation](docs/architecture/09-tenant-isolation.md) ·
[10 Cross-Module Contracts](docs/architecture/10-cross-module-contracts.md) ·
[15 Events and Outbox](docs/architecture/15-event-and-outbox.md) ·
[28 Platform Tenant + Organization](docs/architecture/28-platform-tenant-organization.md) ·
[31 Audit Subsystem](docs/architecture/31-audit-subsystem.md) ·
[32 Tenant Customization Model](docs/architecture/32-tenant-customization-model.md) ·
[33 Cross-Cutting Concerns](docs/architecture/33-cross-cutting-concerns.md)

**Product surfaces** ·
[12 Localization](docs/architecture/12-localization.md) ·
[13 Identity and Authentication](docs/architecture/13-identity-and-auth.md) ·
[14 Frontend Architecture](docs/architecture/14-frontend-architecture.md) ·
[16 Media Pipeline](docs/architecture/16-media-pipeline.md) ·
[17 Page Builder](docs/architecture/17-page-builder.md) ·
[20 Search](docs/architecture/20-search.md) ·
[21 Feature Flags and Entitlements](docs/architecture/21-feature-flags.md) ·
[23 Data Protection (KVKK / GDPR)](docs/architecture/23-data-protection.md) ·
[34 Course Marketplace Scoping](docs/architecture/34-course-marketplace-scoping.md)

**Live classroom** ·
[07 In-App Live Classroom](docs/architecture/07-in-app-live-classroom.md) ·
[08 Cost Model](docs/architecture/08-livekit-cost-model.md) ·
[18 WebRTC Build vs Adopt](docs/architecture/18-webrtc-build-vs-adopt.md)

**Hub, deployment and edge** ·
[22 Custom Domains](docs/architecture/22-custom-domains.md) ·
[24 LearnStack Hub](docs/architecture/24-learnstack-hub.md) ·
[25 Deployment Models](docs/architecture/25-deployment-models.md) ·
[26 Hybrid License Model](docs/architecture/26-hybrid-license-model.md) ·
[27 Custom Domain + TLS](docs/architecture/27-custom-domain-tls.md) ·
[29 Dapr Integration](docs/architecture/29-dapr-integration.md) ·
[30 API Gateway (APISIX)](docs/architecture/30-api-gateway.md)

</details>

### Documentation layout

| Directory | Purpose |
|---|---|
| [`docs/architecture/`](docs/architecture/01-platform-vision.md) | Product and system concepts; browse the complete index above. |
| [`docs/decisions/`](docs/decisions/README.md) | Architectural decisions, their context and consequences. |
| [`docs/standards/`](docs/standards/README.md) | Engineering rules and their enforcement status. |
| [`docs/roadmap/`](docs/roadmap/README.md) | Dependency-ordered phases, decision gates and delivery records. |
| [`docs/modules/`](docs/modules/tenancy/README.md) | Module contracts, permission matrices and audit coverage. |

## Conventions

<p align="center">
  <a href="https://github.com/HodeTech/LearnStack/actions/workflows/ci.yml"><img src="https://github.com/HodeTech/LearnStack/actions/workflows/ci.yml/badge.svg?branch=main" alt="Main branch CI status"></a>
</p>

Documentation is **English**; diagrams use **Mermaid** with a text fallback.
Commits follow **Conventional Commits**. The glossary, ADRs, standards and roadmap
each own their respective facts; other documents link to those sources.
See [Contributing](.github/CONTRIBUTING.md), the
[documentation standard](docs/standards/13-documentation.md) and
[review standard](docs/standards/17-code-review.md) before opening a pull request.
