# ADR-0049: Marketplace-First Live Education and Institution Sites

## Status

Proposed — 2026-09-15. Product direction for maintainer review; updated 2026-10-01
after two external reviews and verification against the Accepted corpus and code.
This draft accepts no gate, authorizes no implementation and supersedes no ADR.

**Direction endorsement — 2026-10-02.** The maintainer endorsed the earlier
institution-first proposal and authorized P02d-2 preparation. That proposal added
an optional marketplace with a dated-cohort pilot, one SaaS installation and region,
single-seller checkout and eligible institutional plans. The endorsement released
the P02d-2 planning hold. The resulting access decisions have their own Accepted records.

**Product direction revision — 2026-12-12.** The maintainer prioritizes the
LearnStack marketplace for independent instructors and institutions alongside
independent branded institution sites. The revised pilot proposal starts with one
scheduled one-to-one live lesson. Its design and commercial gates remain open.

**Date:** 2026-09-15
**Deciders:** Cemil (repository maintainer; approval pending)

## Decision Drivers

- The learner's primary journey is to find an available instructor, buy a lesson,
  attend and book again through LearnStack. Both independent instructors and
  institutions can supply the same lesson format, subject to seller admission.
- Institutions can keep their own sites, customers and direct sales. Both channels
  need consistent capacity and delivery when they offer the same instructor time.
- Turkey and international sales are product targets. The first market, platform
  country, currency, payment corridor and eligibility of each seller type are open.
- There is no committed Self-Hosted customer. A hypothetical deployment must not
  create a launch dependency.
- A standalone session reservation, a dated cohort place, content access and a
  consumable lesson balance create different delivery and refund obligations.
- [P02d-1](../roadmap/phase-02d-delivery-log.md#merge-and-closeout-2026-09-14)
  shipped tenant-owned courses and lessons with isolation. Their first application
  writers and seed are delivered in P02d-2;
  [ADR-0050](0050-publication-and-course-content-access.md)
  separates publication/access under the accepted P02d-2 package, not commerce.
- Shared discovery must not expose private lessons, learners, finances or operations
  across institutions. Marketplace economics and operational readiness are unproven.

## Considered Options

1. **Marketplace first with independent branded sites** (recommended). A shared
   learner-facing marketplace sells live teaching from admitted individuals and
   institutions. Sites serve institutions' own audiences and teaching operations.
2. **Institution sites first with a dated-cohort marketplace.** This fits contracted
   partners already selling group programs. It postpones validation of independent
   sellers and the one-to-one repeat booking loop.
3. **Discovery and referral only.** A limited research option for demand and
   availability. Platform checkout, refunds and seller payouts still need a separate pilot.
4. **Marketplace only.** This removes the institution's branded sales channel and its
   independent customer relationship.
5. **Independently editable platform-owned course copies** (rejected). Creates
   competing authoring, access and progress authorities. An immutable licensed delivery
   replica is a different, unselected distribution topology.
6. **Put course commerce in Hub / Phase 12** (rejected under current decisions).
   Conflicts with [ADR-0034](0034-hub-contract-surface-invariant.md)'s content boundary;
   Hub's customization-bundle market is a different product. Changing that boundary
   would require a separate cross-repository decision.

## Decision

LearnStack prioritizes the learner-facing [Course Marketplace](../glossary.md#billing)
over a shared education foundation. Independent instructors and institutions offer
live teaching through LearnStack. Institutions can also use the platform under
their own brand and domain and can operate their site independently.

On acceptance, the binding product boundaries are exactly these:

1. An institution remains a tenant owning its courses, lessons and operating data;
   its branches remain organizations under [ADR-0017](0017-tenant-organization-hierarchy.md).
2. Account identity, institutional membership, listing publisher, contractual seller
   and teaching instructor have distinct roles. P09a decides individual seller source
   and data ownership before its first affected writer. Seller admission and listing
   publication require explicit decisions and consent.
3. Publication, discovery and access use separate contracts. The marketplace reads
   approved public fields, while the source retains its content and delivery ownership.
4. The first paid unit is a scheduled **standalone one-to-one online lesson** with
   one instructor and one seller per order. The pilot targets one approved market,
   currency and LearnStack-operated regional SaaS installation. Other installations,
   cohort sales, content-only purchases and session balances need separate scope decisions.
5. Course Marketplace content and learner commerce remain on the LearnStack product
   side, outside Hub's software-subscription and permitted tenant-metadata boundary.

The [acceptance checklist](#implementation-notes) governs approval. The
[scoping companion](../architecture/34-course-marketplace-scoping.md) supplies
the candidate delivery contracts and [Phase 09a](../roadmap/phase-09a-course-marketplace-pilot.md)
owns their first-consumer gates.

## Context

### Product and investment change

The earlier [vision](../architecture/01-platform-vision.md) led with institution
infrastructure. The revised [MVP scope](../architecture/05-mvp-scope.md) prioritizes
a marketplace transaction and preserves branded sites as an independent channel.
Both seller types use one initial lesson format so the pilot can compare acquisition,
delivery and repeat booking without comparing different products.

Source ownership continues across channels. An editable marketplace copy would split
authorship, withdrawal, version identity and learner progress. A licensed replica
requires its own export and continuity contracts if external sources later need it.

Commerce, shared inventory and external payments are platform capabilities under
[ADR-0018](0018-tenant-driven-customization-model.md), not `TenantContentType` rows.
Plan-entitlement governance does not select a paid tier or prove seller eligibility;
the [participation contract](../architecture/34-course-marketplace-scoping.md#participation-and-genericity)
keeps those choices separate.

### Publication, discovery and access

[G3's publication answer](../roadmap/phase-02d-delivery-log.md#p02d-1-accepted-answers)
closed on 2026-09-14 through ADR-0048. Hybrid direction endorsement alone did not
reopen that public-only implication. The maintainer subsequently approved
[ADR-0050](0050-publication-and-course-content-access.md) and the exact P02d-2 package
on 2026-10-02; the
[dated G3 supersession](../roadmap/phase-02d-delivery-log.md#g3-supersession-2026-10-02)
preserves the original question, accepted answer and delivery history. ADR-0050
owns independent publication, persisted policy, restricted backfill and denial
before anonymous lesson exposure. This marketplace proposal itself supersedes no ADR.

P02d-2 has no technical dependency on marketplace commerce. Its decision pass is
Accepted; P02d-2 policy, migration, writers and seed are delivered following
maintainer resumption. P02d-4 delivers public-read enforcement; rendering remains
P02d-6.
Commerce feasibility does not reopen its access decision or
silently block the independent packet.

### Commerce and the Hub boundary

[Phase 09b](../roadmap/phase-09b-hub-billing.md#division-of-responsibility) and
[ADR-0019](0019-learnstack-hub.md) define two existing relationships. This proposal
adds a third:

| Relationship | Standing and owner |
|---|---|
| Learner pays an institution through its storefront | Accepted Phase 09 scope; LearnStack core |
| Institution pays LearnStack for software | Accepted Phase 09b scope; Hub |
| Learner buys a live lesson from an individual or institution through Course Marketplace | Proposed product-side scope including checkout, commission, refunds and seller payouts |

Hub owns software subscriptions, plans, licences and permitted tenant metadata under
ADR-0019; ADR-0034 constrains crossings and content. It receives no learner orders,
listings or course content through an enlarged entitlement payload. The
[Phase 12 content question](../roadmap/phase-12-hub-marketplace.md#scope-on-the-learnstack-side)
is a relevant precedent, not authorization for this commerce scope.

The proposed [module and milestone allocation](../architecture/34-course-marketplace-scoping.md#proposed-delivery-ownership)
and [Phase 09a draft](../roadmap/phase-09a-course-marketplace-pilot.md) keep commerce
outside Hub and Education. They do not select a provider, merchant of
record, legal role or new runtime. Scheduling confirms the reservation and Classroom
controls admission through its booked-participant contract.

### Evidence and decision timing

Seller willingness to supply available hours, buyer conversion and repeat bookings,
and costs after payment, refunds, support and acquisition determine whether the
marketplace earns expansion. Provider or legal constraints can constrain an intended
seller/market combination. Record a stop or narrower pilot decision if the proposed
scope fails feasibility; treat external installations as a separate scope decision.

The [pilot contract](../architecture/34-course-marketplace-scoping.md#pilot-evidence)
requires recorded entry conditions and measurable stop/go thresholds before a live
pilot; successful evidence precedes broad rollout. No market validation is claimed.
The [one-way-door assessment](../architecture/34-course-marketplace-scoping.md#one-way-door-assessment)
assigns each irreversible contract to its first consumer. It does not put speculative
prices, marketplace IDs, stock or payout fields into P02d-2.

## Consequences

### Positive

- Instructors and institutions share a learner acquisition and booking channel.
- Institutions retain their brand and audience while opting into distribution.
- Within one installation, content and enrollment progress keep one owner across
  authorized channels. Isolation and customization remain useful foundations.

### Negative

- LearnStack adds buyer acquisition, seller onboarding, moderation, support, refunds,
  disputes and reconciliation to operating two product experiences.
- Live delivery, shared capacity, customer attribution and data-protection roles need
  explicit contracts. Neither a hostname nor a payment-success event supplies them.
- Demand and contribution require evidence from completed purchases and repeat use.

## Implementation Notes

P09a-0 records the reviewed product boundaries and named delivery owners. Detailed
security, privacy and commerce decisions remain mandatory before their first consumers.

| Open item | Required acceptance record |
|---|---|
| Positioning | Exact revisions to `CLAUDE.md` § What this is, vision introduction/Non-goals, MVP scope and README; preserve ADR-0018's genericity boundary |
| Delivery ownership | Named marketplace module and phase, packet sequencing and exit criteria; evaluate the companion's proposed Marketplace module / P09a. Phase 12 is not a substitute |
| Pilot product and topology | Confirm standalone one-to-one lesson, first learner segment, one seller per order and one regional installation. Name the reservation, admission, cancellation and delivery-failure owners. If feasibility requires another sales unit, revise P09a and its prerequisites explicitly |
| Commercial feasibility | Platform/seller/buyer countries and currency; contractual seller, invoice issuer, collector and provider/card-network merchant of record; validate onboarding, KYC, refunds, payouts, tax and applicable funds responsibilities separately for individuals and institutions before commerce implementation |
| Participation and public discovery | Individual source and ownership model, relationship between seller and actual instructor, seller admission versus plan availability, listing opt-in, moderation and suspension; public projection and its dedicated search contract |
| Operations and support | Backoffice owner and staff population; approval, suspension, refund/dispute and delivery support responsibilities. Assign realm/audience, permission/resource scope, exceptional private review and reasoned audit contracts before the first staff reader or crossing |
| Privacy and distribution | Purpose-based controller/processor assessment, platform versus institution permissions/consent, DSAR/export/erasure and retention ownership; data residency/transfers and media rights. Include Architecture 23 and Phase 03 in the approval impact set |
| Public-read and commerce security | Owner of the request/host matrix, table classes, reader/writer roles, audit classification and ordered/recoverable fulfillment/payable/payout contract before their first migrations, readers or producers |
| P02d-2 access and planning | ADR-0050/0051 and the exact package Accepted 2026-10-02, with dated G3 supersession; P02d-2 implementation delivered after maintainer resumption. This does not accept marketplace commerce |
| Pilot evidence | Approve the entry conditions, metric owners and a dated stop/go threshold record before a live pilot; positive evidence is a broad-rollout gate |

Approval of this draft requires the positioning and named roadmap changes together.
P02d remains the delivered institution-site foundation. The first marketplace
consumer owns any new public route, scope admission or data writer decision.

## Architecture Tests

Existing isolation, module, audit and context-provenance tests remain required.
The [proof obligations](../architecture/34-course-marketplace-scoping.md#proposed-proof-obligations)
cover public-field minimization, authorized access, shared live capacity, stale offers,
source-scoped refunds, reordered events, ambiguous provider results, delivery failures
and reconciliation from the **first central SaaS commerce implementation**. External
source proofs are additional, not the start of failure handling.

These are proposed obligations, not registered or passing tests. Their owning phase
registers actual tests in the architecture catalogue when the implementations exist.

## References

- [Proposed marketplace scoping](../architecture/34-course-marketplace-scoping.md)
- [Education module](../modules/education/README.md)
- [P02d packet and gate register](../roadmap/phase-02d-walking-skeleton.md#packets-and-decision-gates)
- [Course Access](../glossary.md#enrollment--access)
- [Tenant isolation](../architecture/09-tenant-isolation.md)
- [Tenant customization](../architecture/32-tenant-customization-model.md)
- [Data protection](../architecture/23-data-protection.md)
- [Identity and DSAR](../roadmap/phase-03-identity-admin.md)
