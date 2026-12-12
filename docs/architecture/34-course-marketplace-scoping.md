# Course Marketplace — Proposed Scope and Delivery Contracts

**Status: proposal, not an accepted architecture or delivery commitment.**
This companion to [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
holds the detailed scope analysis. The ADR owns the proposed direction and acceptance
checklist. Existing Accepted decisions remain binding. No marketplace module, phase,
table, endpoint, feature key, payment provider or deployment adapter is implemented or
approved here.

**Review date:** 2026-12-12. The revised direction prioritizes a LearnStack marketplace
for independent instructors and institutions and keeps branded institution sites as
an independent channel. ADR-0049 records the historical endorsements and the current
proposal. Initial geography, seller-type eligibility and the detailed contracts are
decided through Phase 09a.

## Proposed delivery ownership

**Proposed owner.** A product-side `Marketplace` module inside the
existing modular monolith, with catalog/operations and commerce responsibilities.
The proposed [Phase 09a](../roadmap/phase-09a-course-marketplace-pilot.md) records the
pilot packets and gates; it is not an Accepted delivery commitment.
Phase 09 keeps institution-storefront billing, Phase 09b keeps Hub
software billing, and Phase 12 keeps the Hub customization-bundle market.

| Owner | Boundary and dependencies |
|---|---|
| Education | Tenant-owned authoring, lessons and versions; versions belong to [Phase 05](../roadmap/phase-05-education-learning-content.md). No marketplace prices, inventory or payout state |
| Proposed Marketplace | Approved public profiles/listings, verification and moderation of individual and institutional sellers, offers, marketplace orders, commission, payables, refunds, payouts and reconciliation. Security and commerce decisions govern global table classes and ownership |
| Billing | [Phase 09](../roadmap/phase-09-billing-integrations-analytics.md) institution orders and payment capabilities. Where approved, Marketplace consumes a narrow payment application contract and remains the sole owner of its order |
| Enrollment | [Phase 07](../roadmap/phase-07-enrollment-learner-portal.md) owns course access, enrollment and cohorts when an offer includes them. Any future cohort reservation authority requires an explicit contract |
| Scheduling | [Phase 08b](../roadmap/phase-08b-scheduling.md) owns instructor availability, overlap checks, temporary holds, reservations, cancellations and rescheduling. The same authority decides competing reservations across applicable channels and listings |
| Classroom | [Phase 08c](../roadmap/phase-08c-classroom.md) owns room admission, participant and attendance evidence, and bounded recording/consent policy. Standalone admission consumes the approved booking and participant contract |
| Identity / Audit | [Phase 03](../roadmap/phase-03-identity-admin.md) identity and authorization inputs; separate staff-access and data-protection decisions before their marketplace consumers |
| Hub | Software subscriptions and permitted tenant metadata under [ADR-0019](../decisions/0019-learnstack-hub.md); crossings remain bounded by [ADR-0034](../decisions/0034-hub-contract-surface-invariant.md). No learner commerce or source content |

Phase 09a owns the [packet gates and handoffs](../roadmap/phase-09a-course-marketplace-pilot.md#inputs-and-timing).
For a standalone lesson the paid path depends on identity, booking notifications,
reservation, Classroom delivery and an accepted payment capability. Course version
and enrollment dependencies apply when an offer includes versioned course access or
cohort participation. This distinction matters before approving a route that mints
live admission from a purchase.

Live sales also require the applicable production-readiness controls and exit proofs
in [Phase 11](../roadmap/phase-11-production-hardening.md), including recovery,
security and operational readiness. The approved sequencing must either satisfy that
gate or explicitly bring the required controls into the pilot's earlier delivery plan.
Do not assume foundation wiring is a production release, or require every demand-gated
adapter regardless of its trigger.

The proposed exit is a completed paid lesson, recoverable payment/refund/payout
handling, approved operational/privacy boundaries and a recorded pilot stop/go
decision. Broad rollout requires positive evidence. The proposed module belongs in
the existing product deployment and [ADR-0009](../decisions/0009-frontend-single-app-first.md)
governs frontend ownership.

## First sale and delivery

A course version identifies educational content. An offer identifies the delivery
promise. The first pilot selects one paid unit.

| Candidate | What the learner buys | Required delivery contract |
|---|---|---|
| Content access | Access to the identified version | Phase 07 course grant and protected content/media evaluation |
| Dated cohort place | Enrollment in a named cohort, schedule and any associated content | Phase 07 enrollment and an approved cohort-seat authority with Phase 08b scheduling; distinct from a standalone booking |
| Standalone one-to-one session reservation | One online lesson with a known instructor, duration and time | Proposed pilot unit. Phase 08b capacity, bounded hold/expiry, confirmation, cancellation and rescheduling; Phase 08c scoped admission and attendance |
| Consumable session pack | A balance redeemable against future sessions | Separate ledger ADR and named release for consumption/refund/expiry accounting |

Before checkout, fix the listing revision, instructor, teaching language, duration,
time zone, applicable branch and purchase-time seller, price, channel and cancellation
terms. Validate the current offer and capacity when creating a hold. An approved
policy defines how a pending order releases a hold and how late payment after an
expiry, competing reservation, consent withdrawal or seller suspension is compensated
or reviewed. At confirmation apply the current eligibility and disposition contract
to the held offer and keep the purchase-time commercial terms for support and refund.

Scheduling supplies **one authority for competing claims on an instructor's time**.
Multiple listings or channels offering the same instructor must contend for that
authority. If an instructor teaches personally and on behalf of an institution,
the accepted scope must prevent overlap without exposing the other seller's roster
or event details. Where identity or calendar ownership cannot honestly support that
proof, restrict the affected pilot listings explicitly. A new cross-tenant reader
or writer, if required, needs its own class, authority, purpose and audit decision.

Keep purchase, reservation, admission, attendance, payout and refund independently
traceable. A confirmed reservation and the approved participant authority govern
standalone room entry. Payment success can precede failed delivery. Cancellation,
rescheduling, expiry and refund invalidate only the applicable booking or grant
according to its state and the accepted buyer contract. For offers that include
version or cohort grants, define product-specific attribution before Phase 07's
first applicable billing consumer and coordinate matching P09 and P09a producers.
Independent course grants survive revocation of a different purchase justification.
Classroom owns the [admission and attendance evidence](../roadmap/phase-08c-classroom.md#standalone-session-delivery-readiness),
including live revocation and unresolved delivery. Marketplace owns the resulting
buyer and seller status and the financial decision under M8.

## Publication, discovery and access

Content publication, listing discoverability and caller access are separate questions.
Free enrollment, anonymous previews and restricted content are also separate; price
zero is not an access policy. Public APIs, renderers, caches and protected media enforce
the same policy. Failure of a protected-access evaluator denies access.

The maintainer approved [ADR-0050](../decisions/0050-publication-and-course-content-access.md)
and the P02d-2 package on 2026-10-02. Its
[dated G3 supersession](../roadmap/phase-02d-delivery-log.md#g3-supersession-2026-10-02)
replaces ADR-0048's public-only implication while preserving the original answer and
delivery history. Explicit persisted policy, restricted legacy backfill and fail-closed
anonymous reads are decided. P02d-2 delivers the policy, migration and writers;
P02d-4 delivers anonymous-read enforcement. Phase 07 supplies grants; Phase 05
owns preview/policy evolution.

The public-only alternative was considered and not selected for the first protected
writers. No prices, channel IDs, orders or federation identifiers are needed in
P02d-2. Its access contract is independent of marketplace commerce. The maintainer
subsequently resumed implementation: P02d-2 writers and seed are delivered.
Marketplace commerce remains independent and Proposed.

## Public catalog and search

The candidate catalog is a dedicated projection containing **only approved public
fields** and stable seller, offer and source/revision identifiers. An instructor's
published name, biography, image and teaching attributes require explicit publication
permission. Treat contact, identity-verification, financial and private teaching data
as separately protected sources. Moderation permissions are scoped to their purpose.

[ADR-0010](../decisions/0010-cross-module-communication.md)'s fourth mechanism,
read-model projection, owns the read path. Source application contracts and durable
outbox events supply approved changes. Consent/export, revision ordering, replay,
withdrawal, deletion and suspension propagation require a producer contract before its
first writer. A new broker is not a P02d-2 prerequisite; ADR-0035 still gates transport
adapters. Checkout revalidates authoritative eligibility and offer terms despite stale
search results.

[ADR-0012](../decisions/0012-search-strategy.md) and
[Search architecture](20-search.md) distinguish tenant search from privileged platform
search. `ITenantSearch` retains its tenant boundary. `IPlatformSearch` is an audited
administrative capability, not the public catalog port. Public search needs a separate
accepted contract over the minimized projection; it does not reuse a master key,
drop tenant filters or borrow a platform-admin connection. Phase 09's tenant-search
isolation work stays intact. Register the public index/query/writer boundary before
P09a's first search consumer; this proposal does not amend ADR-0012.

Start with bounded filters over approved categories, instructor/teaching language,
price, duration and bookable times as the public contract allows. Any availability
summary reveals the available slot while protecting private calendar facts.
Marketplace facets own their localized meanings. Explicit mappings from institution
taxonomy values preserve source taxonomies and access rules.

`learnstack.com` is the maintainer's illustrative address, not an allocated domain,
configured platform host or replacement for `learnstack.app`, `learnstack.dev` or local
hosts. An institution profile path identifies a public resource, not authority to
switch tenant. Full institution-site rendering under that path, if requested, needs a
separate [ADR-0036](../decisions/0036-tenant-resolution-trusted-inputs.md) decision.

For genuinely tenantless platform-host requests, context remains **unresolved**.
Gate 1 in `TenantContextBehavior` requires `[AllowsUnresolvedTenantContext]`;
`[PublicSurface]` governs the separate, resolved `HostOnly` gate. The gates are nested,
not two annotations automatically applied together. Select platform-host, tenant-host
or both in the accepted request matrix and explicitly extend the closed unresolved
allow-list. Neither marker grants database access.

Select projection table class, least-privilege reader/writer roles and audit
classification before its first migration. Do not announce `TenantId.PlatformSentinel`
as a request tenant or fabricate tenant-scoped audit for an unresolved reader
([ADR-0044](../decisions/0044-audit-write-path.md)). Existing host-mapping and killswitch
tables are bounded precedents, not blanket permission for global data. The projection
writer's approved-field boundary matters as much as its read policy.

## Participation and genericity

Commerce ledgers, capacity state and external payments are platform code under
[ADR-0018](../decisions/0018-tenant-driven-customization-model.md), not tenant-authored
customization. Public descriptions and tenant presentation can remain data.

Separate software-plan availability, seller eligibility, listing consent, moderation
and operational suspension. Both an individual and an institution can apply subject
to the commercial and identity gates. A seller owns the agreement for an offer.
The actual instructor owns their authenticated participation and teaching assignment.
An authorized publisher can act for an institution only within the approved scope.
Plan availability, fees and commission require explicit commercial decisions for
each seller and channel.

The owning P09a decision uses [ADR-0021](../decisions/0021-feature-based-entitlement.md)
and [ADR-0045](../decisions/0045-entitlement-and-feature-flag-socket.md) for any feature,
limit and killswitch contract. Follow `add-feature-key` for accepted registry additions
before their consumers. Do not invent a key or implement entitlement bypasses now.
Seller withdrawal, security suspension, licence expiry and disconnection have distinct
effects on new sales, existing access and outstanding money. M9 specifies who may
stop sales and reopen them, the disposition of pending holds and in-flight payments,
and how confirmed delivery, refunds and outstanding money are reconciled during a stop.

## Marketplace operations and support

LearnStack handles seller/listing admission, marketplace checkout support, and
payment, refund and dispute coordination. Sellers handle teaching and delivery.
Institutions also handle their direct site customers. Define escalation, cancellation
authority, buyer notification, response targets and loss responsibility by channel.

The P09a staff-access decision names the backoffice owner, human staff population,
realm/token audience, permissions, resource scope and audit responsibility. Existing
rules separate `learnstack-hub` operators from `learnstack` tenant-facing endpoints
([ADR-0004](../decisions/0004-authentication-strategy.md),
[Security](../standards/11-security.md)). Existing internal-API crossings are bounded;
marketplace moderation is not automatically one of them. A changed realm admission or
new Hub crossing needs its own accepted decision; no third realm or service is assumed.

Default review access covers approved public listing fields. Private lesson inspection,
buyer order access and learner data require separate least-privilege permissions,
purpose/reason, resource and time scope, PII controls and an auditable exceptional
access contract. A tenant administrator cannot gain cross-tenant moderation by opt-in.
A listing approval is not a grant to inspect private education or all students.

Trust/safety rules cover seller verification, misleading or unlawful listings,
suspension/appeal, instructor publication rights and buyer complaints. Specify
attribution, ranking and promotions, channel pricing and who may contact the learner.
A marketplace purchase does not transfer the institution's entire customer relationship
to LearnStack.

## Privacy, residency and media

[Data Protection](23-data-protection.md#processor-agreements) describes the institution
service's tenant-controller / LearnStack-processor arrangement. **Inference requiring
legal assessment:** central buyer accounts, order history, fraud assessment and platform
support can have different purposes and responsibilities. Do not extend that blanket
arrangement merely because a course remains tenant-owned. The EDPB evaluates roles per
processing activity and actual purpose/means, not just entity or contract labels
([final Guidelines 07/2020](https://www.edpb.europa.eu/system/files/documents/2023-10/EDPB_guidelines_202007_controllerprocessor_final_en.pdf)).

Before P09a's first seller application, marketplace identity, order, support or analytics PII
writer, approve a purpose matrix covering data categories, authority, legal roles,
consent or other legal basis, platform and seller recipients, access, export, erasure,
retention and payment-record exceptions, subprocessors and incident responsibility.
Update Architecture 23 and
[Phase 03's DSAR boundary](../roadmap/phase-03-identity-admin.md) together.

For central-only buyer, seller or support records, decide how the person exercises
rights without a tenant Membership. The [Phase 11 handoff](../roadmap/phase-11-production-hardening.md#marketplace-data-rights-readiness)
binds the verified rights path to the first affected writer. Register applicable
participants and locators on the data-owning side. Agree how new buyer or seller
writes are ordered against account closure, and how valid late payment facts can
resolve an existing liability without reopening the account or restoring access.

Resolve what happens to central purchases when a tenant membership is erased, what
an institution's export may include, and how a global account closure treats retained
financial records. Institution marketing permission does not automatically authorize
platform marketing. Ownership, legal controllership and database table class are
different decisions; none supplies another by inference.

One regional installation limits source topology; it does not prove no international
transfer. Assess buyer, seller, support access, payment/identity/storage subprocessors,
disaster recovery and media distribution against the actual permitted regions and
rights. Use the current [KVKK transfer framework](https://www.kvkk.gov.tr/Icerik/2053/Yurtdisina-Aktarim)
where applicable. Media export, previews, instructor images, withdrawal and existing
buyer continuity need explicit rights even without external-source federation.

## Installation and identity scope

The proposed launch boundary is one identified LearnStack-operated SaaS installation,
one region, one market and currency, and the approved individual and institution
seller types. Geography and individual eligibility remain open.
[Residency architecture](23-data-protection.md#data-residency) permits separate regional
SaaS instances; `SaaS` alone therefore identifies neither one database nor one issuer.
International buyers are a commercial/transfer decision, not an instruction to federate
seller installations.

| Mode / topology | Proposed source participation |
|---|---|
| Selected regional `SaaS` installation | Initial candidate scope |
| Another `SaaS` installation, even LearnStack-operated | Excluded initially; cross-installation contract required |
| `Dedicated` | Excluded initially; separate database and possibly issuer |
| `SelfHostedOnline`, public learning surface | Future remote fulfillment, licensed replica or referral only after a delivery/trust decision |
| `SelfHostedOnline`, private/VPN-only | Buyers cannot rely on direct local delivery; needs a different accepted arrangement |
| `SelfHostedAirGapped` | Independent local institution use; no live central synchronization, checkout or grant-delivery dependency |

These are topologies within existing enum values, not new deployment modes or
module-level branches. Prepared seams are not supported releases; see
[Deployment Models](25-deployment-models.md#supported-today-versus-prepared-seam).

Within one installation, use the existing [global User / tenant Membership model](13-identity-and-auth.md#multi-tenant-identity-model).
Separate marketplace account use, seller admission and any tenant-scoped operating
authority. Before the first seller writer decide where individual offers and
availability live, who may publish and attach an instructor, and how an individual
who also teaches for an institution is represented. An organization membership
authorizes only the granted organization operations. A buyer view projects its
user's own orders, bookings and applicable grants. The tenant-native authorization
path in [ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md) has a
host ceiling. M4 admits the marketplace host, browser session and operations
explicitly, and keeps institution sessions origin-scoped.

External identity needs verified issuer/subject binding, not email equality. A customer
issuer cannot mint central privileges. Before any external source, decide authenticated
installation registration, source/tenant mapping, version identity, offer validation,
delivery acknowledgements, reconciliation and support. A restored clone, stale
credential or customer-signed event is not evidence of central payment or active
source authority.
At migration cutover recognize one active source and invalidate the former authority.

Compare remote fulfillment, referral and immutable licensed delivery replicas before
admitting an external source. Referral alone does not meet central-checkout goals.
Replicas need source/export permission, immutable version mapping, media rights,
residency, withdrawal and continued service to existing buyers. No connector or replica
is selected or needed for P02d-2.

## Financial and commercial contract

The approved P09a scope must identify the contractual education seller, invoice issuer,
payment collector and provider/card-network merchant of record. Those roles can differ;
resolve them for the commercial arrangement before configuring the payment flow.
Stripe's [merchant-of-record guidance](https://docs.stripe.com/connect/merchant-of-record)
illustrates how provider settings and buyer-facing terms must reflect the selected role.

The product preference is that the admitted individual or institution provides the
teaching and LearnStack operates the marketplace. M1 decides the actual legal and
provider roles, fees and corridor for each seller type.

Record platform/seller/buyer countries, currency, KYC and eligibility for each seller
type, tax/invoicing and applicable payment-intermediation or funds-handling
requirements. Provider and legal validation precede commerce implementation.
Turkey and international sales remain product targets. Validate candidate corridors
separately.

- Turkish individual or institutional sellers with international buyers require
  checking accepted payments, refunds, currencies and buyer obligations.
- Sellers in multiple countries also require checking onboarding, each payout
  corridor, settlement or currency restrictions and provider loss allocation.

Check provider [business-country availability](https://stripe.com/global),
[cross-border payouts](https://docs.stripe.com/connect/connect-cross-border-payouts)
and [seller types](https://docs.iyzico.com/urunler/pazaryeri/pazaryeri-entegrasyonu/alt-uye-olusturma)
as separate capabilities. The documented options inform M1 provider validation.

Determine commission/fees, attribution, cancellation/refund policy, payout timing,
reserves or other accepted loss allocation, reconciliation and support duties from the
purchase-time arrangement. Provider refund/dispute/negative-balance responsibilities
vary by [charge model](https://docs.stripe.com/connect/integration-recommendations).
For applicable Turkish transactions, assess the intermediary's information, complaint
and record duties against the
[Ministry's distance-contract guidance](https://tuketici.ticaret.gov.tr/yayinlar/tuketici-bilgi-rehberi/mesafeli-sozlesmeler-hakkinda-bilgilendirme);
a referral pilot is not assumed to remove all intermediary responsibilities.

The pilot uses one seller and one lesson per checkout. It still requires central
payment, commission, seller liability and payout. Payment collection,
delivery confirmation and money release are separate transitions. iyzico's
[approval API](https://docs.iyzico.com/urunler/pazaryeri/pazaryeri-entegrasyonu/onay)
is one concrete example. The eventual provider contract chooses their ordering and
recovery; it must not promise an atomic transaction spanning provider and database.
The [Phase 09 handoff](../roadmap/phase-09-billing-integrations-analytics.md#marketplace-payment-capability)
defines verified provider-to-order binding for the selected arrangement. The
applied financial effect needs the agreed operation identity, reconciled terms
and the correct seller even when the provider account is shared.

Decide the durable reconciliation and recovery owner before its first producer,
job definition or operator action. Tenant-scoped source events and jobs inherit
the actual source scope. Before a mechanism operates on central commerce, give it
an accepted authority, durable store, audit, replay and retention contract, or
qualify a bounded operator recovery path for the pilot. The inherited outbox and
job contracts under [ADR-0057](../decisions/0057-transactional-event-production-and-completion.md)
and [ADR-0047](../decisions/0047-transactional-background-job-runtime.md) require
an admitted scope for business work. A projection or purchaser account supplies
no tenant context. Assign a separate decision to any proposed tenantless work.

## Pilot evidence

Before live sales record the participant segment, participating sellers, lesson and
capacity contract, offer and commission terms, provider and legal eligibility,
protected delivery, support/refund readiness, applicable Phase 11 launch controls
and financial recovery proofs. Manual matching or referral can separately test
whether learners find offered times useful.

Record measurement owners, sample, window, denominators and numeric stop/go
thresholds before launch. Measure discovery sessions with a genuinely bookable slot,
first paid bookings and delivered lessons, subsequent paid bookings after the first
attended lesson, cancellations/refunds/disputes and support effort. Track marketplace
commission after direct fees, refunds and losses borne by LearnStack, acquisition,
support and classroom delivery costs. Where the sample supports it, distinguish
individual from institution supply and marketplace-acquired from direct traffic.
The gate requires positive evidence before increasing scope. A failed provider
corridor, poor delivery or weak contribution produces a stop or explicit re-scope.

## One-way-door assessment

[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) and
[Decision Timing](../roadmap/README.md#decision-timing) apply to the next consumer:

| Boundary | Required before the first affected code |
|---|---|
| Protected publication | ADR-0050 and dated G3 supersession Accepted 2026-10-02; P02d-2 policy, migration, writers and seed delivered; P02d-4 anonymous-read enforcement delivered |
| Source identity and organization scope | Keep P02d-1 tenant ownership and parent-derived scope for institution content. Decide individual seller source ownership, publisher authority and instructor relationship before the first affected write |
| Global catalog / commerce | Accept table classes, roles, host/context, audit and export rules before P09a migration or reader/producer; no broader Education filters |
| Source publication/export | Consent, revisions, withdrawal and durable delivery before the first listing producer; P02d-2 promises tenant-local publication only |
| Live capacity and fulfillment | Same-instructor cross-channel conflicts, capacity authority, holds/confirmation, cancellation and payment/delivery-failure recovery before the first affected booking or offer writer |
| Purchase-attributed access | Exact reservation and scoped room admission before standalone fulfillment or admission. Qualify grant attribution before the first marketplace course or cohort grant and reconcile with any earlier Phase 07/09 storefront decision |
| Financial/PII writers | Country/provider/role feasibility, purpose-based privacy and recoverable accounting contracts before central commerce |
| Asynchronous marketplace work | Accepted source-scoped event or job authority, or a separately approved central recovery owner, before its first producer or executor |
| External source | Accepted identity, trust, delivery and lifecycle contract before any other installation participates; excluded from initial P09a |

Later projection backfill can use tenant-scoped source contracts. Marketplace design
does not require rewriting every Education migration, but its own irreversible choices
cannot wait until after its producers/readers exist. These absent product capabilities
are not demand-gated adapters with imaginary defaults.

## Proposed proof obligations

These are **future behavioral obligations, not registered or passing tests**. P09a's
decision packet assigns implementations and tests before each consumer; applicable
existing isolation, module and audit tests continue to run.

- Listing/publication cannot expose restricted lesson bodies or protected media.
  Field minimization and writer permissions keep private data out of the projection.
- Participation/withdrawal cannot transfer content ownership. Public catalog admission
  obeys its host/context matrix and read-only policy; no invented tenant or privileged
  source query. Tenant and administrative search boundaries remain intact.
- The confirmed participant can join its exact room. A different buyer, an expired
  hold, cancellation or an unrelated order fails admission. Future course grants
  preserve the learner/version and independent purchase justifications.
- Applicable sales channels and listings compete for the same instructor time, with
  at most one confirmation and no cross-seller exposure. Expired holds, instructor
  cancellation and payment-without-delivery resolve under the buyer contract.
- Checkout rejects stale/ineligible offers and sellers. Duplicate payment/delivery
  events cannot duplicate grants, payable movements, reservations or provider payouts.
- Valid callbacks for a different provider account, environment, room or order
  cannot change the current purchase or delivery record. For missing or ambiguous
  provider facts, verify the stored reference and follow approved recovery before
  publishing a final delivery or financial outcome.
- A crash after provider completion but before local persistence, or a lost response,
  leaves a recoverable unknown outcome. Retry uses the provider's idempotency/status
  contract; it cannot blindly charge or transfer again.
- Refund before a delayed payment event does not resurrect access or release money.
  Reordered events converge according to authoritative state; Stripe explicitly
  [does not guarantee event order](https://docs.stripe.com/webhooks#event-ordering).
- Paid-but-failed enrollment/reservation is reconciled, compensated or escalated under
  the chosen contract. Provider success alone cannot mark fulfillment complete.
- Failed refund/transfer, post-payout refund, insufficient balance and partial
  settlement produce reconciled liabilities and bounded retries/escalation; money
  movements cannot disappear into a generic success flag.
- Reconciliation compares provider and local order/delivery/payable/transfer facts;
  auditable repair cannot create double access, charge, refund or payout.
- Staff approval, suspension and exceptional private inspection enforce permission,
  purpose/resource scope and audit; tenant admins gain no platform authority.
- Privacy proofs cover individual seller and institution data, membership erasure
  versus central retained orders, tenant export minimization and independently scoped
  platform and seller permissions.
- Before external participation, prove issuer/source binding, delivery recovery and
  rejection of restored clones or stale authority in addition to all initial proofs.
