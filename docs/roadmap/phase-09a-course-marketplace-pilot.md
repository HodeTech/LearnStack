# Phase 09a: Course Marketplace Pilot

> **Status (2026-12-12).** Proposed. The marketplace-first direction is the planning
> basis. No implementation packet has started. [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
> remains Proposed and the decision register owns gate state.
>
> | Packet | Title | State |
> |---|---|---|
> | P09a-0 | Scope, feasibility and dependency decisions | Not started |
> | P09a-1 | Public profiles, offers and discovery | Not started |
> | P09a-2 | Seller admission and operations | Not started |
> | P09a-3 | Standalone lesson checkout and delivery | Not started |
> | P09a-4 | Production readiness and limited live pilot | Not started |

## Goal

Prove that a learner can find, buy, attend and book another live lesson through
LearnStack. The proposed paid pilot sells one scheduled standalone one-to-one online
lesson per order. Independent instructors and institutions can offer the format,
subject to validation for each seller type. Institution-owned sites continue as an
independent channel. The pilot measures useful discovery, fulfilled purchases,
repeat booking and sustainable contribution before any expansion.

[ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md) owns product
direction and approval. [Marketplace scoping](../architecture/34-course-marketplace-scoping.md)
owns proposed domain, data, operations and recovery boundaries.
[Execution order](README.md#execution-order-after-phase-03) owns cross-phase sequencing.

## Scope

### Planning boundaries

- Start with one curated adult learner segment, one market, currency and
  LearnStack-operated regional SaaS installation. Adult English speaking practice is
  a candidate segment. P09a-0 confirms supply, demand, geography and payment
  feasibility. Cross-installation federation, multi-seller checkout, recorded
  courses, cohort sales, recurring billing and consumable lesson balances each
  require a separate expansion decision.
- Seller admission covers both independent individuals and institutions. Verify
  eligibility, legal role, identity requirements and payout feasibility for each.
  If one type or the proposed market fails feasibility, record a stop or obtain
  explicit approval for a narrower pilot before launch.
- An institution keeps its tenant-owned content and site. It opts in to the
  marketplace and explicitly approves each listing. An independent adult instructor
  can apply to sell in their own name under the source, authority and privacy
  contract set by M4–M6 and M9. The publisher, contractual seller, instructor and
  payout recipient are identified independently.
- The proposed product-side `Marketplace` module owns public projection and
  marketplace commerce. Scheduling owns the authoritative capacity and booking.
  Classroom owns authorized session admission and delivery evidence. Phase 09
  keeps direct institution storefront commerce. Phase 09b and Phase 12 remain Hub
  software billing and customization bundles.
- LearnStack owns marketplace checkout support and payment, refund and dispute
  coordination. The individual or institutional seller delivers teaching. Before
  live sales, agree who cancels, informs the learner and bears each delivery or
  financial failure. Keep recording disabled in the first pilot under the
  [standalone classroom handoff](phase-08c-classroom.md#standalone-session-delivery-readiness).

### Inputs and timing

- P09a-0 can prepare alongside final [Phase 03](phase-03-identity-admin.md)
  closure. Its implementation decisions use the verified Phase 03 baseline
  and [Decision Timing](README.md#decision-timing).
  Before a Marketplace operation adds an assignable permission key or changes the
  closed administration-grant unions, apply the accepted
  [Phase 03 G20 disposition](phase-03-identity-admin.md#the-decision-register)
  through its named owner. Marketplace staff admission remains a separate decision.
- P09a-1 and P09a-2 can develop against an agreed public projection/admission
  boundary and show approved test data on staging. Live public activation requires
  both the public-read contract and working seller admission, moderation, consent
  and withdrawal. Public discovery has its own projection and filters.
  Authenticated seller and buyer screens use the
  [Phase 06 shared portal foundation](phase-06-renderer-admin-studio.md#shared-portal-foundation).
  M4 settles marketplace host and session admission before any authenticated
  buyer, seller or staff read or write and the applicable API/BFF changes. Authorize
  each resource in its own authority path under M4 and M7.
  The baseline can publish plain-text profiles with platform-controlled assets.
  Tenant or seller-uploaded assets use the applicable
  [Phase 04 handoff](phase-04-cms-media-pages.md#marketplace-and-institution-site-dependencies).
  Before a public profile or listing activates a seller-authored URL or markup,
  close the applicable shared URL/markup decision under Phase 04 G11 with Phase 05.
  If that consumer arrives early, deliver its minimum contract before the sink.
- Checkout depends on the [Phase 08a booking notification subset](phase-08a-assessment-notifications.md#booking-notification-readiness),
  [Phase 08b standalone reservation](phase-08b-scheduling.md#standalone-session-booking-readiness),
  [Phase 08c standalone delivery](phase-08c-classroom.md#standalone-session-delivery-readiness)
  and [Phase 09 payment capability](phase-09-billing-integrations-analytics.md#marketplace-payment-capability)
  selected for P09a. Approved application contracts govern payment reuse.
  The Marketplace owns purchase attribution, commission and its order lifecycle.
- The standalone lesson uses the confirmed booking and the approved participant
  admission contract. Phase 05 version identity and Phase 07 cohort and course
  grants become prerequisites when a later offer includes such delivery. M7 governs
  attribution before Phase 07's first applicable billing consumer as well as before
  the first standalone marketplace fulfillment writer.
- Before real sales, prove the [applicable Phase 11 readiness subset](phase-11-production-hardening.md#marketplace-pilot-production-readiness)
  in the actual pilot topology. Assess remaining deployment proofs and
  demand-gated adapters against their existing owners and triggers.

### Decision register

The first-consumer register records the required decision and owner. Each accepted
answer links its dated decision record. Preparation and staging remain bounded by
the applicable gate consequences.

| Gate | First consumer and required decision | Owner / blocking point | State |
|---|---|---|---|
| M1 — commercial feasibility | Select one market and currency, platform entity, eligible seller/buyer locations and both seller types. Validate KYC, invoice, collector/provider responsibility, taxes, refunds and payout corridors with the provider and appropriate counsel | P09a-0, before commerce implementation or commercial commitments | Open |
| M2 — live product | Agree lesson duration, instructor assignment, branch where applicable, time zone, price snapshot and delivery terms. Select one booking authority across own site and marketplace, including same-instructor conflicts, holds, expiry, confirmation, cancellation, rescheduling, no-show and failed delivery | Scheduling and Classroom, before the first affected availability/reservation/offer writer or admission | Open |
| M3 — public discovery | Agree the public field set, filter semantics, projection/store, publication permissions, host/context matrix, reader/writer roles and audit | Marketplace, before first public migration, writer or reader | Open |
| M4 — authenticated admission and operations | Agree the approved host, issuer/session and API/BFF admission for buyer, seller and staff routes. Set seller application, staff population, backoffice owner, permissions, approval/moderation/suspension and narrowly scoped private inspection with reason and audit | Identity, Marketplace and Audit, before first authenticated marketplace reader, writer or operation admission | Open |
| M5 — privacy and rights | Agree purpose and legal roles, consent, recipients, data inventory and rights handling, erasure and retained records, media publication rights, residency/transfers and incident ownership. Preserve [ADR-0106 § 7](../decisions/0106-subject-data-requests-authority-and-status.md#decision)'s first-hold trigger with Phase 09 if the earliest hold-capable writer is here | Architecture 23, Identity and Marketplace, before first affected PII writer or source export | Open |
| M6 — source publication | Agree individual/institution source ownership, IDs and revisions, publication evidence, ordering/replay, withdrawal, suspension, invalidation and checkout revalidation | Source modules and Marketplace, before first listing producer | Open |
| M7 — attributed access | Map purchase to the exact reservation and authorized participant. Define revalidation/revocation per purchase and own-order access. Name the authorized staging or direct reservation path used to prove standalone admission before payment integration. For future offers with content or cohort grants, attribute their own justification and preserve independent grants | P09a-3 first fulfillment writer, Phase 08b/08c first affected access or admission, and Phase 07 before its first applicable billing consumer | Open |
| M8 — recoverable commerce | Agree purchase-time terms, seller and channel, provider payment/refund/transfer semantics, order/booking/delivery/payable/payout reconciliation, duplicate/late events, ambiguous outcomes, disputes and loss allocation. Approve any scoped background workflow or bounded operator recovery with audit and replay rules | Marketplace and Phase 09 payment owner, before first affected order, money or recovery writer | Open |
| M9 — participation | Keep plan eligibility, seller approval, listing consent and suspension distinct. Decide effect on new sales, existing reservations and outstanding money. Use existing entitlement governance for any new keys | P09a-0/2, before first registry/admission/activation consumer | Open |
| M10 — launch readiness | Name the supported pilot topology and applicable Phase 11 security, privacy, recovery, support and runbook proofs | Phase 11 and P09a-4, verified before live sales | Open |
| M11 — pilot evidence | Name a segment, invited supply, offer and fee hypotheses, owners, sample/window and numeric stop/go thresholds for availability, fulfilled purchases, repeat bookings, support, refunds and contribution | P09a-0 defines measurement plan; P09a-4 records thresholds before live sales and results before scope expansion | Open |

### Proposed packets

| Packet | Contents | Entry or activation boundary |
|---|---|---|
| P09a-0 | Decision scope, verified feasibility and sequencing record, named owners and required ADRs | Preparation can start during Phase 03 closeout. Close with the verified Phase 03 baseline, M1 answer and approved boundaries for downstream decision passes |
| P09a-1 | Approved public profile/listing projection and basic discovery, with a bounded test or staging audience | P09a-0 scope and applicable M3/M5/M6 decisions before first affected code. Public activation also requires P09a-2 admission and withdrawal and applicable host and readiness decisions. Booking-backed offers require M2 before their first writer |
| P09a-2 | Individual and institutional seller application, moderation, staff/support permissions and participation control | P09a-0 scope and applicable M4/M5/M9 decisions. Coordinate the public projection and publication handoff with P09a-1 |
| P09a-3 | Single-seller standalone lesson offer/checkout, shared booking capacity, attributed delivery, refunds, payables, payouts and reconciliation | Applicable M1/M2/M7/M8 decisions and the Phases 08a/08b/08c/09 subsets above. Qualify full success and failure flows using controlled provider inputs before live operation |
| P09a-4 | Launch qualification, bounded live pilot and decision on expansion | Prior packets qualified, M10/M11 accepted and launch proofs verified for the actual pilot |

A manual matching or referral experiment can test demand separately. Its results
count as discovery evidence. Completion of the paid pilot requires actual marketplace
checkout and verifiable teaching delivery.

## Deliverables

- Accepted scope and gate records, module specification, permission and audit matrices.
- Approved public catalog and seller operations within the applicable privacy and
  commercial boundaries.
- Standalone lesson checkout and one authoritative booking for both eligible sales
  channels.
- Traceable fulfillment, scoped classroom admission and recoverable payment, refund
  and payout handling.
- Launch proofs, support and recovery runbooks, pilot evidence and a dated
  stop/go decision.

## Completion Criteria

- An admitted individual instructor and an admitted institution can each list and
  sell the approved lesson format if both seller types pass feasibility. Any narrower
  scope is documented and explicitly approved before live use.
- An institution's existing site path works independently of its marketplace
  participation. Qualify the relevant site and direct booking paths when they
  participate in shared capacity. Full institution-site CMS and storefront closure
  retain their own criteria. Listing withdrawal removes public eligibility while
  preserving the contract for already confirmed reservations.
- Public discovery exposes only approved fields. Staff approve, suspend and support
  with audited permissions and scoped access.
- Two attempts through the marketplace and an admitted direct booking path for the
  same instructor and time can produce at most one confirmed booking. Exercise each
  path without requiring the full Phase 09 storefront checkout. A different buyer
  cannot reuse that booking to join the session.
- Buyer and instructor can attend from their portals through their scoped admission.
  The authorized booking, attendance/delivery outcome and purchase are traceable.
- Expired holds, cancellations, no-shows, ambiguous or reordered provider outcomes,
  failed delivery and post-payout refunds have tested recovery or escalation.
- Provider, seller-type and processing-purpose proofs pass for the actual market and
  the applicable Phase 11 launch proofs pass before real sales.
- Pilot results compare pre-agreed thresholds for availability, fulfilled purchases,
  second booking and measured contribution. Scope expansion requires a positive,
  explicit decision.

## Risks

- Thin available supply in the same segment and time windows limits actual matches
  and repeat bookings.
- The platform may be able to take buyer payments while one seller type lacks an
  approved path for onboarding, refund or payout.
- Payment confirmation can arrive after expiry or cancellation. It can also succeed
  when delivery fails. Both cases require attributable recovery.
- A public projection, shared availability or customer support can leak source
  organization or learner data unless each interface minimizes what crosses it.
- Growth in disputes, refunds, acquisition and support can erase contribution even
  if the number of bookings grows.

## Phase Exit Decision

Close the pilot with the exact scope delivered, accepted first-consumer contracts,
launch and delivery evidence, financial and operational recovery evidence and a
dated stop/go decision. A stopped experiment can close with its findings. Expanding
to another segment, seller type, jurisdiction, lesson format or deployment topology
requires its own evidence and approved boundaries.
