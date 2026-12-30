# Phase 09: Billing, Integrations, and Analytics

## Goal

Deliver payment capabilities, institution storefront billing, external integrations
and operational analytics. [Phase 09a](phase-09a-course-marketplace-pilot.md) consumes
only the [marketplace payment capability](#marketplace-payment-capability) required
for its approved seller and payment arrangement. Institution billing and analytics
keep their own delivery and proof conditions. The search adapter follows its demand
trigger.

## Scope

### Billing primitives

- Product.
- Plan.
- Price.
- Order.
- Subscription.
- Invoice reference.
- Payment provider account.
- **Course access from eligible purchases.** Phase 09 does not own the `CourseAccess`
  aggregate ([Phase 07](phase-07-enrollment-learner-portal.md) does). It owns the
  producer side: an `Order` becoming paid emits a purchase fact through the
  outbox, currently planned as `OrderPaidV1`. Before the first applicable billing consumer
  contract, the producer and consumer agree on durable order and fulfillment
  attribution and explicit product eligibility. The Enrollment module grants
  `CourseAccess` with `source = billing` only when the paid offer includes course
  access and supplies the required attribution. Other purchases remain paid facts
  without a course grant. See
  [Phase 07 § Course access](phase-07-enrollment-learner-portal.md) for the consumer
  contract, and [ADR-0010](../decisions/0010-cross-module-communication.md) for why this
  crossing is an integration event rather than a direct call.

### Stateful entitlement — credit packs and quotas

The [ADR-0018 Amendment (2026-08-08)](../decisions/0018-tenant-driven-customization-model.md)
draws the genericity boundary here explicitly: a ten-session credit pack or a
"three make-up classes per term" allowance is a **platform feature**, not tenant
customization data. A `TenantContentType` JSON Schema can declare a shape; it cannot
declare a ledger that is decremented, refunded, expired and audited.

So the capability is built in code, once, generically — but **no phase in this roadmap
builds it**. [Phase 07 § What `CourseAccess` is not](phase-07-enrollment-learner-portal.md)
and [Phase 10](phase-10-english-learning-mvp.md) both say so, and this phase agrees: a
ledger that is decremented, refunded, expired and audited is a platform feature needing
its own ADR and its own release, not a field bolted onto an access grant.

What Phase 09 does own is the **purchase**: a credit-pack `Product` carries a quantity
and sells through the same `Order` path as anything else, producing the same
`OrderPaidV1`. That event records the purchase and grants access only to any
explicitly included course identified by the accepted consumer contract. The pack's
size, price, expiry window and refund rule are tenant configuration.

When the ledger is built, three things move together and none of them belongs here: the
balance aggregate, its decrement point at `LiveBooking` confirmation
([Phase 08b](phase-08b-scheduling.md)), and its refund rule. Naming them together is the
point — the failure mode is a balance that two modules both believe they own. Until that
ADR exists, a tenant that needs prepaid sessions sells them as a `Product` and tracks
consumption outside the platform.

### Payment provider adapter

- Provider abstraction behind `IPaymentProvider`, per the adapter pattern in
  [06-extension-model.md](../architecture/06-extension-model.md).
- Storefront webhook processing verifies the configured endpoint and signature,
  deduplicates within the verified provider scope and matches the provider object
  to a stored order. Resolve the tenant through the stored account and order under
  the storefront contract. Incoming tenant identifiers grant no authority.
- Payment status mapping from provider vocabulary into LearnStack's.
- Tenant-specific provider configuration; provider credentials read through
  `ISecretProvider`, never from tenant rows.

Storefront candidates include Stripe, iyzico, PayTR and a manual provider.
Start the storefront path with the manual provider for local order lifecycle
tests. The marketplace can qualify its selected provider independently.

### Marketplace payment capability

Before the first marketplace money writer, [Phase 09a's commercial and recovery
decisions](phase-09a-course-marketplace-pilot.md#decision-register) name the accepted
provider, seller eligibility, payment account and credential scope, and the owner for
each operation. Phase 09 supplies any provider capability shared with storefront
billing through an accepted application contract. Qualify the required charge or
authorization, status and refund capabilities, event verification, stable operation
identity and reconciliation after unknown or duplicate outcomes. An accepted handoff
may use a distinct adapter for marketplace-specific operations such as seller transfers.
The manual storefront adapter proves the local lifecycle. Live marketplace payments
need evidence against their selected provider and contract.

For marketplace callbacks, an authenticated merchant account can serve more than
one seller. Under M8, match the verified endpoint, account and environment plus
the stored provider operation to the authoritative order, seller and channel.
Reconcile the amount, currency and payee with the agreed purchase or settlement
terms before applying an effect. Browser return is an observation. Unknown or
mismatched provider facts produce no scoped business change and follow the
approved reconciliation path. Exercise this with both duplicate events and valid
events for a different order, seller or provider environment.

Phase 09a owns central marketplace order, refund, dispute, payable and payout state.
Institution storefronts retain their Phase 09 orders. The same purchase has one
authoritative order and a standalone session is fulfilled by the accepted scheduling
handoff rather than by a course grant. Exercise the enduring
references for reconciliation
through the payment boundary. Complete only the provider capabilities that the pilot
uses before checkout. Broader storefront, integration, analytics and search deliverables
have independent exits.

Qualify the provider handoff with controlled examples for each admitted seller
type. Trace the buyer total and currency, applicable fees and adjustments,
amount due to the seller, amount released and outstanding balance. Agree
rounding and allocation under M1/M8. In P09a-6, compare the buyer receipt,
seller statement and authorized support view with the same provider facts.
A teaching assignment alone grants no access to the institution's earnings.

Exercise a payment with a lost browser return, a late success after the slot
has gone, a failed seller transfer and a refund after payout. Verify the
provider's current result before any repeat effect. In each case identify
who is owed what, which next action is safe, the owner of any unresolved
amount and when to escalate. [Phase 09a](phase-09a-course-marketplace-pilot.md#financial-resolution)
owns the user-facing status and remedies. Reconcile these examples before the
first real purchase.

Under [ADR-0106 § Decision, item 7](../decisions/0106-subject-data-requests-authority-and-status.md#decision),
Phase 09 owns the first `IDataRequestHoldSource` implementation. If the earliest
aggregate that can carry a hold enters through Phase 09a, coordinate its hold reporting
with this phase before that writer. The accepted decision package specifies the
hold-reporting composition and data-access scope. A later storefront milestone cannot
defer the accepted first-hold trigger.

### Commerce use cases

- Free course enrollment.
- Paid course access.
- Package / credit-pack purchase.
- Subscription placeholder.
- Coupon / discount placeholder.
- Manual payment approval.
- The first `IDataRequestHoldSource` implementation
  ([ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md) § 7): the
  first aggregate here that can carry a hold (a payment dispute or a legal hold) reports
  it, so an erasure or a global closure of that person stops with `blocked_hold` until
  it clears. Phase 03 ships the port with the default `NoHoldSource`.

### Integrations

Register each available provider when its owning phase delivers it. The registry
consumes email from [Phase 08a](phase-08a-assessment-notifications.md), storage from
[Phase 04](phase-04-cms-media-pages.md) and the live classroom from
[Phase 08c](phase-08c-classroom.md). It shows tenant provider choices, credential
secret references, health and tenant enablement.

- Integration registry with per-tenant provider selection and health reporting.
- CRM provider placeholder.
- LTI / xAPI readiness — the export shape, not the certification.

### Search: engine, isolation, and index topology

Tenant search consumes the `ITenantSearch` port and **PostgreSQL full-text search**
default owned by [Phase 04](phase-04-cms-media-pages.md).
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) demand-gates Meilisearch
behind that port, with the trigger "search quality or scale exceeds PostgreSQL FTS".
Phase 09 delivers the adapter when this trigger fires. PostgreSQL FTS is adequate for
"find the row"; a public course-catalog search box is a different job. It has no typo
tolerance, no prefix or as-you-type matching, and no native faceting, and its Turkish
support is a Snowball stemmer rather than ICU-quality tokenisation of an agglutinative
language. Those are precisely the weaknesses
[ADR-0012](../decisions/0012-search-strategy.md) cites when it selects Meilisearch, and
a Turkish-serving tenant meets all four the first time a visitor mistypes a course
name.

The public marketplace discovery projection is a separate
[Phase 09a contract](phase-09a-course-marketplace-pilot.md). Its initial reads need
neither the tenant Meilisearch adapter nor privileged platform search.

Two things must be settled before the adapter lands. Both are corrections to the
existing design, and both are landed as a dated Amendment to
[ADR-0012](../decisions/0012-search-strategy.md) plus an update to
[20-search.md](../architecture/20-search.md).

#### The isolation problem

Every other data path in LearnStack carries four independent isolation layers
([ADR-0003](../decisions/0003-tenant-isolation-defense-in-depth.md)): request context,
EF query filter, PostgreSQL Row Level Security, and an architecture test. ADR-0012 as
written gives search **one** — a `tenant_id` filter composed in application code — and
hands the engine a master key with no tenant scope on it. One forgotten filter, or one
call path that reaches the SDK directly, and the isolation is gone with nothing behind
it. That is a single-layer surface inside a corpus that claims defense in depth
everywhere else.

Two observations sharpen this. First, the PostgreSQL FTS default that search runs on
until this phase is protected by RLS like every other table, because its projection
tables are ordinary tenant-owned tables. **The Meilisearch migration is the moment
search isolation gets weaker**, not stronger — so the adapter has to bring the missing
layer with it. Second, an engine that cannot enforce isolation itself is not
automatically disqualified; it just cannot be the only thing enforcing it.

The resolution — search gets four layers too, at different boundaries:

| Layer | Database path | Search path |
|---|---|---|
| Request context | `ITenantContext`, resolved per request | `ITenantSearch` resolves the tenant or throws; it never falls back to platform scope |
| Caller cannot bypass | EF global query filter | The helper composes the `tenant_id` filter and ANDs caller filters underneath it; callers pass criteria, never filter strings |
| **Engine-enforced** | PostgreSQL RLS | **Meilisearch tenant token** — a short-TTL token minted per request from the master key with the tenant's `searchRules` baked in. The engine refuses out-of-tenant documents even when the query layer is wrong |
| Mechanical | Architecture test | Architecture test banning direct SDK use outside the adapter namespace, plus a startup assertion that every registered index declares `tenant_id` filterable |

The engine-enforced layer is the one ADR-0012 is missing, and it is the one that turns
a code review into a guarantee. Concretely:

- The Meilisearch master key lives behind `ISecretProvider` and never leaves the search
  adapter. No request-handling code holds it.
- `ITenantSearch` mints a tenant token per request (or per short-lived cache window)
  scoped to the current tenant, and queries with that token.
- `IPlatformSearch` — the cross-tenant path for legal hold and abuse investigation —
  is the only caller allowed to use an unscoped key, it is a separate type, and every
  call writes a `platform-admin` audit entry per
  [18-audit-coverage.md](../standards/18-audit-coverage.md).
- Integration tests assert that a query issued with tenant A's token against a
  deliberately un-filtered request returns zero of tenant B's documents. The test that
  matters is the one where the application-layer filter is *removed on purpose*.

Residual risk, stated rather than hidden: both search layers live inside the same
process boundary, so a compromised application process defeats both. RLS has the same
property. The layers protect against the realistic failure — a bug, a new call path, a
forgotten filter — not against a compromised host, which is
[11-security.md](../standards/11-security.md)'s problem.

#### The index-explosion problem

ADR-0012 rejects index-per-tenant with clear arithmetic: 10,000 tenants × 4 locales ×
4 kinds is 160,000 indexes, and Meilisearch is not built for that cardinality. Then
[20-search.md § Tenant Content-Type Kinds](../architecture/20-search.md) reintroduces
exactly that explosion through a different door: a `TenantContentType` marked
`searchable: true` "materialises a search kind", producing an index per locale. Kinds
are tenant-declared, so the kind set is unbounded and grows with tenant count — the
rejected topology, arrived at by another route. It also collides: two tenants declaring
the same content-type key would share an index name while having different schemas.

The resolution — the index topology is closed and tenant-independent:

- **Built-in kinds are a closed, platform-owned set** (`course`, `content-entry`,
  `media`, `lesson-item`). One index per `(kind, locale)`. Adding a kind is a code
  change and a schema registration, never a tenant row.
- **Total index count is `|kinds| × |locales|`** — eight today with two locales — and
  it does not move when the ten-thousandth tenant signs up. That is the property the
  ADR wanted and the reason it rejected index-per-tenant.
- **Tenant-declared searchable content types do not get their own index.** They are
  documents in the shared `content-entry` index, discriminated by the
  `content_type_key` field the schema already carries, and always underneath the
  mandatory `tenant_id` filter. Two tenants using the same key never collide, because
  no query ever crosses the tenant filter.
- **Tenant-declared facets resolve through a flattened, generic facet map** —
  `facet_string.*`, `facet_number.*`, `facet_date.*` — rather than per-type fields. An
  English tenant's `level` facet and a yoga tenant's `difficulty` facet are the same
  index attribute with different values, which is precisely
  [ADR-0018](../decisions/0018-tenant-driven-customization-model.md)'s claim expressed
  in an index.
- **Facet declarations are capped per tenant**, enforced at `TenantContentType`
  registration. Filterable attributes are a shared, finite resource on a shared index;
  an uncapped declaration is one tenant degrading everyone's search.
- Locale stays an index split, unchanged. ADR-0012's reasoning there is sound: ICU
  tokenisation, stop words and stemming are genuinely per-language, the locale list is
  small and platform-controlled, and it does not grow with tenants.

#### Search work in this phase

- When the trigger fires, Meilisearch adapter behind `ITenantSearch` / `IPlatformSearch`, with tenant-token
  minting and the master key behind `ISecretProvider`.
- Reindex from the existing projection tables into the Meilisearch topology, with the
  alias-swap cutover from [20-search.md](../architecture/20-search.md) § Reindex.
- Search query telemetry feeding the analytics module.
- Platform-admin cross-tenant search via `IPlatformSearch`, audited on activation.
- Drift dashboards and the nightly reconciliation surface for the activated index.
- The dated ADR-0012 Amendment and the 20-search.md correction described above.

The outbox-driven indexing pipeline is engine-independent and does not change: the same
integration events that maintained the FTS projection tables feed the Meilisearch
indexer. That is what makes this a swap rather than a rewrite, and it is the payoff for
having shipped the port five phases before the engine.

### Live classroom usage analytics

The counters emitted in [Phase 08c](phase-08c-classroom.md) become reports here.
Provider-agnostic metrics:

- Session created, room opened.
- Participant joined, participant left, connection duration.
- Screen share started / stopped.
- Recording started / stopped, recorded minutes.
- Attendance status.
- Downstream bytes and concurrent-participant peak.
- Provider error.

These serve two consumers at once: learning analytics, and the provider cost monitoring
that feeds [Phase 08c](phase-08c-classroom.md)'s LiveKit Cloud-versus-self-hosted
decision rule. That rule reads its inputs from the reports built here — without them it
has no way to fire.

### Analytics

Before the first analytics ingestion writer, decide how it enforces the applicable
[restriction and objection rules](../architecture/23-data-protection.md#right-to-restriction-of-processing)
under [ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md#context).
Phase 09a can qualify [pilot measurement](phase-09a-course-marketplace-pilot.md#live-pilot-evidence)
from the minimum admitted source facts. Reconcile a controlled example from
discovery through settlement with a duplicate event, an expired hold, a
reschedule, a refund and a genuine second purchase. Show how each changes
the pilot counts and contribution before enabling capture. Full reporting
remains a Phase 09 deliverable.

Event groups:

- Learning events.
- Content events.
- Commerce events.
- Admin events.
- Live classroom events.
- System events.

Read models:

- Course completion report.
- Enrollment report.
- Funnel report.
- Active learners.
- Content performance.
- Live session attendance report.
- Classroom usage and cost report.

Analytics read models are projections per
[ADR-0010](../decisions/0010-cross-module-communication.md) — they are built from
integration events, not from cross-module queries into other modules' tables. Every
event carries a version suffix from the first one; an unversioned analytics event is a
schema that can never change.

## Deliverables

- `LearnStack.Modules.Billing`, `LearnStack.Modules.Analytics` and
  `LearnStack.Modules.Integrations` scaffolded — each with
  `{Domain, Application, Application.Contracts, Infrastructure}`, its `IModule`
  registration, its `docs/modules/<module>/audit.md`, and its permission-catalogue rows.
- Billing domain primitives and the `OrderPaidV1` producer path.
- Payment adapter infrastructure with the manual storefront provider working end to end,
  and the [marketplace payment handoff](#marketplace-payment-capability) for the pilot.
- Credit-pack purchase path, with the absence of an in-platform consumption ledger
  explicit and the separate ADR/release boundary recorded.
- Integration registry with per-tenant provider configuration and health.
- Once the Meilisearch trigger fires, the adapter behind `ITenantSearch` with
  engine-enforced tenant tokens and the closed index topology, the audited Meilisearch
  implementation of `IPlatformSearch`, and reindex and nightly reconciliation with
  drift dashboards.
- Dated ADR-0012 Amendment and 20-search.md correction covering isolation layers and
  index topology.
- Analytics event ingestion, the read models listed above, and the classroom usage and
  cost report.

## Completion Criteria

- Product, plan, and price can be created for a tenant.
- The manual payment provider drives an order to paid through the adapter. An order
  with valid course attribution produces a `CourseAccess` via the paid event. An
  order without an included course produces no course grant.
- A credit-pack `Product` can be bought through the `Order` path. This phase does not
  expose, decrement or refund a remaining-session balance; consumption stays outside
  the platform until the separate ledger ADR and release described in Scope.
- Webhook idempotency is tested: the same provider event delivered twice produces one
  order state change.
- When the Meilisearch trigger fires:
  - `ITenantSearch` uses per-request tenant tokens. An integration test removes the
    application-layer tenant filter and verifies the engine still returns zero foreign
    documents.
  - Index count equals `|kinds| × |locales|` and stays fixed when adding a tenant
    with three searchable content types.
  - `IPlatformSearch` writes a `platform-admin` audit entry per call.
  - Reindex completes with an alias swap and no search downtime.
- While the trigger is pending, the PostgreSQL search isolation proof remains green and
  the ADR-0012 decision and trigger disposition are recorded.
- Learning, commerce, and classroom events can be reported, and the classroom cost
  report produces the inputs [Phase 08c](phase-08c-classroom.md)'s provider decision
  rule needs.

## Risks

- **Designing too closely around the first payment provider.** Provider vocabulary leaks
  into the domain most easily through status enums and webhook payload shapes. The
  manual provider shipping first is the mitigation: a domain that models manual payment
  cleanly is a domain nobody shaped around Stripe.
- **Merging billing and enrollment into the same model.** The bridge is one integration
  event in one direction. If Phase 09 code reads `CourseAccess` or Phase 07 code reads
  `Order`, the boundary is gone.
- **A premature or duplicate credit ledger.** A `remaining_sessions` counter in
  Billing, Enrollment or Scheduling would invent a consumption capability this
  roadmap does not deliver. The separate ledger ADR must select one authoritative
  balance aggregate and its booking/refund contract before those writers exist.
- **Migrating search without the engine-enforced layer.** The tempting version of this
  phase ships the Meilisearch adapter with the existing application-side filter and
  leaves tenant tokens for later. That version makes tenant isolation strictly weaker
  than it was on PostgreSQL FTS, which is a regression disguised as a feature.
- **Index topology settled by accident.** If the adapter is written before the
  ADR-0012 Amendment lands, whatever the first indexer does becomes the topology, and
  the tenant-declared-kind explosion arrives by default.
- **Designing analytics only for the current dashboard.** Read models built backwards
  from a specific chart cannot answer the next question. Model the events; derive the
  charts.
- **Growing event schemas without versioning.** Cheap now, and unfixable once a
  consumer exists in another process.
- **Ignoring classroom usage costs.** The cost counters exist from Phase 08c
  specifically so this phase can report on them; if the reports slip, the self-hosting
  decision in Phase 08c never gets its inputs and defaults to whatever was configured
  first.

## Phase Exit Decision

Phase 09 closes when storefront sales and applicable course grants work end to end,
the purchase path preserves its credit-pack boundary, and integrations and analytics
meet their completion criteria. Search closes under the trigger-dependent conditions
above. [Phase 09a](phase-09a-course-marketplace-pilot.md) consumes the payment handoff.
[Phase 10](phase-10-english-learning-mvp.md) consumes storefront commerce when the
showcase selects that flow.

If the Meilisearch trigger has **not** fired by the end of this
phase — search quality on
PostgreSQL FTS is adequate for every live tenant — then the correct exit is to ship the
ADR-0012 Amendment and the topology decision, leave the adapter unwritten, and record
the trigger as still pending in
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md)'s table. A demand-gated
building block whose demand has not arrived is not an incomplete phase. Writing the
adapter anyway, before a tenant needs it, is the failure this roadmap is structured to
avoid.
