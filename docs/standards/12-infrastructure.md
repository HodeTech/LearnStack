# 12 — Infrastructure Standards

**Status:** Active
**Derives from:** [ADR-0002 Initial Architecture](../decisions/0002-initial-architecture.md),
[ADR-0005 Live Classroom Media Stack](../decisions/0005-live-classroom-media-stack.md),
[ADR-0038 Cross-Cutting Port and Event Contracts](../decisions/0038-cross-cutting-port-and-event-contracts.md),
[ADR-0015 API Gateway: APISIX](../decisions/0015-api-gateway-apisix.md),
[ADR-0019 LearnStack Hub](../decisions/0019-learnstack-hub.md),
[ADR-0020 Triple Deployment + Hybrid License](../decisions/0020-triple-deployment-hybrid-license.md),
[ADR-0029 Object Storage — SeaweedFS](../decisions/0029-object-storage-seaweedfs.md),
[ADR-0030 Redis-Compatible Store — Valkey](../decisions/0030-redis-compatible-store-valkey.md),
[ADR-0031 PostgreSQL — Start on 18.x](../decisions/0031-postgresql-major-version.md),
[ADR-0076 Live Scoped Authorization](../decisions/0076-live-scoped-authorization.md),
[ADR-0077 Trusted Authorization Evidence](../decisions/0077-trusted-authorization-evidence.md).

How LearnStack is built, packaged, deployed, configured, and observed at the
infrastructure level. The application-code rules for the foundation building blocks
(Dapr `IEventBus` / `ICacheService` / `ISecretProvider`, APISIX, the Hub HTTPS surface,
the entitlement projection, outbox / inbox) live in
[20-infrastructure-stack.md](20-infrastructure-stack.md); this standard covers the
*operational* concerns: containers, environments, CI/CD, database operations,
observability, DR, deployment models.

## Environments

| Environment | Purpose |
|-------------|---------|
| `local` | Developer workstation. Docker Compose. |
| `ci` | CI runners. Ephemeral. |
| `dev` | Shared dev environment for backend/frontend integration. |
| `staging` | Pre-production rehearsal. Same shape as production, smaller scale. |
| `production` | Live. |

Configuration differences are explicit and documented.

## Deployment Modes

[ADR-0020](../decisions/0020-triple-deployment-hybrid-license.md) defines three
production models. Self-Hosted has online and air-gapped variants, giving five
`DeploymentMode` values including local development.

**Target wiring.** Every mode currently registers `NullEntitlementProvider`.
[Demand-Gated Building Blocks](20-infrastructure-stack.md#demand-gated-building-blocks)
owns the activation triggers. See
[Deployment Models](../architecture/25-deployment-models.md#supported-today-versus-prepared-seam)
for current readiness.

| Mode | Owner of infra | Target Hub presence | Target entitlement source |
|------|----------------|---------------------|---------------------------|
| `Development` | Developer workstation | none | `NullEntitlementProvider` |
| `SaaS` | LearnStack vendor | Yes (multi-tenant Hub instance) | `HubEntitlementProvider` (HTTPS) |
| `Dedicated` | LearnStack vendor on a tenant-isolated cluster | Yes (Hub points at that cluster) | `HubEntitlementProvider` (HTTPS) |
| `SelfHostedOnline` | Customer | LearnStack-hosted Hub reachable | `HubEntitlementProvider` (phone-home, 30-day grace) |
| `SelfHostedAirGapped` | Customer | None (no outbound network) | `SignedLicenseKeyEntitlementProvider` (RSA-2048 `.lic` file, no phone-home) |

The application code is the same binary across all five modes; selection happens at
the composition root via `DeploymentMode`. See
[Composition Root](20-infrastructure-stack.md#composition-root-and-deployment-mode) for the
adapter table.

## Local Infrastructure (Docker Compose)

Shipped in Phase 01 packets 1-6 (`infra/compose/dev.yml`):

```text
postgres                # PostgreSQL 18.x per ADR-0031
valkey                  # Linux-Foundation BSD-3 fork of Redis 7.2.4 per ADR-0030
seaweedfs               # single dev binary: master + volume + filer + S3 gateway per ADR-0029
meilisearch
mailpit
keycloak                # two realms: learnstack + learnstack-hub
livekit                 # SFU (livekit-server image)
coturn                  # TURN/STUN
kafka                   # KRaft mode (no ZooKeeper) — Dapr pub/sub backend
kafka-ui                # ghcr.io/kafbat fork (dev only)
vault                   # Dapr secrets backend (dev mode)
dapr-placement          # Dapr building blocks
dapr-sidecar-api        # one sidecar per backend service
apisix                  # gateway in file-driven standalone (data_plane) mode — no etcd, no Admin API, no dashboard companion
```

Deferred — added by a later phase, not in the Phase 01 stack:

```text
livekit-egress          # Phase 08c (recording / consent / cost model)
otel-collector          # Phase 11 (Production hardening — observability stack)
```

- Application projects run **outside** containers during active development. No Dapr
  sidecar runs beside them in the default loop: Valkey, Kafka, kafka-ui, Vault, APISIX
  and both Dapr services sit behind the compose `gated` profile, which `make dev` does
  not start and `make dev-gated` does, and nothing the backend runs today calls them
  ([ADR-0035](../decisions/0035-demand-gated-infrastructure.md#the-gated-set)).
- CI runs the same image tags as developers. The
  [Compose check](../../scripts/check-compose.py) verifies the development
  and e2e service counts and loopback port bindings for both profiles.
- `.env.example` lists local variables. [Secrets Management](#secrets-management)
  covers the current provider and the Vault trigger.
- [APISIX configuration](../../infra/apisix/README.md) separates instance
  settings from the watched route file.

P02d-5 delivers G33's loopback API/native TLS web ingress and paired private local
configuration under [ADR-0053](../decisions/0053-trusted-public-server-rendering.md).
Follow the [local setup](../roadmap/phase-02d-delivery-log.md#local-setup-and-ingress-details)
for explicit hosts and certificate trust preparation; neither is installed by scripts.
P02d-7 delivers G45's `make demo` lifecycle, browser/TLS evidence and G44's
Lighthouse harness/assertions under
[ADR-0056](../decisions/0056-public-demo-browser-and-lighthouse-enforcement.md).
The [Step 4 record](../roadmap/phase-02d-delivery-log.md#p02d-7-step-4--ci-enforcement-and-phase-exit-2026-10-11)
owns enforcement and phase-exit verification. APISIX remains Phase 11.

### Healthchecks and the readiness gate

**Derives from:** [ADR-0002 Initial Architecture](../decisions/0002-initial-architecture.md)
— these tighten how the local development stack that ADR describes is operated;
they introduce no new architectural decision.

- **A service in the default compose profile declares a `healthcheck` when one can be
  written.** `make seed` waits on the default-profile set and treats a service that is
  running but not `healthy` as not ready.
- **`daprio/placement` and `daprio/daprd` are the only exempt images.** Both are
  single-binary images on an empty base — `docker run --entrypoint sh` fails with
  `exec: "sh": executable file not found in $PATH`, and neither ships `wget`, `curl` or
  `nc`. Every other image in the stack can carry a probe, `coturn/coturn` included
  (`turnutils_stunclient`), so "no healthcheck" is a gap to close rather than a state to
  tolerate.
- **The gate skips a service that declares no healthcheck; it does not fail on one.**
  A gate that fails on a missing healthcheck fails on every run, which is a gate nobody
  can act on. The exemption is marked in `dev.yml` at the service, so the skip is
  readable where it applies and the service list is not duplicated into `scripts/`.
- **A service outside the default profile is not waited on at all.** Opt-in profiles are
  started deliberately; the daily loop must not block on them.

### Published ports

**Derives from:** [ADR-0002 Initial Architecture](../decisions/0002-initial-architecture.md)
and [Security Standards § Transport](11-security.md#transport).

- **Every published port binds `127.0.0.1`** — `"127.0.0.1:5432:5432"`, never
  `"5432:5432"`. A bare mapping listens on every interface, so a laptop on a café
  network publishes its development database, and `dev.yml` ships committed development
  credentials. There is no exemption: LiveKit is already pinned to a single machine by
  `--node-ip 127.0.0.1`, so binding its media range wider buys nothing.
- **A published port with no supported host-side workflow is removed, not rebound.**
  Reachability is not the test — a port can be reachable and still have no sanctioned
  use. Kafka's 9092 resolves only if the developer adds `127.0.0.1 kafka` to
  `/etc/hosts`, and Phase 01 made `kafka-ui` (`localhost:8081`) the canonical
  workstation path, with an EXTERNAL listener deferred to
  [Phase 11](../roadmap/phase-11-production-hardening.md); `dapr-placement`'s 50005 is
  spoken only by sidecars. Both mappings go. When one does, the listener note in
  `dev.yml` and `infra/compose/README.md` § Eventing are corrected in the same
  commit — a removed mapping whose comment three lines above still tells developers to
  use it is worse than leaving it.

### Development credentials

**Derives from:** [ADR-0035 Demand-Gated Infrastructure](../decisions/0035-demand-gated-infrastructure.md)
— `ConfigurationSecretProvider` is the shipped default, so `.env` is the local
expression of the secret port rather than a parallel mechanism.

- **Compose files carry no bare credential literals.** Local defaults use
  `${VAR:-fallback}`. Required confidential client credentials use
  `${VAR:?message}` and refuse startup without an explicit source
  ([Secrets Management](#secrets-management)). The
  [template](../../.env.example) lists the variables. Compose supplies the
  [media](../../infra/livekit/README.md) and [storage](../../infra/seaweedfs/README.md)
  credentials to the corresponding services. Keycloak resolves its import
  placeholders from the service environment.

## Image Conventions

- **Production images pinned by digest** (`image: registry/foo@sha256:…`)
  so a re-pushed tag cannot ship under us.
- **Dev compose images pinned by explicit version tag** (`image: registry/foo:1.2.3`,
  never `:latest`). Dev-side digest pinning is operationally heavy
  (every minor bump requires `docker pull && docker inspect`); the
  re-push risk for the official images we use is vanishingly low. The
  tag-pin policy is documented in `infra/compose/dev.yml` and enforced
  by code review.
- Non-root user.
- Read-only filesystem where feasible.
- Drop unneeded Linux capabilities.
- One process per container.
- Scan each application image in CI before its first publication (Trivy or
  equivalent). The current CI builds source and validates the development
  Compose stack. It publishes no application image. The first image delivery
  must add the scan to its build job before a registry push. This applies
  even if publication precedes the Phase 11 deployment work.

## Configuration

- Strongly-typed `IOptions<T>` bound in code.
- Sources, in order: `ISecretProvider` → env vars → `appsettings.{env}.json` →
  `appsettings.json`; the provider wins. `ISecretProvider` resolves
  `ConfigurationSecretProvider` in every mode today, so it reads that same chain —
  Vault behind it is the Phase 11 target, not the current path (§ Secrets Management).
- No secrets in git.
- **Phase 11 target state**, once the Vault trigger fires: secrets stored in Vault for
  `SaaS` / `Dedicated`; in Vault or a sealed file for `SelfHosted`; in env files
  (gitignored) for `Development`. Today every mode reads the configuration chain above.
- The [secret provider contract](20-infrastructure-stack.md#isecretprovider-secrets)
  requires a redeploy for changes today. The Phase 11 Vault watcher supplies
  dynamic refresh where required.

## CI/CD

```mermaid
flowchart LR
  pr[Pull Request] --> ci[CI build + tests]
  ci --> review[Code review]
  review --> merge[Merge to main]
  merge --> build[Build images + tag with git sha]
  build --> deploy_dev[Deploy to dev]
  deploy_dev --> e2e[E2E suite]
  e2e --> deploy_stage[Deploy to staging]
  deploy_stage --> smoke[Smoke tests]
  smoke --> approve{Manual approve}
  approve --> deploy_prod[Deploy to production]
  deploy_prod --> verify[Smoke + canary]
```

Rules:
- Every merge to `main` builds and tags an image.
- Staging is auto-deployed; production requires manual approval.
- Rollback is git-sha based; the previous image is always available.

## Deployment Targets

- MVP: container-based deployment (Kubernetes or Nomad). Specific platform decided in Phase 11.
- Frontend deployed independently from backend.
- Migrations run as a separate job before the new app version starts; rollback strategy includes a tolerant code window.

## Database Operations

- Daily logical backups for dev-grade restore.
- Continuous WAL archiving in production.
- Restore a database backup quarterly. The drill counts only if integration
  tests pass against the restored instance. Exercise full service recovery
  separately under [Disaster Recovery](#disaster-recovery).
- Replication: read replicas optional from Phase 11.
- PgBouncer in transaction pooling mode in production.

### Authorization and evidence topology

Accepted ADR-0076/0077 require three physically separate bounded application
sources. The [database source ledger](05-database.md#authorization-and-evidence-source-ledger)
owns their borrower census, fixed four authorization/two evidence retained-owner
caps, role/authority guards and actual-cleanup lifetime. These are local capacity
bounds, not measured production sizing. Acceptance does not supply runtime
wiring or deployment proof.

- Business uses `ConnectionStrings:Default`; the coupled auxiliary pair is
  `ConnectionStrings:IdentityAuthorization` and
  `ConnectionStrings:AuthorizationEvidence`. Partial explicit configuration
  refuses. Only `Development` may derive both from a direct-PostgreSQL Default
  endpoint, retaining separate bounded sources. Outside `Development`, both
  explicit guarded strings are mandatory. Modules never select endpoints.
- Credentials stay in the environment/private configuration source and do not
  enter restore/build inputs. All sources use `learnstack_app`, the same actual
  database and matching installed identity authority; no new login or bypass
  privilege is introduced.
- PgBouncer transaction pooling uses distinct database aliases
  `learnstack_identity_authorization` and `learnstack_authorization_evidence`
  targeting that same database/app role, with independent backend lanes outside
  business capacity. Reserve downstream headroom across alias pools, cross-alias
  user/database limits, PostgreSQL capacity and the admitted application-instance
  count. Application names and additional client pools prove no backend reserve.
- P03-2 owns small real-PostgreSQL and pinned transaction-pooling PgBouncer
  progress proofs before live activation, including held business server
  transactions, admitted nested/post-lock authorization and standalone evidence,
  plus the shared-downstream dirty topology. Phase 11 owns qualification of the
  actual production topology, total instance capacity and operational controls
  before production activation; it cannot replace those P03-2 correctness proofs.

ADR-0078's Accepted self-discovery extension uses sequential short global and
ordinary-business contextual owners. It does not widen either auxiliary lane or
retain an outer connector while waiting for another source. The
[P03-3 source/function contract](05-database.md#p03-3-storage-and-replay-contract)
owns its exact census and cleanup; production capacity remains Phase 11's.

## Object Storage Operations

- SeaweedFS local; S3-compatible cloud storage in production.
- Use one bucket per environment. Enforce isolation through the tenant and
  organization prefixes in [Media Pipeline § Key Layout](../architecture/16-media-pipeline.md#key-layout).
- Lifecycle policies for recording retention.
- Cross-region replication for production buckets (optional, behind ADR).

## Live Classroom Infrastructure

- [Phase 08c](../roadmap/phase-08c-classroom.md) initially targets LiveKit Cloud
  behind `ILiveClassProvider`. The self-hosted path uses LiveKit OSS, coturn and
  LiveKit Egress under [ADR-0005](../decisions/0005-live-classroom-media-stack.md).
- Bandwidth-friendly cloud provider preferred for the SFU node.
- TLS termination at the proxy; WebRTC media over UDP.
- Single region for MVP; multi-region behind a separate ADR.
- Cost dashboards live (participant minutes, bandwidth, recording minutes).

## Observability Stack

- OTel Collector centrally.
- Traces → Tempo / Jaeger.
- Metrics → Prometheus / Mimir + Grafana.
- Logs → Loki / Elastic.
- Errors → Sentry.

See [10-observability.md](10-observability.md).

## Secrets Management

- The target for non-development modes is **HashiCorp Vault** through Dapr's secret
  store building block ([ADR-0038](../decisions/0038-cross-cutting-port-and-event-contracts.md)).
  Today every mode resolves `ConfigurationSecretProvider`; the Vault adapter is
  demand-gated to Phase 11 by ADR-0035. Application code uses `ISecretProvider` in
  either case; direct `VaultClient` usage is forbidden.
- Local: `.env` (not committed) — sufficient for `Development` mode.
- P02b-6's development realm uses `KEYCLOAK_WEB_CLIENT_SECRET` as a private
  import/reconciliation source and the enabled P02b-7 native BFF runtime source.
  Never pass it or Keycloak admin credentials to the API, public-only process or
  .NET Seeder. The API receives exactly three machine-client secrets of its own:
  `IdentityEvents__ClientSecret` ([ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md)),
  `Federation__ClientSecret`, the value of the realm's
  `KEYCLOAK_FEDERATION_ADMIN_SECRET` ([ADR-0099](../decisions/0099-confined-tenant-federation.md)),
  and `AccountRemoval__ClientSecret`, the value of the realm's
  `KEYCLOAK_ACCOUNT_REMOVAL_SECRET` ([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md)
  § 7, [runbook](../runbooks/account-removal-client.md)); none is a web, master or admin
  credential, and none reaches the web process or the Seeder. Existing confidential secrets are verified, never silently
  rotated. The [accepted package](../roadmap/phase-02b-delivery-log.md#p02b-6-decision-package-2026-10-20)
  owns bounded tooling, selected-target validation and the no-credential-output
  contract; the [realm guide](../../infra/keycloak/README.md) owns local setup.
- Accepted [ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md)
  adds a separate native-purpose secret for API/native scope, never the public
  hop or Keycloak client secret. Native also needs a private stable AuthorityId
  matching the installed API authority; that identifier is configuration, not a
  credential or browser projection. [Security's contract](11-security.md#native-scope-and-global-self-admission)
  owns encoding, current/previous values and absolute retirement. Existing
  startup-only secret-provider behavior remains; acceptance adds no hot reload.
- **Development-only defaults in `infra/compose/*.yml` are not committed secrets.** A
  `${VAR:-literal}` fallback that only ever reaches a container in `Development` mode is
  exempt from [Standards 17 § Blockers](17-code-review.md)'s committed-secret rule.
  Keep the Compose files in the secret scanner's scope. The exemption does not extend
  to a bare literal with no `${VAR:-…}` indirection, to any value reachable from a
  non-`Development` deployment, or to anything outside `infra/compose/`.
- [CI](../../.github/workflows/ci.yml) runs integration tests without Vault.
- Apply [Security § Secrets and Configuration](11-security.md#secrets-and-configuration)
  for rotation, including the Hub HMAC secret and mTLS credentials.

## Networking

- Apply the [transport requirements](11-security.md#transport).
- Follow the [gateway policy](20-infrastructure-stack.md#apisix-gateway) for
  tenant ingress and the [Hub contract](20-infrastructure-stack.md#hub-https-contract-surface)
  for the separate internal listener.
- Strict ingress rules; only documented ports open.
- Private VPC for backend services; database, Valkey, Kafka, Vault not on public
  internet.
- Outbound calls allow-listed where feasible. Hub outbound traffic is allow-listed
  per environment.

## Resource Budgets (initial)

| Service | CPU | Memory | Notes |
|---------|-----|--------|-------|
| API (per instance) | 1 vCPU | 2 GB | autoscale 2–8 |
| Dapr sidecar (per API/worker pod) | 0.25 vCPU | 256 MB | runs alongside each pod |
| Workers (per instance) | 1 vCPU | 2 GB | autoscale 1–4 |
| Postgres | 4 vCPU | 16 GB | initial; scale as needed |
| Valkey | 1 vCPU | 2 GB | initial |
| Kafka (per broker) | 2 vCPU | 4 GB | 3-broker cluster baseline |
| Vault | 1 vCPU | 1 GB | HA mode in production (3 nodes) |
| APISIX | 1 vCPU | 1 GB | autoscale 2–4 |
| SeaweedFS | 2 vCPU | 4 GB | scaled by storage tier |
| LiveKit SFU | 2 vCPU | 4 GB | per 250 concurrent participants |
| LiveKit Egress | 2 vCPU | 4 GB | per ~1.5 concurrent recordings |
| coturn | 1 vCPU | 1 GB | bandwidth-bound |

Budgets are reviewed quarterly. Cost dashboards drive the next review.

## Disaster Recovery

- RTO target: 4 hours for production restore.
- RPO target: 15 minutes (WAL archiving cadence).
- Runbooks live in `docs/runbooks/`. Phase 03 begins them with the platform operator
  runbooks ([ADR-0101](../decisions/0101-platform-operator-authority.md) to
  [ADR-0104](../decisions/0104-controlled-issuer-rebind.md)); Phase 11 completes the set.
- Run a full disaster recovery drill annually. Recover the production service
  using the runbooks and check RTO and RPO alongside service availability.
  A [database restore test](#database-operations) alone cannot qualify the drill.

## Forbidden

- Manual changes in production (use the pipeline).
- SSH into production for routine work (use audited admin tools).
- Pushing images without a git sha tag.
- Deploys without rollback plan documented in the PR.
- Long-running interactive sessions on the database (audit log records them).

## Native logout callback transport

**Derives from:** [ADR-0098](../decisions/0098-session-targeted-back-channel-logout.md). Its optional local TLS listener is owned by the
existing native child and serves only the fixed machine POST. Normal setup
provides a container-reachable bind/DNS mapping and public-root provider trust;
fixed loopback forwarding validates native certificate name/SNI independently of
callback Host. Preserve private certificates and machine trust. Fixture-only
reachability does not deliver normal demo setup; disabled/untrusted bridge tests
must defeat the same real provider-to-native proof.
