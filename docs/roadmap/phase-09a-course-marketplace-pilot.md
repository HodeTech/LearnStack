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
  feasibility. The initial buyer books for their own participation. M4 and M9
  specify how the pilot admits eligible buyers before a hold or checkout.
  Cross-installation federation, multi-seller checkout, recorded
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
  and [Decision Timing](README.md#decision-timing). On entry, create the Phase 09a
  delivery log for the dated scope, gate and evidence records, link it from Status
  and generate its index with `make docs-index`. An implementation go decision needs explicit ADR-0049
  acceptance and named downstream owners. Each downstream gate still closes before
  its own affected writer or activation.
  Before a Marketplace operation adds an assignable permission key or changes the
  closed administration-grant unions, apply the accepted
  [Phase 03 G20 disposition](phase-03-identity-admin.md#the-decision-register)
  through its named owner. Marketplace staff admission remains a separate decision.
- P09a-1 and P09a-2 can develop against an agreed public projection/admission
  boundary and show approved test data on staging. Live public activation requires
  both the public-read contract and working seller admission, moderation, consent
  and withdrawal. Public discovery has its own projection and filters. Expose an
  offer as purchasable to a real buyer only after the P09a-4 gate. Exercise a direct
  hold or checkout request before activation and with an ineligible account.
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
  attribution before that offer's first marketplace course grant and before the
  standalone fulfillment writer. Any earlier institution-storefront decision stays
  in [Phases 07 and 09](phase-07-enrollment-learner-portal.md#course-access) and is
  reconciled before the marketplace grant is added.
- Before real sales, prove the [applicable Phase 11 readiness subset](phase-11-production-hardening.md#marketplace-pilot-production-readiness)
  in the actual pilot topology. Assess remaining deployment proofs and
  demand-gated adapters against their existing owners and triggers.

### First-writer and activation order

Use the decision register to select the next eligible work, including handoffs
implemented outside Phase 09a. Each decision pass records the Accepted part, its
owner and the code or route it admits. Apply the same order to disabled migrations,
provider registrations and staged writers that persist real data.

| Boundary | Earliest decision and delivery handoff |
|---|---|
| Authenticated buyer, seller or staff operation | M4 and the applicable M5/G20 parts. Phase 06 supplies the shell. An independently accepted marketplace session and operation contract admits actual routes. |
| Person-referencing record or analytics event | M5 and existing participant/locator obligations. The owning data scope must provide a verified rights path before the first real write, including the applicable Phase 11 [central rights handoff](phase-11-production-hardening.md#marketplace-data-rights-readiness). M11 identifies the metrics to instrument and M5 governs their data. |
| Public listing and booking entry | M3, M5 and M6 govern the projection. M4/M9 seller admission and withdrawal work before public activation. M2 governs the first booking-backed offer or hold. Seller-authored active content follows the applicable URL/markup gate. |
| Booking delivery | M2 and M7 before the first affected 08b/08c writer. Approve provider room/event binding, revocation bounds and the authority for resolving missing attendance before their first consumer. |
| Charge, refund or seller transfer | M1 and M8 with the Phase 09 payment handoff. M2/M6/M9 supply authoritative eligibility at confirmation. M7 supplies booking attribution. |
| First real sale | P09a-3 and the applicable production proofs complete for the same release, with M10 authorizing activation and M11 fixing thresholds. |

### Decision register

The first-consumer register records the required decision and owner. Each accepted
answer links its dated decision record. Preparation and staging remain bounded by
the applicable gate consequences.

| Gate | First consumer and required decision | Owner / blocking point | State |
|---|---|---|---|
| M1 — commercial feasibility | Select one market and currency, platform entity, eligible seller/buyer locations and seller types. Validate onboarding, invoicing and payment roles, fees, refunds and payout feasibility for each admitted seller type with the provider and appropriate counsel | P09a-0, before commerce implementation or commercial commitments | Open |
| M2 — live product | Agree lesson duration, instructor assignment, branch where applicable, time zone, price snapshot and delivery terms. Select one booking authority across channels, with bounded hold duration and per-buyer occupancy, confirmation, changes, no-shows and failed delivery | Scheduling and Classroom, before the first affected availability/reservation/offer writer or admission | Open |
| M3 — public discovery | Agree the public field set, filter semantics, projection/store, publication permissions, host/context matrix, reader/writer roles and audit | Marketplace, before first public migration, writer or reader | Open |
| M4 — authenticated admission and operations | Agree the approved host, issuer/session and API/BFF admission for buyer, seller and staff routes. Set buyer eligibility, seller application, staff population, backoffice owner, permissions, approval/moderation/suspension and narrowly scoped private inspection with reason and audit | Identity, Marketplace and Audit, before first authenticated marketplace reader, writer or operation admission | Open |
| M5 — privacy and rights | Agree purpose and legal roles, consent, recipients, data inventory, export and erasure, closure without Membership, retained records, media rights, residency/transfers, and incident ownership. Preserve [ADR-0106 § 7](../decisions/0106-subject-data-requests-authority-and-status.md#decision)'s first-hold trigger and the Phase 11 rights handoff above | Architecture 23, Identity, Marketplace and any affected data owner, before first PII writer or source export | Open |
| M6 — source publication | Agree individual/institution source ownership, IDs and revisions, publication evidence, ordering/replay, withdrawal, suspension, invalidation and checkout revalidation | Source modules and Marketplace, before first listing producer | Open |
| M7 — attributed access | Bind purchase, booking, participant and own-order access. Decide current authority checks, active removal and reconnect bounds, evidence when provider attendance events are missing, and the authorized non-commerce reservation used to prove the early handoff. Attribute future course/cohort grants separately and preserve independent grants | 08b/08c before affected access, callback or admission, P09a-3 before fulfillment, Phase 07 before an applicable marketplace course grant | Open |
| M8 — recoverable commerce | Agree purchase terms, provider account and object binding, confirmation, delivery evidence and release conditions, buyer/seller status, payment/refund/transfer semantics, replay, reconciliation, loss allocation and recovery owner with authority and audit | Marketplace and Phase 09 payment owner, before first affected order, money or recovery writer | Open |
| M9 — participation | Distinguish buyer eligibility, plan eligibility, seller approval, listing consent and safety suspension. Name the stop-sales and reopening authorities and apply a disposition to new sales, in-flight holds and payments, confirmed reservations and outstanding money. Use existing entitlement governance for any new keys | P09a-0/2 before first affected registry, eligibility or activation consumer, and P09a-3 before its confirmation path | Open |
| M10 — launch readiness | Name the supported topology, applicable production controls, bounded release, access, accessibility, recovery, support and launch operator evidence | P09a-0 identifies changes that affect delivery design. Phase 11 and P09a-4 verify launch qualification before real sales | Open |
| M11 — pilot evidence | Name the segment, invited supply, offer/fee hypotheses, measurement owners, denominators and capture, sample/window and numeric thresholds for availability, fulfilled purchases, repeat bookings, support, refunds and contribution | P09a-0 defines the measurement plan. Accept the applicable capture contract under M5 before first instrumentation, freeze thresholds before live sales and record results before expansion | Open |

### Proposed packets

| Packet | Contents | Entry or activation boundary |
|---|---|---|
| P09a-0 | Decision scope, verified feasibility and sequencing record with ADR-0049 disposition, named owners and the first delivery log entry | Preparation can start during Phase 03 closeout. Record the verified Phase 03 baseline and an explicit proceed, re-scope or stop outcome. Proceed requires accepted ADR-0049 and M1 with the approved scope. Downstream gates remain separate. |
| P09a-1 | Approved public profile/listing projection and basic discovery, with a bounded test or staging audience | P09a-0 scope and applicable M3/M5/M6 decisions before first affected code. Public activation also requires P09a-2 admission and withdrawal and applicable host and readiness decisions. Booking-backed offers require M2 before their first writer |
| P09a-2 | Individual and institutional seller application, moderation, staff/support permissions and participation control | P09a-0 scope and applicable M4/M5/M9 decisions. Coordinate the public projection and publication handoff with P09a-1 |
| P09a-3 | Single-seller standalone lesson offer/checkout, shared booking capacity, attributed delivery, refunds, payables, payouts and reconciliation | Cross-phase first-writer decisions above and the accepted 08a/08b/08c/09 handoffs before their use. Qualify full success and failure flows with controlled provider inputs before live operation. |
| P09a-4 | Launch qualification, bounded live pilot and decision on expansion | Prepare production proofs in parallel. Admitting real sales requires prior packets qualified, M10/M11 accepted and launch proofs verified for the actual pilot. |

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

### Pre-live journey proof

- Exercise each admitted seller path. An independent instructor can publish and teach
  under their approved authority. In the institution case, use a publisher and an
  assigned instructor who are distinct people, with the eligible seller/payee clearly
  identified. Publishing authority alone confers no room access. An unassigned tutor
  and a buyer who fails pilot eligibility are refused even through a direct route.
- An institution's existing site path works independently of its marketplace
  participation. Qualify the relevant site and direct booking paths when they
  participate in shared capacity. Full institution-site CMS and storefront closure
  retain their own criteria. Listing withdrawal removes public eligibility while
  preserving the contract for already confirmed reservations.
- Public discovery exposes only approved fields. Staff approve, suspend and support
  with audited permissions and scoped access.
- Two attempts through the marketplace and an admitted direct booking path for the
  same instructor and time can produce at most one confirmed booking. Exercise each
  path using a qualified staging or direct producer if needed. An eligible buyer
  cannot tie up extra slots by sending separate holds beyond their accepted limit.
- The buyer sees the contractual seller, assigned instructor, duration, start time
  in an identifiable zone, total price/currency and change/refund terms before
  commitment. The receipt, order view and authorized notices preserve those terms
  and the agreed time across locale, offset changes and rescheduling. A cancelled
  return or pending provider response shows the actual state and a safe recovery
  path under the same order. Returning from the payment provider is insufficient
  evidence of payment or confirmation.
- Buyer and instructor can attend from their portals through their scoped admission.
  A different buyer cannot reuse the booking. Test an issued token and an active
  connection when a booking or assignment is revoked. The purchase, delivery
  decision and seller settlement are traceable.
- The authenticated buyer can return from their own booking history or the offer
  and complete a second purchase for a new slot. The two reservations, orders and
  settlements remain independently attributable.
- Expired holds, cancellations, no-shows, ambiguous or reordered provider outcomes,
  failed delivery, missing attendance and post-payout refunds have tested recovery
  or escalation. Exercise eligibility withdrawal or a stop-sales act while payment
  is in flight. Confirmed bookings and outstanding liabilities follow the accepted
  disposition, including preservation of the refund and settlement paths.
- Demonstrate the critical buyer, seller and support operations in the admitted UI
  locales, including discovery, checkout and return, session entry and recovery.
  Capture keyboard, focus and assistive-technology evidence and the applicable
  browser checks under [Accessibility Standards](../standards/16-accessibility.md)
  and [ADR-0027](../decisions/0027-frontend-i18n.md). Include the hold timeout,
  payment return and recovery states. Qualify the actual provider flow used in
  the pilot, including any approved alternative path.
- Provider, seller-type and processing-purpose proofs pass for the selected market
  under the approved test conditions.

### Live pilot evidence

- Before admitting real sales, verify the applicable
  [Phase 11 launch proofs](phase-11-production-hardening.md#marketplace-pilot-production-readiness)
  and accepted M10/M11 decisions on the release that runs the pilot.
- Verify the first bounded production purchases after activation, including actual
  delivery and settlement. Review discrepancies under the approved support and
  stop-sales policy before opening further admissions under the pilot.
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

Record the exact outcome in the delivery log.

- **Stop or re-scope before launch.** Preserve feasibility findings, the decision and
  the stage actually reached. A new scope returns to its affected gates before
  implementation or activation resumes.
- **Conclude a launched pilot.** Preserve the actual scope, accepted contracts,
  launch and delivery evidence, unresolved liabilities and recovery ownership, and a
  dated decision based on M11. An early operational stop retains these responsibilities.

Expanding to another segment, seller type, jurisdiction, lesson format or deployment
topology requires positive pilot evidence relevant to the expansion and its own
approved boundaries.
