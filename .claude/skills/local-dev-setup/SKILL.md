---
name: local-dev-setup
description: >
  Bring up the LearnStack local stack — Postgres, Keycloak (two realms),
  SeaweedFS, LiveKit OSS, Meilisearch, Mailpit, Coturn by default, and Valkey,
  Kafka, kafka-ui, Vault, APISIX and the two Dapr services behind the `gated` profile — via
  Docker Compose V2 plus the project's `make dev` orchestrator. USE FOR: first-time
  workstation setup, restoring a broken local environment, switching between
  `DeploymentMode` for testing. DO NOT USE FOR: production deployment (separate
  topic), CI environment configuration (integration uses Testcontainers; P02d-7
  owns the compose-backed demo), or
  cloud / managed equivalents (those are deployment-mode-specific composition).
---

# Local development setup

## Purpose

Stand up a full LearnStack stack on a developer workstation so backend + frontend
can run against real Postgres / Keycloak / SeaweedFS / LiveKit / Meilisearch —
the same components production uses. Valkey, Kafka, kafka-ui, Vault, APISIX and Dapr sit
behind the `gated` profile per
[ADR-0035](../../../docs/decisions/0035-demand-gated-infrastructure.md): nothing
the backend runs today calls them, so `make dev` starts 7 services and
`make dev-gated` starts all 14
([12-infrastructure.md § Local Infrastructure](../../../docs/standards/12-infrastructure.md),
[20-infrastructure-stack.md](../../../docs/standards/20-infrastructure-stack.md)).

## When to use

- New workstation; first checkout.
- The local stack is in a broken state (port collisions, stale containers, lost
  volumes).
- You need to exercise one of the five real deployment-mode values locally:
  `Development`, `SaaS`, `Dedicated`, `SelfHostedOnline`, or
  `SelfHostedAirGapped`.
- You want to inspect the current deployment-mode composition paths. The Hub
  entitlement adapter is Phase 02c work, not a current local mode dependency.

## When not to use

- Production deployment. Topic for ops runbooks, not this skill.
- CI configuration. Integration uses Testcontainers; P02d-7 separately owns
  the isolated compose-backed demo and browser/audit job.
- Cloud-managed services (AWS RDS, Confluent Cloud). Composition is similar but
  config differs; out of scope.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Docker Desktop | Yes | Required for every container. |
| .NET 10 SDK | Yes | `dotnet --version` returns `10.0.x`. |
| OpenSSL CLI | Yes for frontend tests | Isolated TLS fixtures generate temporary certificates without installing trust. |
| Node 22.23.1 + pnpm 9.12.3 | Yes | The exact qualified tuple is enforced by the frontend installer and producer; see [ADR-0083](../../../docs/decisions/0083-owned-next-response-compression-cleanup.md). |
| Deployment mode | Yes | `Development` (default) / `SaaS` / `Dedicated` / `SelfHostedOnline` / `SelfHostedAirGapped` (per [Standards 12 § Deployment Modes](../../../docs/standards/12-infrastructure.md)). |
| Selected private `.env` (gitignored) | Yes before stack startup | `.env.example` is the template; preserve existing secrets and private file permissions. |

## Workflow

### Step 1: Prereqs

```bash
dotnet --version       # 10.0.x
node --version         # exactly 22.23.1
pnpm --version         # exactly 9.12.3
docker info >/dev/null && echo "docker OK"
```

If any of these is missing, install:

- .NET 10 SDK: <https://dotnet.microsoft.com/download>
- Node: use Volta or fnm; `frontend/package.json` requires exactly `22.23.1`.
- pnpm: `corepack enable`; `frontend/package.json` pins `pnpm@9.12.3`.
- Docker Desktop: <https://www.docker.com/products/docker-desktop>.

### Step 2: Clone + restore

```bash
git clone <repo> learnstack
cd learnstack

make install              # creates a missing .env, enables hooks and restores tools and packages
```

The private file starts with the Development client defaults and loopback
Mailpit. On creation the generator supplies a paired account removal
credential, a separate audit witness key and independent export and invitation
encryption rings. Retain each key for the lifetime of its data. For existing
files, compare the template names and follow the [provider setup](../../../docs/modules/identity/providers.md)
to add any missing rings. Check existing web and federation client credentials
against the realm before startup. Both federation secret names must agree.

Use the guarded installer for frontend restoration; raw `pnpm install` refuses
before dependency mutation. Follow the [framework maintenance guide](../../../frontend/framework/next-response-cleanup/README.md)
for an intentional lockfile update or correction regeneration.
See [Account removal client](../../../docs/runbooks/account-removal-client.md)
for credential setup.

Never overwrite an existing private source or regenerate its BFF secret on a
routine rerun. For a legacy source, first verify it is your regular, nonsymlink,
single-link file, then explicitly set `chmod 600 .env` and add a missing key.
The tool refuses shared permissions; Makefile creation does not repair them.
Follow [secret continuity and recovery](../../../infra/keycloak/README.md#secret-continuity-and-recovery)
if the selected source disagrees with an existing confidential client. Keep its
contents out of tool output, command arguments and committed files.

### Step 3: Bring up the stack

Optional native back-channel logout follows the
[realm setup recipe](../../../infra/keycloak/README.md#native-back-channel-logout).
It is explicitly disabled by default. Before enabling it, the operator runs
`make backchannel-tls`, supplies the existing native certificate's public root
through `LEARNSTACK_BFF_BACKCHANNEL_NATIVE_CA`, and adds every agreed callback
setting without replacing private values. `make dev` prepares the public-only
Keycloak trust directory before Compose; seed/demo share the same read-only
preflight. Follow that recipe for TLS/conflict failures, saturation and actual
managed-family restart; never evict fences or reclaim by PID/lock age.

```bash
make dev        # the daily loop: 7 services, the ones the backend can call
make dev-gated  # all 14, including Valkey, Kafka, kafka-ui, Vault, APISIX and Dapr
```

`make dev` starts infrastructure only. Apply migrations and seed first:

```bash
make seed
```

P02d-5 Step 1 supplies the paired loopback launcher. Follow
[README Quickstart](../../../README.md#3-prepare-local-https-and-start-the-applications)
for `make public-env`, explicit mkcert trust/leaf creation and manual hosts aliases.
Then run `make public-api` and `make public-web` in separate terminals. The API
helper loads application/dispatcher database credentials and the paired hop
network/secret;
the web launcher captures native socket provenance before Next. Neither script
shell-evaluates `.env`, edits hosts or installs trust. The optional web projection
must match the root private source. README Quickstart owns the
[closed local demo database grammar](../../../README.md#3-prepare-local-https-and-start-the-applications)
and its supported field aliases; it does not promise general Npgsql parsing.

**Native entry configuration.**
[ADR-0078's exact callback/origin contract](../../../docs/decisions/0078-native-session-scope-and-self-entry.md#selection-refresh-and-host-transition)
adds management hosts to the existing two public hosts. Explicit local hosts
aliases and trusted TLS leaves must cover `demo-english.learnstack.local`,
`demo-yoga.learnstack.local`, `manage.demo-english.learnstack.local` and
`manage.demo-yoga.learnstack.local`; no script installs system aliases or CA
trust. Provider callback/post-logout registrations and native origin admission
must match those exact HTTPS origins, without wildcards. Follow the
[realm guide](../../../infra/keycloak/README.md#tenant-client-contract) for the
fixed native web scope and bounded warm reconciliation.

With `LEARNSTACK_BFF_ENABLED=true`, the native loader requires
`LEARNSTACK_BFF_ISSUER`, `KEYCLOAK_WEB_CLIENT_SECRET`, `Identity__AuthorityId` and
`Identity__NativeSession__CurrentSecret`. Defined values in the private root
`.env`, optional web `.env.local` and process environment must agree. The native
source secret is a separate random 32-byte canonical base64url value, distinct
from `LEARNSTACK_PUBLIC_HOP_SECRET`; the AuthorityId must match the installed API
authority. Preserve existing values. These are private runtime inputs, never
public configuration, build inputs or browser code.

`make public-api` selects the exact native API keys from those same sources:
`Identity__NativeSession__CurrentSecret`, `Identity__NativeSession__PreviousSecret`,
`Identity__NativeSession__PreviousRetiresAt`, `Identity__NativeSession__HttpsPort`
and `Identity__SelfBootstrap__Enabled`. Conflicting or blank supplied values
refuse before launch; the API validates their formats and relationships.
The launcher supplies HTTPS port 3000 when absent, but generates no native secret
and does not enable self-bootstrap. The issuer/AuthorityId pair must also be
complete in each source that supplies either key. Use
[Security's qualified rotation contract](../../../docs/standards/11-security.md#native-scope-and-global-self-admission)
for current/previous secret handling. The
[phase Status block](../../../docs/roadmap/phase-03-identity-admin.md) owns native
activation and qualification; configuration alone proves neither.

**Ordinary API startup.** `dotnet run` does not load `.env`. For an API-only
session, supply `ConnectionStrings:Default` (`learnstack_app`) and
`ConnectionStrings:OutboxDispatcher` (`learnstack_outbox_admin`) through environment
or the project's `learnstack-api-dev` user-secrets store. The mandatory API worker
resolves its guarded source and verifies dispatcher connectivity at startup.
Also supply `Identity:AuthorityId` (`Identity__AuthorityId`) and
`Authentication:Tenant:Issuer` (`Authentication__Tenant__Issuer`) matching the
installed deployment authority, following
[Identity deployment](../../../docs/modules/identity/README.md#global-implementation-and-deployment).
Authority qualification is mandatory before the API accepts requests.
The dispatcher credential belongs only to the API; every Seeder invocation uses
an explicit application-role runtime environment, and the web launcher receives no
database credential. Both empty hop lists remain
valid in every mode; a network-only or secret-only configuration is refused.
The application connection must name `learnstack_app`; the data-source guard also
refuses direct or transitive BYPASSRLS/superuser access. Migration credentials
never enter either application launch recipe.

**P03-2 source configuration.** The confined authorization/
evidence sources use the same application role, not new credentials or roles.
[Standard 05's source ledger](../../../docs/standards/05-database.md#authorization-and-evidence-source-ledger)
owns the coupled backend configuration pair, Development-only direct-PostgreSQL
derivation and explicit non-Development requirement;
[Standard 12](../../../docs/standards/12-infrastructure.md#authorization-and-evidence-topology)
owns operational topology. Startup qualifies the installed authority and actual
database identity before admitting source use. Owned seed/demo runtime children
receive the selected authority and connection pair, with the existing
`Deployment__Mode=Development` for their direct local stack; their restore/build
and manifest children receive no runtime authority or database credentials.
The Seeder shares one process-owned evidence source across per-act providers.
Direct CLI use must supply the authority pair and explicit auxiliary pair unless
explicit Development permits supported direct-PostgreSQL derivation; the tool
does not load `.env`. Follow [seed-tenant](../seed-tenant/SKILL.md) for its exact
startup contract. Do not expose these values to the web, silently accept a
partial pair, or mistake extra client pools for PgBouncer backend reservation.
The local API configuration loader selects a complete explicit process
authorization/evidence pair atomically over the selected root-file pair.
When both process keys are absent, the root-file pair is used. Partial, empty or
whitespace process values refuse before the API child starts; sources never fill
one another's missing partner. The constructed runtime preserves selected strings
exactly and imports neither partner from its ambient prerequisite environment.
The owned demo separately retains its selected-stack conflict check: explicit
process values cannot disagree with values present in its selected private file.
The phase Status block owns current qualification and review state.

**`make migrate` runs as `learnstack_migration`, not as the API's role.** From
Phase 02a Packet 6 the stack provisions four database roles on the first boot of
a fresh `postgres-data` volume
([ADR-0003 Amendment 3](../../../docs/decisions/0003-tenant-isolation-defense-in-depth.md)):
`learnstack_migration` owns every table, `learnstack_app` is what the API
connects as, and `learnstack_platform` / `learnstack_outbox_admin` hold audited
bypasses. The four roles/passwords and baseline connection strings are in
`.env.example`, and their privileges are not interchangeable. Two confined roles join
them: `learnstack_identity_ingress` (provider intake) and `learnstack_identity_rebind`,
the offline issuer-rebind tool's role, whose connection string is never a stack or host
setting ([runbook](../../../docs/runbooks/identity-issuer-rebind.md)). The accepted
P03-2 application-role sources do not expand this role set. Running migrations as the
runtime role would make it the table owner, which is the arrangement
`FORCE ROW LEVEL SECURITY` exists to defeat.

**A volume created before that packet has no roles**, and nothing says so: init
scripts do not re-run, `make dev` reports healthy, and `make migrate` fails with
`password authentication failed`. Recovery is in
[`infra/compose/README.md`](../../../infra/compose/README.md) — `make clean` then
`make dev`, or apply `02-create-roles.sql` by hand, which is idempotent.

What `make dev` expands to:

```bash
node scripts/compose.mjs selected up -d
```

The wrapper selects the explicit environment/project, prepares the public-only
Keycloak trust directory and injects its computed trust digest for `up`.
Running Docker Compose directly bypasses that preparation and cannot replace
`make dev` when native back-channel logout is enabled.

The canonical service inventory — image, local endpoint and default credentials
for every service in the stack — lives in
[`infra/compose/README.md`](../../../infra/compose/README.md), grouped by the
Phase 01 packet that introduced each one. It is not repeated here; a second copy
is a second thing to keep true, and this file has no way to notice when
`dev.yml` changes.

Four properties of that inventory matter while you are setting up:

- **Every published port binds `127.0.0.1`, never `0.0.0.0`** — see
  [Infrastructure Standards § Published ports](../../../docs/standards/12-infrastructure.md).
- **Kafka and the Dapr placement service publish nothing.** They are reached
  over the compose network only; nothing on the host speaks to them directly.
- **Seven of the fourteen do not start by default.** Valkey, Kafka, kafka-ui,
  Vault, APISIX and the two Dapr services sit behind the `gated` compose
  profile: nothing the backend runs today calls any of them, and their adapters
  land in Phase 11 against written triggers
  ([ADR-0035](../../../docs/decisions/0035-demand-gated-infrastructure.md)).
  `make down` and `make clean` stop the gated ones too — a profile-less teardown
  silently leaves them running, which is why every teardown target carries
  `--profile '*'`.
- **Neither application host is a compose service.** `LearnStack.Api` runs on
  loopback HTTP through `make public-api` (5080), and the native web listener runs
  on loopback HTTPS through `make public-web` (3000).

To inspect selected services without printing resolved credentials, ask the stack:

```bash
docker compose --env-file .env -f infra/compose/dev.yml config --services
```

Do not publish complete resolved Compose configuration: it contains private
environment values.

### Step 4: First-run bootstrap

`make seed` starts the selected stack, waits for PostgreSQL before migrations,
checks all seven default services and both Keycloak realm issuers, and — since
Phase 02a Packet 7 — writes the two
demo tenants. One command from a clean checkout.

[SeedData](../../../backend/src/LearnStack.Tools.Seeder/SeedData.cs) owns the exact
inventory. P02d-2 supplies the two tenants, organizations/host mappings, locales,
built-in and tenant-authored definitions, branding and Course/Lesson content.
[seed-tenant](../seed-tenant/SKILL.md) owns convergence, mismatch handling and future
data scope. A completed rerun is write/audit-neutral; a divergent run fails without
overwriting or resetting authored state. Public reads are delivered by P02d-4;
P02d-6 delivers pages, and P02d-7 starts them with `make demo` after the manual
TLS/hosts prerequisite. Seed alone does not start a renderer.

P02d-7 also supplies isolated CI mode over the same production lifecycle. In a
fresh checkout without root `.env`, web `.env.local` or `artifacts/public-demo`:

```bash
node frontend/scripts/install-frontend.mjs
(cd frontend && pnpm exec playwright install --with-deps chromium)
make demo DEMO_MODE=ci
```

This creates disposable private TLS/configuration and a unique tmpfs-backed
Compose project, then runs nine browser pages and 27 Lighthouse audits with its
Keycloak stopped. It removes only owned resources and requires successful cleanup.
Follow [run-tests-locally](../run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse)
for fresh artifacts, receipts and prerequisites. Manual hosts/CA trust remains the
human local-mode prerequisite; CI mode does not modify system hosts or trust.

### Step 5: Verify

```bash
# API health
# 5080 is the `http` launch profile's applicationUrl (Properties/launchSettings.json).
curl -fsS http://localhost:5080/healthz | jq

# APISIX (gateway pass-through; only after `make dev-gated` and while the API runs)
curl -fsS http://localhost:9080/healthz | jq

# Keycloak realms
open http://localhost:8080/realms/learnstack/account
open http://localhost:8080/realms/learnstack-hub/account

# SeaweedFS filer UI (replaces the MinIO console of the prior stack)
open http://localhost:9001       # S3 access: learnstack / learnstack-dev-secret

# Web HTTPS readiness after the paired launcher and explicit CA trust.
curl -fsS https://localhost:3000/api/healthz
```

P02d-5 delivers native ingress/TLS, live-host bootstrap and enabled-locale entry.
P02d-6 supplies public page composition and P02d-7 supplies the narrow two-host
browser/Lighthouse proof. TLS socket tests with isolated trust roots remain
separate from browser evidence and P6's recorded manual accessibility checks.

### Step 6: Switch deployment modes locally

For an API-only run, set `Deployment__Mode` in the shell that runs `dotnet run`,
or `Deployment:Mode` in its user-secrets store, to flip the mode. The paired
`make public-api` recipe explicitly selects Development; it is not a deployment
mode switch. Editing `.env` does nothing: it has no
mode key, and `dotnet run` reads no `.env` (Step 3). The committed value is
`Development`, under `Deployment:Mode` in `appsettings.Development.json`, and the
composition root refuses to start without the key rather than defaulting it. The mode
changes the composition paths that already exist, such as error tracking and telemetry.
It does not make the demand-gated Dapr adapters exist early:

| Value | What happens |
|-------|--------------|
| `Development` (default) | Current fully wired local mode; no network telemetry or external error tracker. |
| `SaaS` | Current SaaS composition paths, including Sentry/OTLP when configured. Hub entitlement wiring arrives in its owning phase. |
| `Dedicated` | A prepared composition seam, not an end-to-end supported deployment until its Phase 11 integration suite exists. |
| `SelfHostedOnline` | A prepared composition seam; phone-home and signed-license entitlement wiring land in their owning phases. |
| `SelfHostedAirGapped` | Current composition suppresses network telemetry and uses local-file error tracking; full air-gapped entitlement wiring remains phase-owned. |

For **every** value today, the three demand-gated ports still resolve to
`InProcessEventBus`, `InMemoryCacheService`, and
`ConfigurationSecretProvider`. `DaprEventBus`, `DaprCacheService`, and
`DaprSecretProvider` land in Phase 11 only after their ADR-0035 triggers fire.

After changing the mode for an API-only run, stop and rerun that process. Keep its
separately configured runtime credential. For the paired renderer workflow, restart
with `make public-api` so its child-only database and hop configuration is retained:

```bash
# In the paired API terminal, press Ctrl+C, then:
make public-api
```

### Step 7: Common troubleshooting

| Symptom | Fix |
|---------|-----|
| `Bind for 127.0.0.1:5432 failed: port is already allocated` | Stop your local Postgres, or stop the other compose project holding the port — host ports are fixed in `dev.yml`, so two projects cannot both bind them. |
| `relation "tenants" does not exist` | The owning Tenancy migrations have not landed or were not applied; check the active phase plan before adding an ad-hoc target. |
| `unable to read app.tenant_id` | The `DbCommandInterceptor` tenant-context guard is unwired, or `TransactionBehavior` did not issue the `SET LOCAL` pair. It is deliberately **not** a connection-checkout interceptor — checkout precedes `BEGIN`. |
| Keycloak realm not found | Verify the selected project, private source and Keycloak health/import. Fresh realms import on provider startup; a populated realm needs the shared bounded reconciliation from `make seed`. Follow the [realm guide](../../../infra/keycloak/README.md#fresh-import-and-warm-upgrade); do not wipe data as upgrade recovery. |
| `missing_web_secret` / `secret_conflict` | Follow [secret continuity and recovery](../../../infra/keycloak/README.md#secret-continuity-and-recovery); preserve the confidential client and existing accounts. |
| `lock_busy` | Follow [lock recovery](../../../infra/keycloak/README.md#lock-recovery); never delete a lock solely because it is old. |
| A non-Development mode fails startup | Check that mode's required Sentry/telemetry configuration and [current readiness](../../../docs/architecture/25-deployment-models.md#supported-today-versus-prepared-seam). Every mode currently uses `NullEntitlementProvider`; starting Hub does not supply the Phase 02c adapter. |
| LiveKit join fails with TURN error | coturn not reachable from the browser; check firewall + container network. |

### Step 8: Tear-down

```bash
make down                     # stops containers, keeps volumes
make clean                    # stops containers AND removes volumes (lose data)
```

The `clean` target is destructive; only use when you genuinely want a fresh
state.

## Validation

[ADR-0053](../../../docs/decisions/0053-trusted-public-server-rendering.md)
and the [P5 package](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-5-decision-package-2026-10-08)
own the accepted host/TLS/transport contract. P02d-7 supplies foreground `make demo`
and CI browser/audit mode. Follow README Quickstart for production-build launch,
owned cleanup, retained local data and stale-lock handling. The packet's Step 4
record and CONTRIBUTING own real CI receipts and required-check activation.

- `make dev` exits 0; after starting the API separately, `/healthz` responds 200.
- After `make dev-gated` and with that API running, APISIX forwards `/healthz`.
- After explicit local trust/leaf setup, the native HTTPS `/api/healthz` returns 200.
- Direct stock Next cannot authenticate forged ingress carriers; ordinary
  `pnpm dev/start` use the mandatory launcher.
- Keycloak login works for both realms.
- `dotnet test backend/tests/LearnStack.Tests.Integration` passes against its
  independently provisioned Testcontainers databases; it does not use the dev
  Compose database. P7's demo proof separately exercises the Compose topology.

## Common pitfalls

- **Confusing compose and test ports.** The dev compose stack publishes loopback
  5432; Testcontainers chooses a random host port. They can coexist. P5's native
  renderer fixtures instead require free 3000/3011 and fail on collision without
  stopping an existing developer process.
- **Editing `.env.example`.** That file is the **template**; commit changes only
  if the project's default really should change. Your local overrides go in
  `.env` (gitignored).
- **Expecting Dapr in the daily loop.** `make dev` deliberately omits the gated
  sidecar. Use `make dev-gated` only when inspecting the future adapter stack;
  the backend still resolves the in-process/default ports today.
- **Hardcoded localhost in code.** Reads URLs from config (`IOptions<HubOptions>`,
  `IOptions<KeycloakOptions>`). Anything else is wrong.
- **Assuming a non-development enum value selects Vault today.** All modes still
  resolve `ConfigurationSecretProvider`; the Vault-backed adapter is Phase 11
  work and must not be claimed before it is wired and tested.
- **`docker compose down -v` by accident.** That destroys volumes. Use
  `down` (no `-v`) for routine restarts.
