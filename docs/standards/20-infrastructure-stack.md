# 20 — Infrastructure Stack Standards

**Status:** Active
**Derives from:** [ADR-0070 Owned Tenant BFF Sessions](../decisions/0070-owned-tenant-bff-sessions.md),
[ADR-0038 Cross-Cutting Port and Event Contracts](../decisions/0038-cross-cutting-port-and-event-contracts.md),
[ADR-0015 API Gateway: APISIX](../decisions/0015-api-gateway-apisix.md),
[ADR-0019 LearnStack Hub](../decisions/0019-learnstack-hub.md),
[ADR-0020 Triple Deployment + Hybrid License](../decisions/0020-triple-deployment-hybrid-license.md),
[ADR-0021 Feature-Based Entitlement](../decisions/0021-feature-based-entitlement.md),
[ADR-0029 Object Storage — SeaweedFS](../decisions/0029-object-storage-seaweedfs.md),
[ADR-0030 Redis-compatible Store — Valkey](../decisions/0030-redis-compatible-store-valkey.md),
[ADR-0031 PostgreSQL — Start on 18.x](../decisions/0031-postgresql-major-version.md),
[ADR-0034 Hub Contract Surface Invariant](../decisions/0034-hub-contract-surface-invariant.md),
[ADR-0035 Demand-Gated Infrastructure](../decisions/0035-demand-gated-infrastructure.md),
[ADR-0044 The Audit Write Path](../decisions/0044-audit-write-path.md),
[ADR-0045 The Entitlement and Feature-Flag Socket](../decisions/0045-entitlement-and-feature-flag-socket.md).
Public-read additions derive from
[ADR-0052](../decisions/0052-anonymous-public-read-boundary.md).
Tenant API authentication additions derive from
[ADR-0064](../decisions/0064-tenant-api-authentication-boundary.md).
Producer additions derive from
[ADR-0057](../decisions/0057-transactional-event-production-and-completion.md).
Delivery/recovery additions derive from
[ADR-0046](../decisions/0046-durable-event-delivery-and-recovery.md).
Background-job additions derive from
[ADR-0047](../decisions/0047-transactional-background-job-runtime.md).
The bounded invitation SMTP provider and custody source derive from
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md).
Vendor-maintenance configuration and ownership derive from
[ADR-0058](../decisions/0058-bounded-stock-hangfire-maintenance.md).
Accepted server lifecycle and its bounded availability qualification derive from
[ADR-0059](../decisions/0059-owned-hangfire-server-generations.md).
The exceptional startup/unsafe-unwind process boundary derives from
[ADR-0060](../decisions/0060-fatal-hangfire-startup-and-unsafe-unwind.md).
The current CI execution windows derive from
[ADR-0082](../decisions/0082-current-source-ci-execution-windows.md), which
narrowly supersedes the predecessor window clauses in
[ADR-0075](../decisions/0075-ordinary-ci-job-window.md).

Three audit decisions are referenced here but **not owned** here, and the split matters
because they are easy to conflate:
[ADR-0033](../decisions/0033-audit-durability-model.md) owns the audit **durability
contract** — what must commit with what —
[ADR-0044](../decisions/0044-audit-write-path.md) owns the **write path** — row identity,
intent multiplicity, capture, classification, and which assembly each type lives in — and
[ADR-0028](../decisions/0028-audit-log-partition-management.md) owns the `audit_log`
**partition lifecycle**. This standard records that partitioning is demand-gated, where
the audit types live, and that modules never write `audit_log` directly. Assembly
placement and the delivered four-method write path in § Audit Plumbing are ADR-0044's;
ADR-0046 adds the confined fifth seam implemented in P02b-2; both write-path
authorities are named in the header above.

This standard defines how application code uses the foundation infrastructure introduced
in the 2026-05-18 redesign: Dapr building blocks, the APISIX gateway, the Hub HTTPS
contract surface, the entitlement projection, and the deployment-mode-aware composition
root. The broader operational rules (containers, CI/CD, DB ops, observability) live in
[12-infrastructure.md](12-infrastructure.md); the two standards are complementary, not
overlapping.

The tenant BFF uses app-local `BffSessionStore` with `InMemoryBffSessionStore`
(P02b-7) under [ADR-0070](../decisions/0070-owned-tenant-bff-sessions.md).
Phase 11 owns a distributed adapter before multiple native web processes must
serve one session; atomic refresh/revocation/interruption proofs gate that swap.
This credential owner is separate from `ICacheService` and the public request holder.

[ADR-0098](../decisions/0098-session-targeted-back-channel-logout.md) adds a callback-only TLS bridge/listener inside that same native
runtime child. Its fixed TLS target/Host and actual startup/stop ownership are
not a generic proxy or second credential store. The machine adapter uses the
existing RP transport, with no automatic grant/revocation retry; production
edge/distributed qualification retains Phase 11 ownership.

## Demand-Gated Building Blocks

**Read this section before the rest of the document.** Most of what follows describes
Dapr, Kafka, APISIX and Vault in the present tense. Those are accepted decisions about
**what** LearnStack uses; per
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) they are not all wired
today, and this section says which are.

The discriminator is the **one-way-door test**
([00-principles.md § 16](00-principles.md)):

> If I add this six months from now, will I have to touch code that is already written?

A **yes** ships now — tenant and organization isolation, the `outbox_messages` table and
its ownership, strongly-typed identifiers, the localization schema. A **no** ships as a
**port with a working default implementation** now, and its vendor adapter lands in a
named phase when a written trigger fires.

| Building block | Port | Registered today | Adapter lands in | Trigger |
|---|---|---|---|---|
| Dapr pub/sub | `IEventBus` | `InProcessEventBus` | [Phase 11](../roadmap/phase-11-production-hardening.md) | A second process must consume an integration event |
| Kafka | behind `IEventBus` | `InProcessEventBus` | [Phase 11](../roadmap/phase-11-production-hardening.md) | Cross-process volume, replay, or ordering is required |
| Dapr state / Valkey | `ICacheService` | `InMemoryCacheService` | [Phase 11](../roadmap/phase-11-production-hardening.md) | More than one application instance runs concurrently |
| Vault | `ISecretProvider` | `ConfigurationSecretProvider` (**startup-only**, see below) | [Phase 11](../roadmap/phase-11-production-hardening.md) | A production secret must rotate without a redeploy, **or** more than one operator needs access to production secrets |
| APISIX | composition root | ASP.NET middleware | [Phase 11](../roadmap/phase-11-production-hardening.md) | A non-dev deployment needs edge rate limiting, host routing, or JWT pre-validation |
| Hub entitlement | `IEntitlementProvider` | `NullEntitlementProvider` (**every mode**, from [Packet 9](../roadmap/phase-02a-kernel-tenancy.md)) | [Phase 02c](../roadmap/phase-02c-hub-foundation.md) | A tenant must be billed or plan-gated |
| Signed licence key | `IEntitlementProvider` | `NullEntitlementProvider` (the same registration) | [Phase 11](../roadmap/phase-11-production-hardening.md) | A Self-Hosted contract is signed |
| Custom-domain TLS automation | `IHostToTenantResolver` + `ITlsCertificateProvider` | `platform_host_to_tenant` rows managed by configuration | [Phase 11](../roadmap/phase-11-production-hardening.md) | A tenant needs its own domain in production |
| `audit_log` partitioning + retention | schema-internal | Single unpartitioned table | [Phase 11](../roadmap/phase-11-production-hardening.md) | Measured `audit_log` growth justifies partition maintenance |
| Durable idempotency store | `IIdempotencyStore` | `PostgresIdempotencyStore`; memory is an explicit component-test adapter | [P03-3](../roadmap/phase-03-identity-admin.md) owns protected-route qualification; the table shipped in Phase 02a Packet 6 | First `[Idempotent]` endpoint, selected by Accepted [ADR-0079](../decisions/0079-bounded-identity-administration.md); multi-instance deployment remains the alternative trigger |
| Meilisearch | `ITenantSearch` | PostgreSQL full-text search ([Phase 04](../roadmap/phase-04-cms-media-pages.md)) | [Phase 09](../roadmap/phase-09-billing-integrations-analytics.md) | Search quality or scale exceeds PostgreSQL FTS |
| LiveKit | `ILiveClassProvider` | none — scheduled, not gated; see the exception below | [Phase 08c](../roadmap/phase-08c-classroom.md) | Live classes become a product requirement |
| Managed video transcoding | `IVideoTranscoder` | ffmpeg-backed worker ([Phase 04](../roadmap/phase-04-cms-media-pages.md)) | [Phase 11](../roadmap/phase-11-production-hardening.md) | In-house transcode backlog or per-minute cost exceeds the managed alternative |

Rules that follow from this:

- **Application code does not change when an adapter lands.** Every rule in the rest of
  this document — cache key shape, topic naming, secret namespace, outbox ownership — is
  written against the port and holds for the default implementation too. If a rule only
  makes sense for the vendor adapter, it is a rule about the adapter and belongs in that
  adapter's section, not in module guidance.
- **`InProcessEventBus` is a first-class transport, not a stub.** P02b-3 Step 2
  implements durable acceptance for declared `IIntegrationEventHandler<T>`
  subscriptions, restoring context before its fresh application scope. Publication
  constructs no handler. The shared transport-owned `IInboxGuard` claim primitive
  and Step 3's business owner/executor are implemented; Step 4 implements
  independent scheduling, terminalization and replay. Step 5 activates both real
  defaults with semantic Seeder handoff under [ADR-0046](../decisions/0046-durable-event-delivery-and-recovery.md#subscriber-acceptance-and-inbox-ownership).
  Phase 11's adapter must preserve that consumer contract.
- **A demand-gated block is not "deferred".** It qualifies only with all four of: a
  port, a working default implementation, an owning phase, and a written trigger. If a
  trigger fires earlier than its phase, the item moves to the phase where it fired and
  ADR-0035's table is amended.
- **Support claims follow the wiring.** `DeploymentMode` keeps all five values and the
  composition root keeps branching on it, but only `Development` and `SaaS` are wired end
  to end before Phase 11. `Dedicated`, `SelfHostedOnline` and `SelfHostedAirGapped` are
  prepared seams, not supported deployments, until their integration suites exist.

## Composition Root and Deployment Mode

Every host (`LearnStack.Api`, worker, background-service host) reads
`DeploymentMode` at startup. Per
[ADR-0020](../decisions/0020-triple-deployment-hybrid-license.md), `SelfHosted` is
split into two values so the composition root can pick between phone-home and
signed-license-key entitlement providers without runtime branching:

```csharp
public enum DeploymentMode
{
    Development,
    SaaS,
    Dedicated,
    SelfHostedOnline,
    SelfHostedAirGapped
}
```

The composition root branches on `DeploymentMode` to pick provider implementations.
Rules:

- The branching happens **exactly once** in the composition root. Modules never read
  `DeploymentMode` directly. If a module needs different behavior in different modes,
  the answer is two adapter implementations of the same interface registered in the
  composition root — not a runtime `if`.
- A failure to pick an implementation fails fast at startup, not at first request — a
  missing registration is a boot failure, never a first-request null reference.
  `IEntitlementProvider` is **not** an instance of it:
  [ADR-0045 § 4](../decisions/0045-entitlement-and-feature-flag-socket.md) and
  [ADR-0020's 2026-09-07 Amendment](../decisions/0020-triple-deployment-hybrid-license.md)
  register `NullEntitlementProvider` in **every** mode until ADR-0035's Phase 02c
  trigger fires, so no mode boots without one.
- An architecture test
  (`Modules_Do_Not_Reference_DeploymentMode`) ensures no module assembly references the
  enum.

| Concern | `Development` | `SaaS` | `Dedicated` | `SelfHostedOnline` | `SelfHostedAirGapped` |
|---|---|---|---|---|---|
| Event bus | `InProcessEventBus` | `DaprEventBus` → Kafka | `DaprEventBus` → Kafka | `DaprEventBus` → Kafka (single-broker OK) | `DaprEventBus` → Kafka (single-broker OK) |
| Cache | `InMemoryCacheService` | `DaprCacheService` → Valkey | `DaprCacheService` → Valkey | `DaprCacheService` → Valkey | `DaprCacheService` → Valkey |
| Secrets | `ConfigurationSecretProvider` | `DaprSecretProvider` → Vault | `DaprSecretProvider` → Vault | `DaprSecretProvider` → Vault | `DaprSecretProvider` → Vault or file |
| Entitlement | `NullEntitlementProvider` | `HubEntitlementProvider` | `HubEntitlementProvider` | `HubEntitlementProvider` (phone-home) | `SignedLicenseKeyEntitlementProvider` |
| Host → tenant | `platform_host_to_tenant`, whose rows the seeder writes through `MapHostToTenantCommand` | Hub-mirrored projection | Hub-mirrored projection | Hub-mirrored projection | Config / `.lic` claim |
| Phone-home | n/a | enabled | enabled | enabled (daily, 30-day grace) | disabled |
| Error tracking ([ADR-0032](../decisions/0032-exception-handling-logging-and-observability.md)) | `NoOpErrorTracker` | `SentryErrorTracker` | `SentryErrorTracker` | `SentryErrorTracker` (optional; `NoOp` if no DSN) | `LocalFileErrorTracker` |
| OTLP exporter target ([ADR-0032](../decisions/0032-exception-handling-logging-and-observability.md)) | local OTel Collector (dev compose) | central Collector | central Collector | customer-managed Collector | local file `/var/learnstack/otel/` |

**Reading the table.** It is the **target** wiring, not the current wiring. Every `Dapr*`
cell resolves to the `Development` column's default implementation until that block's
trigger fires (§ Demand-Gated Building Blocks). The branch structure is real and
exercised from [Phase 02a Packet 5](../roadmap/phase-02a-kernel-tenancy.md); the
right-hand implementations arrive with their adapters. The `Entitlement` row reads the
same way and for the same reason: `NullEntitlementProvider` is the registered
implementation in **every** mode until the Phase 02c trigger fires
([ADR-0045 § 4](../decisions/0045-entitlement-and-feature-flag-socket.md)).

## Dapr Building Blocks

LearnStack uses three Dapr building blocks: **pub/sub**, **state**, **secrets**. Other
building blocks (service invocation, workflow, bindings, actors) are **out of scope** per
[ADR-0038](../decisions/0038-cross-cutting-port-and-event-contracts.md); do not
introduce them without a new ADR.

### `IEventBus` (pub/sub)

**Decision authority:**
[ADR-0038 § Event contract](../decisions/0038-cross-cutting-port-and-event-contracts.md#event-contract)
governs the envelope, topic, handler and transport rules below;
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) governs when the Dapr
adapter replaces `InProcessEventBus`.

- The **only** sanctioned way to publish an integration event is `IEventBus.PublishAsync`
  from inside the `OutboxProcessor`. Modules never call `IEventBus` directly — they
  write to the outbox.
- Topic names follow `learnstack.{module}.{aggregate}` (`learnstack.identity.user`,
  `learnstack.enrollment.enrollment`, `learnstack.classroom.session`). The convention
  applies to `InProcessEventBus` too. Not because the in-process transport routes on it
  — it addresses handlers by CLR type — but because the topic is declared by the event
  type and travels with it to whichever transport is registered, so the convention is
  checkable, and worth checking, before the first broker exists. Two tests, not one:
  `Integration_Event_TopicNames_FollowConvention` is transport-independent, asserts the
  convention over the declared event types, and lands with `InProcessEventBus` in
  [Phase 02a Packet 5](../roadmap/phase-02a-kernel-tenancy.md);
  `Dapr_PubSub_TopicNames_FollowConvention` additionally checks the Dapr component
  bindings and lands with that adapter in
  [Phase 11](../roadmap/phase-11-production-hardening.md). Both are registered in
  [21-architecture-tests-catalogue.md](21-architecture-tests-catalogue.md).
- Hub-side topics use the same `learnstack.hub.*` prefix
  (`learnstack.hub.entitlement`, `learnstack.hub.custom-domain.activated`).
- Consumers implement `IIntegrationEventHandler<TEvent>`. Accepted ADR-0046 assigns
  shared inbox claim/completion to the transport, before handler construction.
  [`Integration_Event_Handlers_Use_InboxGuard`](21-architecture-tests-catalogue.md#integration_event_handlers_use_inboxguard)
  is Implemented by P02b-3's nonempty production census and real
  atomicity/duplicate proofs; handlers do not own the guard.
- Construction-free readiness declares Pending, Active or intentional absence.
  Any required Pending subscription holds its contract/aliases before acquisition
  and validation; Active declarations require actual handler registration.
  P02b-3 publish success means every required subscription was durably accepted;
  later execution failures belong to independent subscription ledgers.
- Cross-instance L1-cache invalidation rides on `learnstack.cache.invalidation` (a
  small payload of `(tenant_id, cache_key)`). Modules that maintain L1 caches subscribe
  here.

### `ICacheService` (state)

**Decision authority:**
[ADR-0038 § Cache contract](../decisions/0038-cross-cutting-port-and-event-contracts.md#cache-contract)
governs key isolation, the four-method port and single-flight behavior;
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) governs the Valkey/Dapr
adapter trigger.

- All cache access goes through `ICacheService`, Valkey or in-process. A module that
  depends on `StackExchange.Redis` or on anything in `Microsoft.Extensions.Caching` —
  `IConnectionMultiplexer`, `IDistributedCache`, `IMemoryCache` — fails the architecture
  test `Modules_Do_Not_Inject_Valkey_Directly`, because the key is the isolation boundary
  and only `CacheKey` builds one.
- Cache keys are `{tenant_id}:{module}:{logical-name}`, or
  `{tenant_id}:{organization_id}:{module}:{logical-name}` when the value is scoped to
  one organization. The `tenant_id` segment comes **first** and is mandatory even when
  a value is platform-wide. Two families are platform-wide and carry the sentinel
  `"platform"` in its place: the normalized Hub host map, and the killswitch overlay
  `platform:tenancy:killswitch` that
  [ADR-0045 § 5](../decisions/0045-entitlement-and-feature-flag-socket.md) adds with the
  entitlement socket. Every other family requires a tenant id.
  Compose with `CacheKey.ForTenant` / `CacheKey.ForOrganization` /
  `CacheKey.ForHostMapping` / `CacheKey.ForKillswitchOverlay`. Packet 9 shipped the
  overlay's factory, its `EnsureValid` entry and the read side —
  `platform_killswitches`, the overlay and this family — and no writer. The guard
  admits the two families by **enumeration**, so the overlay's own four-segment
  per-key spelling is refused rather than merely unused: one entry holds the whole
  switch set, because `ICacheService` has no `RemoveByPrefixAsync` for a toggle to
  sweep a per-key family with. The toggle that invalidates it is
  `KillswitchToggle`, which drops the entry after its commit
  ([ADR-0101 § 13](../decisions/0101-platform-operator-authority.md)).
  Every `ICacheService` implementation calls `CacheKey.EnsureValid`, and none
  re-prefixes. There is no query filter and no RLS policy in front of a dictionary, so
  the key is the entire isolation boundary — which is why the shape is validated rather
  than left to each call site to remember.
- TTL defaults: 60s for hot-path reads (entitlement projection cache,
  permission cache), 5min for medium-warm reads, 1h for cold lookups. Anything
  longer needs explicit justification in code review.
- **Correctness never lives in the cache.** A miss is not an error, and an
  implementation may evict at any moment for any reason, so a caller that treats a
  miss as a failure has made a component whose contract is "sometimes" into one it
  depends on. Eager invalidation bounds staleness; it does not make the cache
  authoritative.

#### Cache layer cheat sheet

The `ICacheService` has **two TTL knobs** (`CacheOptions.L1Ttl`, `CacheOptions.L2Ttl`).
The most-referenced read paths follow this layered policy; mismatches across docs
(e.g. "60s cache" vs "15-min TTL") refer to different layers of the same cache, not
different decisions:

| Key family | L1 (in-process `IMemoryCache`) | L2 (Dapr state → Valkey) | Eager invalidation event |
|---|---|---|---|
| `platform:hub:host-map:{normalized-host}` (host → tenant) | 2 min | 15 min | `learnstack.hub.custom-domain.activated/.deactivated` |
| `platform:tenancy:killswitch` (overlay) | 60 s (hot-path default) | L1 only — no L2 figure | invalidated on toggle |
| `{tenant_id}:hub:entitlement` (plan projection) | 60 s | 15 min (upper bound; Hub-push refresh resets it) | `learnstack.hub.entitlement` |
| `{tenant_id}:tenancy:feature-flags` | 60 s | 15 min | none yet — see the note below |
| `{tenant_id}:identity:permissions:{session_id}` | 60 s | session-scoped (no L2) | `learnstack.identity.role` / `.membership` events |
| `{tenant_id}:tenancy:settings` (reserved; unused in P02d-2/3) | No settings cache | No settings cache | No settings-invalidation event is declared; a future cached consumer needs a scope/key/freshness decision |
| `{tenant_id}:audit:config` (per-tenant audit overrides) | 5 min | 1 h | none yet — see the note below |
| `{tenant_id}:customization:content-types:v{generation}` | 60 s | 15 min on Phase 11's trigger | Fresh durable generation, no event |
| `{tenant_id}:customization:taxonomies:v{generation}` | 60 s | 15 min on Phase 11's trigger | Fresh durable generation, no event |

When a family is used, its key is produced by a `CacheKey` factory, never by string
interpolation. The mapping is written down because it is the part that drifts:

| Family | Composed by |
|---|---|
| `platform:hub:host-map:{normalized-host}` | `CacheKey.ForHostMapping(normalizedHost)` |
| `platform:tenancy:killswitch` | `CacheKey.ForKillswitchOverlay()` ([ADR-0045 § 5](../decisions/0045-entitlement-and-feature-flag-socket.md)) |
| `{tenant_id}:hub:entitlement` | `CacheKey.ForTenant(tenantId, "hub", "entitlement")` |
| `{tenant_id}:tenancy:feature-flags` | `CacheKey.ForTenant(tenantId, "tenancy", "feature-flags")` |
| `{tenant_id}:identity:permissions:{session_id}` | `CacheKey.ForTenant(tenantId, "identity", "permissions", sessionId)` |
| `{tenant_id}:tenancy:settings` (reserved; unused in P02d-2/3) | No accessor uses this key; the existing adapter metric spelling remains reserved |
| `{tenant_id}:audit:config` | `CacheKey.ForTenant(tenantId, "audit", "config")` |
| `{tenant_id}:customization:content-types:v{generation}` | `CacheKey.ForTenant(tenantId, "customization", "content-types", $"v{generation}")` |
| `{tenant_id}:customization:taxonomies:v{generation}` | `CacheKey.ForTenant(tenantId, "customization", "taxonomies", $"v{generation}")` |

The Customization rows are implemented in P02d-3 Step 3. The Accepted G12/G22 pass
selects generation-keyed untranslated families, ambient coherent loading and
dirty-scope bypass under ADR-0040/0043. Stable metrics omit the generation:
`customization:content-types`, `customization:taxonomies`. The
[architecture owner](../architecture/32-tenant-customization-model.md#82-cache-strategy)
states the snapshot/fill contract; TTL is reclamation, not its freshness bound. Schema
validation remains write-only under ADR-0043; the Implemented
`Customization_Projection_Does_Not_Validate_On_Read` guard enforces that
boundary in P02d-3, with planted interface/concrete/helper offenders and a clean
control.

**Settings are uncached in P02d-2/3.** The
[Accepted G23 freshness answer](../roadmap/phase-02d-delivery-log.md#p02d-2-accepted-answers)
selects no settings cache. The adapter's existing `tenancy:settings` metric spelling
is reserved, not an active reader or a TTL promise. P02d-3 owns the typed ambient
accessor and explicit tenant/organization scope; it adds no settings generation
counter or out-of-band loader. The
[Tenancy catalogue](../modules/tenancy/README.md#integration-event-catalogue)
declares no settings-invalidation event under
[ADR-0057](../decisions/0057-transactional-event-production-and-completion.md#first-useful-production-flow).
Adding a cached settings consumer requires a new scope/key/freshness decision
before that consumer ships. Phase 11 owns the distributed adapters on
[their existing triggers](../roadmap/phase-11-production-hardening.md#demand-gated-building-blocks);
those triggers do not promise a settings event.

**`{tenant_id}:audit:config` has no eager invalidation, and that is a stated gap rather
than an omission.** The projection is read by `IAuditConfigService` on the classification
path, and nothing writes `audit_config` in Phase 02a Packet 9 — both runtime roles hold
`SELECT` and nothing more, so the table is empty until
[Phase 06](../roadmap/phase-06-renderer-admin-studio.md)'s Studio editor lands with the
`INSERT, UPDATE, DELETE` grant beside the command that needs it
([Database Standards § GRANT matrix](05-database.md)). Until a writer exists there is
nothing to invalidate, and the TTL is the whole of the staleness bound: an override takes
at most the L1 TTL to take effect. The phase that ships the editor ships the invalidation
with it, on the generation-key rule below — a row a tenant authors and does not see honour
itself is a worse surprise than the same row taking five minutes.

**`{tenant_id}:tenancy:feature-flags` has none either, for the same reason.** Nothing
writes `tenant_feature_flags` until [Phase 06](../roadmap/phase-06-renderer-admin-studio.md)'s
flag editor, so the key Packet 9 ships is plain — no counter in it — and
`FeatureFlags.TenantFlagTtl`, 60 seconds, is the whole of the staleness bound: a toggled
flag takes at most that long to be honoured. Phase 06 ships the invalidation with the
editor, on the generation-key rule below, which puts a counter the write bumps into the key
itself; the family's name does not change, only the key template under it.

This table is also the allowlist for the low-cardinality `cache.name` metric label.
An unregistered family is emitted as `other`; full keys and tenant, organization, host,
session, or entity identifiers are never metric labels. Add a new stable family here and
to the adapter's metric-name mapping together. The instrument catalogue is in
[Standards 10 § Metrics](10-observability.md#metrics).

The last-but-one takes a **multi-part** logical name, and so does the host
lookup. That is why the factories take one: a caller joining the parts itself
would put a separator inside a single segment, which `CacheKey` rejects — so
without multi-part names these two families could only have been hand-built,
past the one place `Guid.Empty`, non-canonical identifier rendering and
separator injection are checked. The host segment is the normalized host per
[ADR-0036](../decisions/0036-tenant-resolution-trusted-inputs.md), which has
already had its port stripped; a host that still carried `:8443` would be
refused rather than silently splitting into two segments.

A family carries the `platform` sentinel only when the value belongs to no tenant,
and it is worth saying why each of the two qualifies: the host lookup answers "which
tenant is this?", so by construction there is no tenant to key it by, and a killswitch
is one platform-wide switch per key, so there is none to key it by either. Every other
family knows its tenant, so a `platform` sentinel there would be a bug wearing the
sentinel's clothes — and `CacheKey.EnsureValid` admits platform families by
**enumeration**, not by shape: the normalized host-map family and, since Packet 9, the
killswitch family.

> An earlier version of this table listed these as `hub:host:{host}`,
> `hub:entitlement:{tenant_id}` and `tenant_feature_flags:{tenant_id}` — module
> first, tenant in the middle or absent. Each contradicted the key rule stated a few
> lines above it, and `CacheKey.EnsureValid` now rejects all three.

Rules:

- **There is no prefix invalidation.** `ICacheService` has no
  `RemoveByPrefixAsync` — it was removed in
  [Phase 02a Packet 5](../roadmap/phase-02a-kernel-tenancy.md) per
  [ADR-0038 § Cache contract](../decisions/0038-cross-cutting-port-and-event-contracts.md#cache-contract), because the only
  implementable form iterated a process-local key set and never evicted what
  another instance wrote. A key family that needs to invalidate a set it cannot
  enumerate uses the **generation-key** pattern instead: a durable counter bumped
  inside the business transaction and embedded in the key template
  ([architecture/32 § 8.2](../architecture/32-tenant-customization-model.md)), so
  a write makes every stale key unreachable at once without deleting any of them.
  The counter is domain state, never a cache entry — an evicted counter would make
  abandoned keys addressable again.
- L1 protects the per-pod hot path. P02d-3's definition families use a fresh
  durable generation probe for cross-pod consistency, without L2 or events.
  Other families follow the per-family consistency policy in the table above.
- The 15-min L2 figure is an **upper bound**, not the typical refresh window —
  eager invalidation via Dapr is the typical path; the TTL is the safety net.
- A "60s cache" reference in any other document refers to L1; a "15-min TTL"
  reference refers to L2. These are not in conflict.

### `ISecretProvider` (secrets)

- Secrets are read **at startup** through `ISecretProvider` and bound to
  `IOptions<T>`. Runtime re-fetches happen via `IOptionsMonitor<T>` with a
  Vault-driven refresh — never an ad-hoc `ISecretProvider.GetAsync` call inside a hot
  path.
- **Until the Vault adapter lands, that refresh path does not exist.** `Development` and
  `SaaS` both run on `ConfigurationSecretProvider`, which resolves through
  `IConfiguration` at composition time — including the Sentry DSN, which
  `ErrorTrackingRegistration` reads once during registration. There is no configuration
  reload and no options rebinding behind it, so **every secret is fixed for the lifetime
  of the process and changing one is a redeploy**. That is not an oversight; it is
  precisely what makes the Vault trigger above legible — "a production secret must rotate
  without a redeploy" is a condition this arrangement cannot satisfy by construction, so
  the day it is required is the day the adapter is required. Do not describe
  `IOptionsMonitor<T>` refresh as available before then.
- The secret namespace is `learnstack/{deployment}/{module}/{key}` (e.g.
  `learnstack/saas/notifications/email-provider-api-key`). The deployment segment
  matches `DeploymentMode` (lower-case).
- No secret may appear in code, in `appsettings.*.json` checked into git, or in
  container env vars. The pre-commit hook scans for high-entropy strings; CI fails on
  hits.

## Tenant API authentication

[ADR-0064](../decisions/0064-tenant-api-authentication-boundary.md) supplies the
in-process tenant resource-server boundary. Its one stock JWT/OIDC scheme uses
explicit issuer configuration and closed projection/admission owners; API startup
validates configuration without contacting Keycloak. That boundary introduced no
admin adapter or client secret; P03-2 separately implements live Membership and
policy checks. P02b-6 owns realm reconciliation, P02b-7 the
BFF/session transport, Phase 03 application authorization, and Phase 11 production
IdP provisioning and distributed/edge capacity. The gateway below remains gated;
it cannot replace the API's own validation and host reconciliation.

Accepted [ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md)
adds a separately authenticated native scope source, not a provider Admin API
adapter or another token issuer. Its secret stays behind the existing startup
configuration boundary; private AuthorityId projection grants no authority.
[Security](11-security.md#native-scope-and-global-self-admission) owns bounded
rotation and evidence admission. Discovery owners remain sequential on the
[ordinary business source](05-database.md#p03-3-storage-and-replay-contract),
without enlarging the authorization/evidence lanes. Runtime qualification remains
in the phase Status block.

### Retained identity-provider history

**Derives from:** [ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md).

`IIdentityEventProvider` / internal `KeycloakIdentityEventProvider` is a separate
read-only adapter, not an extension of BFF credentials or human administration.
The API owns the poller, one actual HTTP owner and fixed no-retry provider
resilience policy. The private `ProviderEventIntakeSource` owns at most two
actual machine-database checkouts, without a queue or public connector. Actual
work and cleanup settle before capacity is returned. Shutdown joins these owners;
a cancellation budget grants no physical-retirement credit.

Ordinary tenant `IOutbox` production and the required Audit inbox subscriber remain
the only cross-module path. No broker, webhook endpoint or job-worker pool is
added. The [provider specification](../modules/identity/providers.md#retained-user-event-reader)
owns adapter configuration; [Database Standards](05-database.md#provider-event-intake-storage)
owns source qualification and SQL; the [realm runbook](../../infra/keycloak/README.md)
owns installation and recovery.

### Confined tenant federation adapter

**Derives from:** [ADR-0099](../decisions/0099-confined-tenant-federation.md).

`IFederationProvider` / internal `KeycloakFederationProvider` is the first runtime adapter
that writes to the Keycloak Admin REST API, and `IFederationEgressFetcher` / internal
`FederationEgressFetcher` is the only fetcher of a tenant-supplied URL. Both live in
`LearnStack.Infrastructure.Identity.Federation`, introduce no SDK, and are selected by the
API composition root only when the `learnstack-federation-admin` secret
(`Federation:ClientSecret`) is configured; otherwise the Identity fail-closed defaults stay
registered. The adapter's resilience is `IProviderResilience<IFederationProvider>` from
`Resilience:federation` with retry disabled, because a retried provider write can land
after its outcome settled; the timeout is 2.5 s, the circuit breaker on, and the
bulkhead exactly 4 without a queue. These values are fixed: the composition root
refuses any other value at startup, and refuses breaker parameters outside the ranges
the provider specification states.
The same class implements the operator port `IFederationOperator`
([ADR-0099](../decisions/0099-confined-tenant-federation.md) Amendments 10 to 13),
held only by the operator's owner and by the adapter, and built as a second instance
with its own `IProviderResilience<IFederationOperator>` pipeline of the same fixed
shape so that an operator sweep cannot starve a tenant's calls; its fail-closed default
is registered beside the provider's. It adds one provider route, a paged listing of
the realm's instances. The operator egress allow-list `Federation:Egress:AllowedHosts`
is composition configuration, never tenant input. The
[provider specification](../modules/identity/providers.md#tenant-federation-adapter) owns
the admitted calls, profile and egress rules; the
[realm runbook](../../infra/keycloak/README.md#federation-administration-client) owns the
client, the realm invariants and recovery.

### Confined account-removal adapter

**Derives from:** [ADR-0107 § 7](../decisions/0107-data-request-fulfillment-and-account-closure.md).

`IIdentityProviderAccountRemoval` has one deleting method and a pure preflight check
(`CanRemove`, which Begin asks before it moves anyone), deletes one person's
identity-provider account, and has one caller of the deletion: the closure's Finalize,
whose one call of the method an architecture rule pins. Its default,
`RefusingIdentityProviderAccountRemoval`, refuses every call without a network effect;
the internal `KeycloakAccountRemoval` in
`LearnStack.Infrastructure.Identity.AccountRemoval` replaces it at the API composition
root only when the `learnstack-account-removal` secret (`AccountRemoval:ClientSecret`)
is configured. The client holds `manage-users`, which can also create and update users
and reset credentials in the shared realm, so the adapter builds two routes (the token
endpoint and `users/{id}` for a canonical UUID), sends two verbs (the token POST and the
deletion DELETE), and keeps the subject and the secret out of every log, audit row and
exception message. A refusal logs one closed reason code at Warning (event 7125) and a
call that did not finish logs one closed cause (event 7126); neither logs anything else
of the call, and the [runbook](../runbooks/account-removal-client.md) lists the codes. A
`404` is absence only when it is the provider's own answer: JSON whose `error` is
`User not found`, read from at most 256 bytes and neither kept nor logged. The type
alone is not enough, because a gateway or an unrouted path answers `404` in JSON as
well, so no hop in front of the provider can make a closure finish. Its resilience is
`IProviderResilience<IIdentityProviderAccountRemoval>` from `Resilience:accountRemoval`:
no retry, because the closure's Finalize is the repeatable retry and a repeat inside
the pipeline would hide a lost answer; the timeout is 5 s and the adapter's own
cancellation sits one second later, so that the breaker records the timeout; the
circuit breaker is on within the federation adapter's ranges and the bulkhead is
exactly 1 without a queue. These values are fixed: the composition root refuses any
other value at startup. The [provider specification](../modules/identity/providers.md#account-removal-adapter)
owns the call, answer and token rules, and the
[runbook](../runbooks/account-removal-client.md) owns the client, its blast radius,
rotation and leak response.

## APISIX Gateway

- APISIX runs in **standalone mode** (YAML hot-reload, no etcd) per ADR-0015.
- The gateway is the **only** ingress for tenant-facing traffic. Direct ingress to
  `LearnStack.Api` pods is blocked at the network level.
- Plugin chain order, per route:
  1. `cors` (preflight separated from authenticated cross-origin)
  2. `jwt-auth` (Keycloak `learnstack` realm token verification — defense-in-depth; the
     API re-verifies internally)
  3. `limit-req` / `limit-count` (rate limit, per-tenant)
  4. `proxy-rewrite` / `request-id` (correlation id injection)
  5. `prometheus` (metrics export)
- Hub-facing internal routes (`/api/internal/*`) live under a **separate APISIX
  instance** (or a separate route set bound to a dedicated SSL object that pins
  `client.ca` to the LearnStack-internal CA — mTLS in APISIX is SSL-object config,
  not a route plugin) plus a route-level `ip-restriction` for the Hub egress range;
  the client certificate must be signed by that CA per
  [ADR-0019](../decisions/0019-learnstack-hub.md). The commented `/api/internal/*`
  stub in `infra/apisix/apisix.yaml` documents the canonical shape.
- Gateway config lives in `infra/apisix/` as version-controlled YAML. Hot-reload via
  `apisix reload` after a config change; no in-place edit of running configs.

## Outbox and Inbox

- Accepted ADR-0057 requires immediate `IOutbox.EnqueueAsync` INSERT through
  the enrolled, announced, writable `IUnitOfWork.Connection`/`Transaction`.
  It opens/commits nothing and never calls `IEventBus`. State, outbox and MUST
  audit share that transaction, regardless of module `SaveChanges` calls.
- Producer frames compare live announcement generation and tenant, including
  unresolved provisioning. `id = EventId`; duplicate enqueue fails. Type identity
  stays assembly-qualified; runtime JSON uses frozen `PayloadJsonOptions`.
  Additional fields are identifiers only, complete canonical UTF-8 payloads fit
  the inclusive 262,144-byte cap, and JSON `metadata` is SQL NULL. This adds no
  DDL CHECK. P02b-1 Steps 2/3 implement immediate enqueue, successful-save
  collection and the completed-provisioning publisher. Step 4 implements the
  production censuses and catalogue enforcement; the
  [delivery record](../roadmap/phase-02b-delivery-log.md#p02b-1-step-4--producer-enforcement-and-closeout-2026-10-12)
  owns final verification and review status.
- Only the owner drains successful-save domain events before invariants/MUST
  audit/commit. Domain handlers only translate to outbox; a total 256-event bound
  permits no recursive mutation. Produced-work receipts propagate to ancestors;
  a returning `Result.Fail` poisons the shared unit before frame resolution.
  Joiners neither drain nor clear the owner; terminal paths discard state.
- ADR-0046 accepts a single just-in-time normal claim with a fresh acquisition
  token and database-time lease. Every transition is token/expiry fenced; expired
  claims recover before publication. Six claims total use delays 1 s, 5 s, 30 s,
  5 min and 1 h. Terminal requests never publish or increment attempts; explicit
  terminal state commits atomically with MUST audit through the confined fifth seam.
- P02b-2's API-owned dispatcher source uses the existing bypass role with exact
  status grants and audit INSERT-only. [Database Standards](05-database.md#grant-matrix)
  owns grants and canonical schema. No batch-held fallback, EF set-based write,
  arbitrary type loading or free-form persisted exception descriptor is permitted.
- P02b-3 implements the shared transport-owned inbox keyed by tenant/subscription/
  event. Its claim precedes handler construction; business state, inbox completion,
  produced outbox, MUST audit and fenced ledger completion share the app-role owner.
  The shared delivery ledger retains one validated envelope copy per tuple and
  owns independent retries/terminal/replay. Step 4's scheduler uses the confined
  bypass source for routing/status only; business execution uses `learnstack_app`.
  Exact Pending/privileged type/subscription pairs are held while accepted Active
  siblings can run. Targeted replay resets only a completed terminal Active
  ordinary tuple with no lease; the scheduler later invokes that executor, never
  broadcast. It never resets a completed inbox; the outbox processor remains the
  only production publisher.
- Operator routes, permissions and producer reset/fencing belong to Phase 03.
  Brokers and retention purge remain demand-gated Phase 11. P02b-2 Step 3
  implements hosted producer dispatch, with both independent review rounds complete;
  Step 4 enforcement and local closeout are complete; all four steps completed
  both independent review rounds. The [merge closeout](../roadmap/phase-02b-delivery-log.md#p02b-2-merge-and-closeout-2026-10-13)
  owns CI/merge status. P02b-3 Steps 1–4 implement shared storage, durable acceptance,
  transactional execution and independent scheduling/terminalization/replay. Its
  real defaults are Active with Step 5 initialization and semantic Seeder handoff. The
  [Step 5 record](../roadmap/phase-02b-delivery-log.md#p02b-3-step-5--useful-defaults-and-semantic-seed-handoff-2026-10-13)
  records that step's validation and reviews. The
  [Step 6 record](../roadmap/phase-02b-delivery-log.md#p02b-3-step-6--production-enforcement-and-pr-closeout-2026-10-13)
  owns current enforcement, validation and review/PR status.
- Controlled subscriber tasks retain their actual app-role scope through
  cancellation callbacks and cleanup. Timeout closes the sticky commit gate
  before invoking callbacks. Acknowledged durability survives cleanup faults;
  retained tasks block their local execution partition and consume bounded capacity.
  Acceptance uses a separate serializer lane and never waits for subscriber cleanup.
  Shutdown observes one total finite budget and the host token.
- Subscriber observation emits the nine instruments defined by
  [Observability Standards](10-observability.md#required-metrics), with finite
  declared event/subscription labels. Gauges read immutable memory snapshots;
  failed refresh preserves stale data and makes health unhealthy. The `delivery`
  check is registered and unmapped; `/healthz` remains liveness-only.

Full deep dive: [15-event-and-outbox.md](../architecture/15-event-and-outbox.md).

## Hub HTTPS Contract Surface

This is the day-to-day reference for the surface;
[ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) is the decision that
governs it, and the Hub-side halves live in the `learnstack-hub` repository.

### The two invariants

The surface is governed by **two invariants, not by an endpoint count**. The corpus
previously said "exactly four", which was never true — ADR-0019's own decision section
enumerates six paths — and protecting the number caused real damage: TLS private keys
were tunnelled through the entitlement payload to avoid declaring a fifth endpoint, and a
host lookup was added to the Hub client without being recorded at all.

1. **The Hub stores no tenant content.** Courses, lessons, learners, enrollments,
   classroom sessions, media and content entries live exclusively in LearnStack. The Hub
   holds tenant *metadata* — plan, subscription, licence, custom domain, compliance caps,
   aggregated usage. Held by `Hub_NeverStores_TenantData`, a Hub-schema scan owned and
   run by the Hub repository from [Phase 02c](../roadmap/phase-02c-hub-foundation.md).
2. **Every LearnStack↔Hub crossing goes through a named adapter** —
   `IEntitlementProvider`, `IUsageReporter`, `IHubTenantSync`. No other type in the
   codebase may hold a Hub client. `LearnStack_Modules_DoNotReference_Hub` holds the
   modules to it from Phase 02a Packet 10, and
   `Hub_Client_Referenced_Only_By_Named_Adapters` the rest of the codebase from
   [Phase 02c](../roadmap/phase-02c-hub-foundation.md), which ships the first Hub client.

Adding an endpoint still requires an ADR — not because the count is sacred, but because
the surface is a cross-repository contract and both repositories have to agree on it.

### The endpoint set

**Hub → LearnStack** — served by the internal listener only, never routed publicly:

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/api/internal/tenants` | Create tenant + default organization |
| `PUT` | `/api/internal/tenants/{id}/entitlements` | Push the entitlement projection |
| `PUT` | `/api/internal/tenants/{id}/status` | Suspend / activate / archive |
| `DELETE` | `/api/internal/tenants/{id}` | Terminate |
| `GET` | `/api/internal/tenants/{id}/usage` | Pull aggregated usage |
| `PUT` | `/api/internal/tenants/{id}/host-mappings` | Push host → `(tenant_id, organization_id?)` mappings |

**LearnStack → Hub:**

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/api/v1/internal/license/verify` | Verify / pull the entitlement projection |
| `POST` | `/api/v1/internal/license/refresh` | Scheduled phone-home refresh |
| `POST` | `/api/v1/usage/report` | Report a usage metric (idempotent) |
| `POST` | `/api/v1/internal/tenants/{id}/custom-domains` | Submit a custom domain on behalf of a tenant admin (proxied; `IHubTenantSync`) |

The Hub's own tenant-facing and operator-facing APIs (`/api/v1/tenants/*`,
`/api/v1/subscriptions/*`, `/api/v1/webhooks/*`) are **not** part of this surface. They
are the Hub's public API, governed by the Hub repository.

### Rules

- **Every** endpoint above carries the full auth chain: **mTLS** + **signed JWT (RS256,
  `aud=learnstack-internal`, `exp ≤ 5 min`, replay-protected `jti`)** + **HMAC body
  signature**. All three must validate — but they fail at **two different layers**, and
  the distinction is not cosmetic. `/api/internal/*` is bound to its own mTLS listener
  and is **never proxied by APISIX**
  ([30-api-gateway.md § Topology](../architecture/30-api-gateway.md)), so a missing,
  expired or untrusted client certificate is rejected **during the TLS handshake**:
  there is no HTTP request, therefore no status code and no response body. Only the JWT
  and HMAC checks can return `401`, and they do so with no detail leak. A document
  promising `401` for an mTLS failure is describing a listener that does not exist.
  See [11-security.md § Hub Contract Surface](11-security.md).
- **TLS certificates and private keys never travel in the entitlement payload.** That
  payload is cached in `platform_entitlement_cache`, logged, audited and mirrored — every
  property you do not want a private key to have. Certificate material moves between the
  Hub-owned and LearnStack-owned secret stores by secret-store replication, referenced
  from the `host-mappings` payload **by path, not by value**.
- **Host resolution never calls the Hub.** `IHostToTenantResolver` reads
  `platform_host_to_tenant` and nothing else; `IHubClient.LookupHostAsync` does not
  exist. Putting the Hub on the hot path of an anonymous page load means a Hub outage
  takes tenant marketing sites down — see § Host → Tenant Resolution below.
- The Hub URL is read once at startup via `ISecretProvider` and bound to an
  `IOptions<HubOptions>` instance. Inject `IOptionsMonitor<HubOptions>` where dynamic
  refresh is needed.
- The projection's wire shape is pinned by a checked-in `entitlement-v1.schema.json` and
  a snapshot test in **both** repositories. A shape change that lands in one repository
  and not the other is a contract break, and the snapshot tests are what catch it.
- The Hub-backed adapters themselves are demand-gated: `NullEntitlementProvider` is the
  registered implementation in **every** deployment mode until a tenant must be billed or
  plan-gated, at which point the adapters land in
  [Phase 02c](../roadmap/phase-02c-hub-foundation.md)
  ([ADR-0035](../decisions/0035-demand-gated-infrastructure.md),
  [ADR-0045 § 4](../decisions/0045-entitlement-and-feature-flag-socket.md)).

## Entitlement Projection

- `platform_entitlement_cache` belongs to `IEntitlementProvider`. The only sanctioned
  reader **and** writer of it is an `IEntitlementProvider` implementation — no module
  reads or writes that table, Tenancy included
  ([ADR-0045 § 2](../decisions/0045-entitlement-and-feature-flag-socket.md)). Writes go
  through `IEntitlementProvider.RefreshAsync`, driven by the Hub's push to
  `PUT /api/internal/tenants/{id}/entitlements`, which carries the tenant in its path;
  the `learnstack.hub.entitlement` event is the eager invalidation signal for the caches
  in front of the projection, never the write path
  ([ADR-0045 § 1](../decisions/0045-entitlement-and-feature-flag-socket.md)).
  `RefreshAsync` compares the incoming `generation` **inside** the write statement and
  applies a push whose generation is **at least** the stored one; a strictly older push
  changes no column and reports `IgnoredAsStale`, because a stale push must not
  resurrect a revoked plan. The equal case is the provisioning flow — the provisioning
  insert writes `generation` default 1 and the Hub's first projection for that tenant
  also carries 1 — and re-applying the current generation is idempotent
  ([ADR-0045 Amendment 1](../decisions/0045-entitlement-and-feature-flag-socket.md)).
- `IFeatureFlags` — `IsEnabledAsync(FeatureKey)` and `GetLimitAsync(LimitKey)` — is the
  only module-facing read path, and it **composes** over the provider rather than
  querying the table: a plan-projected key resolves through
  `IEntitlementProvider.GetAsync`, a tenant-flag key reads `tenant_feature_flags`, and
  the killswitch overlay is applied last. Direct SQL against
  `platform_entitlement_cache` from any module is forbidden (architecture test
  `Modules_Do_Not_Read_Entitlement_Cache_Directly`).
- The resolution order is **normative**
  ([ADR-0034](../decisions/0034-hub-contract-surface-invariant.md)):
  `L1 in-process → L2 ICacheService → platform_entitlement_cache → Hub`. The durable
  projection sits **between** the caches and the Hub precisely so a cold cache during a
  Hub outage falls through to a stored answer with a recorded `grace_until`, rather than
  throwing out of a feature-flag check. Every `FeatureKey` descriptor declares its
  **failure class** — fail-open or fail-closed — in the registry rather than at the call
  site, and names the killswitch that gates it as a nullable `KillswitchKey`. Neither is
  inferred from the key string: inference would leave a renamed key silently ungated
  ([ADR-0045 Amendment 1](../decisions/0045-entitlement-and-feature-flag-socket.md),
  [21-feature-flags.md § Typed Catalog](../architecture/21-feature-flags.md)).
  Walking that order is the **provider's** job, not
  `IFeatureFlags`'s: `HubEntitlementProvider` implements it in
  [Phase 02c](../roadmap/phase-02c-hub-foundation.md), and `NullEntitlementProvider`
  answers from constants and reads no table.
- Cache TTLs: **L1 (in-process `IMemoryCache`)** = 60s; **L2 (Dapr state → Valkey)** =
  15-minute upper bound. Eager invalidation flows from the Dapr event
  (`learnstack.hub.entitlement` / `learnstack.cache.invalidation`); the TTLs are the
  safety net, not the typical refresh window.
- For air-gapped deployments, `SignedLicenseKeyEntitlementProvider` reads a signed
  `.lic` file and runs the same projection write path; the rest of the system is
  source-agnostic.

## Host → Tenant Resolution

- The `platform_host_to_tenant` table is the **only** authority for
  `host → (tenant_id, organization_id?)` mapping. It is populated through
  `PUT /api/internal/tenants/{id}/host-mappings` for SaaS / Dedicated and by
  configuration for Self-Hosted.
- `IHostToTenantResolver` is the only sanctioned read path, and it reads
  `platform_host_to_tenant` and **nothing else**. It does not call the Hub — not on a
  cache miss, not as a fallback, not ever
  ([ADR-0034](../decisions/0034-hub-contract-surface-invariant.md)). Host resolution sits
  on the hot path of every anonymous public page load; a resolver that calls a control
  plane converts a Hub outage into a tenant-marketing-site outage.
- A cache miss re-reads the table. An unknown host is a 404, not a Hub lookup.
- P02d-4 accepts host-resolved `/api/v1/public/site` bootstrap under
  [ADR-0052](../decisions/0052-anonymous-public-read-boundary.md), without public
  tenancy IDs or a caller route/query/body host selector. The API continues to use
  the resolver directly; no public resolver endpoint or edge registry is added.
  P02d-4 Step 2 implements bootstrap; resolver authority and its cache remain
  unchanged. P02d-5 owns the authenticated server hop and renderer consumer.
- Custom-domain activations on Hub push a new host-mapping set; LearnStack updates
  `platform_host_to_tenant` and invalidates the resolver cache. Once the event-bus
  adapter lands, the same update also arrives as
  `learnstack.hub.custom-domain.activated` / `.deactivated` — the push endpoint remains
  the authority, the event is the invalidation signal.

## Audit Plumbing

- Audit capture is wired through one shared pipeline; modules do **not** write to
  `audit_log` directly. Assembly placement is settled by
  [ADR-0044 § 11](../decisions/0044-audit-write-path.md): `AuditLogBehavior` stays in
  `LearnStack.Application/Pipeline`, because either `Infrastructure` home the corpus
  named would invert the Application → Infrastructure dependency the canonical pipeline
  order rests on; the ports — `IAuditStore`, `IAuditStateCapture`, `AuditEntryDraft`,
  `AuditIntent`, `AuditEntryId` — live in `LearnStack.SharedKernel.Audit`, and so do the
  value types those ports carry: `OperationType`, `OperationClass`, `AuditOutcome`,
  `AuditClassification`, `AuditIntentState` and `CapturedEntityChange`
  ([ADR-0044 Amendment 3](../decisions/0044-audit-write-path.md)). Declaring them in the
  Audit module's `Domain` instead is a project cycle — that project already references
  SharedKernel — so `AuditEntry` consumes them and does not declare them.
  `PostgresAuditStore`, `AuditStateCapture` and `AuditChangeTrackerInterceptor` live in
  `LearnStack.Infrastructure.Audit`; and `AuditEntry`, `AuditConfig` and `AuditDbContext`
  live in the Audit module.
- A command/query/event becomes audited by the **catalog** (MUST/SHOULD/MAY
  classification per [18-audit-coverage.md](18-audit-coverage.md)) and the MediatR
  `AuditLogBehavior`; there is no per-module audit code.
- `IAuditStore` is the only sanctioned write path; the architecture test
  `Modules_Do_Not_Write_AuditLog_Directly` is the rule that enforces it. The
  original four write methods retain their contracts, with no update method:
  `WritePendingAsync` on the ambient transaction, the two
  standalone writers (`WriteStandaloneAsync`, `WriteBestEffortAsync`), and
  `WritePlatformScopeAsync`, whose only caller is `EnterPlatformAdminScope(reason)` —
  it writes its security-event row on its own platform-role connection before the
  operation runs, and commits it there rather than on the scope's transaction, so an
  operation that later fails is still recorded
  ([ADR-0044 § 10](../decisions/0044-audit-write-path.md),
  [05-database.md § How `EnterPlatformAdminScope(reason)` reaches `learnstack_platform`](05-database.md)).

Accepted ADR-0046 adds the confined fifth method
`WriteEventTerminalAsync(AuditEntryDraft, EventTerminalTransition, DbConnection,
DbTransaction, CancellationToken)`, implemented in P02b-2 Step 2 with both
independent review rounds complete. P02b-4 Step 5 adds ADR-0047's separate sixth
`WriteJobTerminalAsync` method
with its actual job-row witness; its delivery record owns qualification/reviews.
Its restricted witness comes only from the actual successful fenced terminal UPDATE.
The store validates declared operation/class/type, row identity and live caller
transaction, then INSERTs without opening/committing a transaction. Existing four
writes retain their contracts. The terminal UPDATE and audit commit together, or
both roll back. Tenancy owns producer terminal audit in P02b-2 and
`platform.delivery.dead_letter` in P02b-3 Step 4. The subscriber witness uses only
actual routing/terminal identity and a validated attempt trace; it adds no
causal-envelope or payload read to the bypass scheduler. See
[Audit Coverage](18-audit-coverage.md#required-behaviours).

The dispatcher's two stores have a second writer, the operator recovery owner of
[ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md): a fenced
subscriber replay and a narrow producer reset, each behind an operator admission and
each writing its MUST row through a sibling witness (`OperatorRecoveryTransition`) on
the same outbox-role transaction. The owner holds no credential: it is a DI consumer of
the two stores, whose third connection slot is reserved for it, and `IOperatorRecovery`
is the only port the two acts hold. The inspection that precedes a reset runs in the
platform scope on column grants through `IDeliveryInspection` and writes no change.

## Background Jobs and Hangfire

Accepted [ADR-0047](../decisions/0047-transactional-background-job-runtime.md)
owns H1: stock Hangfire transports opaque wakeups; LearnStack records own business
intent, attempts, tenant/organization authority and completion. The
[P02b-4 delivery record](../roadmap/phase-02b-delivery-log.md#source-lifetime-and-facade-continuation-2026-10-16)
owns current implementation/qualification status; Step 4 qualifies API activation.

**Accepted lifecycle addition — 2026-10-16.**
[ADR-0059](../decisions/0059-owned-hangfire-server-generations.md) selects public
stock process composition and one actual generation per pool, replaced only
after actual stock/LearnStack work, callbacks and cleanup finish. Shared fetched-job
heartbeat and expiration belong to an API-instance owner independent of every
pool generation. Local drain closes admission without canceling admitted private
work; host stop uses the existing finite shared external join budget. Exact fixed
options, concrete storage/connection surface parity, lifecycle fences, closed
cancellation/diagnostic callbacks and process exit require production qualification.
Only the two ADR-0047 progress clauses disclosed in
[Amendment 2](../decisions/0047-transactional-background-job-runtime.md#amendment-2--owned-server-lifecycle-and-bounded-availability-supersession-2026-10-16)
are qualified: a draining pool can block unrelated same-pool tenants with a spare
slot and below four retained overruns, including after storage recovery, until
actual cleanup. Other healthy pools remain independent subject to common
dependencies; hard retention bounds, attempts, reservations and quiescence hold.
The [Step 4 adaptation](../roadmap/phase-02b-delivery-log.md#maintainer-acceptance-and-step-4-adaptation-2026-10-16)
is authorized. Step 4 locally qualifies the shipped lifecycle and API composition;
its delivery record owns both full reviews and verified corrections.

**Accepted exceptional boundary — 2026-10-16.**
[ADR-0060](../decisions/0060-fatal-hangfire-startup-and-unsafe-unwind.md) selects
nongraceful whole-API termination for opaque prevalidated constructor failure or
observed Core unwind without qualified normal child-join evidence, before or after
capture. This explicitly qualifies healthy-other-pool availability through dated
ADR-0047/0059 amendments; ordinary classified pre-child faults, qualified cleanup
and heartbeat draining retain ADR-0059. A startup stall alone is retained/unhealthy.
Process-wide job-start/replacement gates close first; death releases no durable
attempt, external uncertainty or reservation. Real fatal-child, callback/dump and
worker/PostgreSQL qualification remains mandatory before activation. Phase 11 owns
production supervision and crash diagnostics; acceptance claims no delivered runtime.

**Accepted native CI boundary — 2026-10-18.**
[ADR-0062](../decisions/0062-native-crash-proof-ci-provisioning.md) authorizes a
named CI-only owner to verify or set the fixed file collector on an exclusive
disposable hosted native-proof VM, without restoration. Native/ordinary Docker
execution stays complete behind the existing required integration result. This
is not developer/shared/production host authority or a weaker child precondition.
The closed owners are `scripts/ci-native-provisioning.py` and
`scripts/ci-native-tests.py`; their offline subprocess/partition controls run in
`meta`. Exact discovery/result identities and all required execution outcomes gate the
aggregate. The [CI record](../roadmap/phase-02b-delivery-log.md#adr-0062-acceptance-and-ci-implementation-2026-10-18)
owns reviews and actual hosted qualification. Local controls do not qualify the
hosted process boundary, complete partitions or their budget fit.

**Complete bounded CI execution — ADR-0063.** The
[testing standard](06-testing.md#complete-bounded-ci-assignments) owns actual
selector/assignment/result requirements and retry procedure. The tracked plan
and literal workflow matrices provide finite base/Architecture/ordinary/native
execution behind the same seven protected results. Only the two aggregates gain
job-scoped `actions: read`; executors retain `contents: read`. Base/Architecture
add only an owned transient systemd/cgroup seam on exclusive hosted Ubuntu 24.04
VMs, without Docker or collector authority. Native's ADR-0062 authority remains
exclusive. No application runtime, production infrastructure or local/shared
host authority follows. [ADR-0094](../decisions/0094-forty-five-minute-backend-execution-windows.md)
sets verified Architecture and ordinary to forty-five minutes
([ADR-0082](../decisions/0082-current-source-ci-execution-windows.md) set 25/30);
base/native retain twenty, aggregates and meta five. The testing standard owns
the closed expected-producer bounds, unchanged reserves and operation caps,
including [ADR-0091's](../decisions/0091-native-inventory-phase-allocations.md)
narrow native inventory exception; actual final-source fit is recorded in the
phase.

- Step 4's API composition registers one `BackgroundJobHostedService` over
  [`BackgroundJobRuntime`](../glossary.md#background-jobs), with singleton hosted
  aliases for the actual `OutboxProcessor` and `DeliveryProcessor`. Bind their
  positive source-use witnesses before startup; duplicate processors or an absent
  binding cannot stand in for completed messaging work. The facade owns bootstrap,
  pools, shared components and bridge under one finite external shutdown budget;
  actual joins continue after caller waiting ends. Its health check reads memory
  and remains unmapped. Step 4's full reviews and verified qualification corrections
  are complete in its owning delivery record.
- Native wrapper waits are armed separately for each stage. `TransactionTimeout`
  bounds framework admission and transactional/prepare/finalize stages.
  `SqlTimeout` bounds external-state reads, Arm/Outcome, recovery acquisition,
  no-start checkpoints and recovery disposition.
  `ExternalWaitTimeout` bounds Execute; `ProbeTimeout` bounds Reconcile, checkpoint
  history and recovery confirmation. Expiry closes late admission while actual
  work, private cancellation callbacks and cleanup remain owned. The
  [Step 7 record](../roadmap/phase-02b-delivery-log.md#p02b-4-step-7--external-stages-and-recovery-2026-10-17)
  owns the stage-wait qualification.
- A per-pool server-metadata heartbeat fault makes `jobs` unhealthy during retry,
  before draining. Only confirmed stored heartbeat success clears it. Two fixed
  maintenance health entries separately report expiration and fetched-job renewal
  state, outcome, actual join, resource ownership and storage fault. No provider
  object or SQL runs in health observation.
- Modules submit typed registered jobs on their announced business transaction.
  Transactional and external prepare/execute/finalize profiles retain distinct
  owners; vendor success is not business completion. Events keep their independent
  durable subscriber contract.
- Tenant/group capacity admission counts all unreleased reservations after the
  shared mutex wait and intersects an optional registered Hard limit with the
  operational ceiling. Refusal spends no attempt. Successful business completion
  releases atomically; grouped transactional rollback/no-start release requires
  positive original cleanup and distinct recovery authority through the exact
  app-role checkpoint.
  Missing local cleanup preserves occupied capacity in paced recoverable parking.
  The [Step 6 record](../roadmap/phase-02b-delivery-log.md#p02b-4-step-6--tenant-capacity-reservations-2026-10-16)
  owns passing local qualification, both completed full review rounds and verified
  corrections.
- Definition/queue/recurrence keys come from finite code registries. Only the two
  exact opaque wrappers reach vendor invocation storage. No UI-defined callbacks,
  dashboard or serialized tenant/organization/context authority is admitted.
- Version-23 vendor tables live in `public`, classified separately from
  tenant-owned business tables. Migration-owned installation and exact runtime
  grants follow [Database Standards](05-database.md); workers never prepare schema.
- Accepted [ADR-0058](../decisions/0058-bounded-stock-hangfire-maintenance.md)
  suppresses only exact stock `CountersAggregator` and `StatisticsHistoryAttribute`
  through public hooks. Fail-closed inventories preserve stock expiration,
  `PostgreSqlHeartbeatProcess`, state counters and required admission/retry filters.
  No enabled command overrides finite driver I/O with zero; no socket exception
  exists. Source/reset and enabled-path response-loss proofs remain mandatory.
- The stock synchronous connection factory and schema bootstrap join the guarded
  source's actual asynchronous acquisition at their common synchronous entry.
  This keeps the driver's cancellable DNS/socket path
  instead of its synchronous positive-fraction socket-timeout truncation. It
  introduces no detached wait, deadline extension or cleanup witness. Physical
  role validation and its disposal do not capture a caller's synchronization
  context; every newly opened connector still crosses the same role guard.
- One API-instance owner shares the actual stock expiration component across pools
  on an owned background thread. The internal interval is exactly one millisecond;
  the owner supplies one-hour cadence after completion and cancelable pacing/backoff.
  Its positive wait is at most five minutes (default five), plus at most one second
  of cleanup waiting. Actual work/resources remain owned through late completion;
  no duplicate starts, spin or disposal in use is permitted. Maintenance adds no
  business worker/reservation and is accounted separately from workers-plus-four
  and bridge-four. Host stop uses one shared shutdown budget. Retained maintenance
  makes unmapped `jobs` health unhealthy with a fixed separate maintenance dimension
  and bounded progress/outcome code; Phase 11 owns readiness routing/alerts.
- Database Standards owns the reset-safe five-second idle-session cleanup setting,
  source deadlines and [shared-source lifetime and current Step 4 capacity floor](05-database.md#shared-dispatcher-source-lifetime-and-capacity).
  `MessagingPrivilegedLifetime` and the concrete connection-cleanup seals preserve
  that source through actual privileged work. Per-statement/lock bounds do not
  bound a whole pass; later acquisition lanes require requalification. Independent
  pool progress under contention remains a real qualification obligation.
- Vendor counter totals are approximate: expiration compaction can lose subtotals
  or discard nonpositive sums, and duplicate wakeups defeat a per-business-job row
  ratio. New historical timelines are unavailable; old history expires. Fewer live
  rows do not promise disk shrinkage, bounded backlog/store size or recovery rate.
  Phase 11 owns operational retention/space and measured production capacity.
  Step 2 implements source/reset qualification; Step 4 completes actual maintenance/
  component/filter/pool qualification. Step 9 implements observation/enforcement
  and locally qualifies both extended catalogue obligations; its delivery record
  owns full-review, local packet-closeout and real PR-head CI qualification status.

### Bounded invitation SMTP consumer

**Accepted contract; runtime qualification remains separate.** P03-4 supplies the
first production external definition through
`IInvitationEmailOperation : IBackgroundJobExternalOperation<InvitationEmailPlan,
InvitationEmailOutcome>` in Identity Application.Contracts and
`InvitationSmtpOperation` in Identity Infrastructure. Common Infrastructure owns
the SMTP transport and encrypted provider storage; neither is a notification
aggregate or a new scheduling engine. Phase 08a continues to own the general
notification feature. The [Identity provider specification](../modules/identity/providers.md)
owns port/adapter/deployment configuration; [Database Standards](05-database.md#invitation-smtp-provider-storage)
owns provider tables, encryption, grants, exact functions and source accounting.

- `IInvitationEmailStager` stages an immutable encrypted envelope and the typed job
  on the invitation writer's existing ordinary owner. Prepare/finalize use the
  delivered audited MediatR owner through separate tenant and organization request
  types with shared logical audit slugs; Execute/Reconcile keep ordinary application
  access denied. Their identifier-only DTOs carry no authored content or secret.
- The two fixed provider-store functions are the explicit additional external
  custody capability. A nonserialized receipt from the exact validated
  `JobExecutor` invocation binds their authority. No adapter receives a sender,
  UoW, module repository, tenant setter or arbitrary SQL/callback capability.
- The provider-only data source has four retained owner/connector slots and
  actual-cleanup lifetime independent of ordinary business and dispatcher
  sources. SQL timeout/failed cleanup never becomes rollback, quiescence or a
  released physical slot. The database standard owns its full ledger.
- Register the tenant-wide capacity group `identity.invitation_email` with
  operational ceiling **4**, without a new plan limit. Retain the existing
  `external` queue, pool and worker counts; a capacity ceiling does not create
  workers. Unknown operations continue occupying their exact reservations.
- Common `IEmailProvider` uses MailKit/MimeKit **4.18.2** behind
  `IProviderResilience<IEmailProvider>` with port retry disabled. Definite no-effect
  transient retries use the existing counted job admissions. Neither Polly nor
  SMTP reconnection may silently resubmit after possible acceptance.
- Preserve actual SMTP task, cancellation and socket cleanup ownership when a
  finite wait ends. Final 250 plus positively completed work supplies submission
  acceptance; missing final reply or missing durable provider evidence stays
  Unknown. Restart replays an existing immutable receipt, never another send.
- Explicit resend creates a new generation/token/job and invalidates the old
  acceptance secret. It does not release unresolved old provider reservations or
  claim that an already-started old message cannot arrive. Membership acceptance
  remains separately fenced against a second grant.

## Network and Service Topology

- LearnStack monolith → APISIX edge → backend pods (1+).
- Dapr sidecar runs alongside every backend pod.
- Kafka, Valkey, Vault are accessed only via the Dapr sidecar. No direct client
  libraries for these three in application code.
- Postgres is accessed directly (EF Core); Dapr's state-store sits on Valkey, not
  Postgres.
- SeaweedFS is accessed via the configured S3-compatible client (no Dapr binding).

## Forbidden

- Direct `IConnectionMultiplexer` / `IDistributedCache` injection.
- Direct `KafkaProducer` / `ConsumerBuilder` / Confluent.Kafka usage.
- Direct `VaultClient` / Vault HTTP API calls.
- Direct `Sentry.SentrySdk` usage — capture happens via
  `IErrorTrackingProvider` per
  [ADR-0032](../decisions/0032-exception-handling-logging-and-observability.md).
- Reading `DeploymentMode` from inside a module.
- Calling Hub endpoints from anywhere except the dedicated `IEntitlementProvider` /
  `IUsageReporter` / `IHubTenantSync` adapters.
- Resolving a host by calling the Hub. `IHostToTenantResolver` reads
  `platform_host_to_tenant` only.
- Carrying TLS certificates or private keys in the entitlement payload, or in any other
  payload LearnStack caches, logs, audits or mirrors.
- Writing `outbox_messages` from outside the `IOutbox` interface.
- Writing `audit_log` from outside the `IAuditStore` interface.
- Reading or writing `platform_entitlement_cache` from any module. The only sanctioned
  reader and writer is an `IEntitlementProvider` implementation, and it writes through
  `RefreshAsync`.
- Adding a fifth Dapr building block without a new ADR.
- Adding an endpoint to the Hub contract surface without a new ADR.
- Promoting a demand-gated adapter without recording which trigger fired, and amending
  [ADR-0035](../decisions/0035-demand-gated-infrastructure.md)'s table.

## References

- [ADR-0038 Cross-Cutting Port and Event Contracts](../decisions/0038-cross-cutting-port-and-event-contracts.md)
- [ADR-0015 API Gateway: APISIX](../decisions/0015-api-gateway-apisix.md)
- [ADR-0019 LearnStack Hub](../decisions/0019-learnstack-hub.md)
- [ADR-0020 Triple Deployment + Hybrid License](../decisions/0020-triple-deployment-hybrid-license.md)
- [ADR-0021 Feature-Based Entitlement](../decisions/0021-feature-based-entitlement.md)
- [ADR-0032 Exception Handling, Logging, and Observability Architecture](../decisions/0032-exception-handling-logging-and-observability.md)
- [ADR-0034 Hub Contract Surface Invariant](../decisions/0034-hub-contract-surface-invariant.md)
- [ADR-0035 Demand-Gated Infrastructure](../decisions/0035-demand-gated-infrastructure.md)
- [ADR-0044 The Audit Write Path](../decisions/0044-audit-write-path.md)
- [ADR-0045 The Entitlement and Feature-Flag Socket](../decisions/0045-entitlement-and-feature-flag-socket.md)
- [ADR-0058 Bounded Stock Hangfire Maintenance](../decisions/0058-bounded-stock-hangfire-maintenance.md)
- [29-dapr-integration.md](../architecture/29-dapr-integration.md)
- [30-api-gateway.md](../architecture/30-api-gateway.md)
- [33-cross-cutting-concerns.md](../architecture/33-cross-cutting-concerns.md)
- [24-learnstack-hub.md](../architecture/24-learnstack-hub.md)
- [25-deployment-models.md](../architecture/25-deployment-models.md)
- [12-infrastructure.md](12-infrastructure.md) — operational rules (CI/CD, DB ops,
  containers, observability).
