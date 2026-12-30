# Phase 09a: Course Marketplace Pilot

> **Status (2026-12-13).** Proposed. The marketplace-first direction is the planning
> basis. No implementation packet has started. [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
> remains Proposed and the decision register owns gate state.
>
> | Packet | Title | State |
> |---|---|---|
> | P09a-0 | [Scope, feasibility and dependency decisions](#pilot-brief) | Not started |
> | P09a-1 | [Public profiles, offers and discovery](#learner-discovery) | Not started |
> | P09a-2 | [Seller application and admission](#seller-workflow) | Not started |
> | P09a-3 | [Offer publication and moderation](#publication-and-moderation) | Not started |
> | P09a-4 | [Reservation and checkout](#checkout-and-aftercare) | Not started |
> | P09a-5 | [Lesson delivery and support](#checkout-and-aftercare) | Not started |
> | P09a-6 | [Refunds and seller settlement](#financial-resolution) | Not started |
> | P09a-7 | [Release qualification and launch decision](#pre-live-journey-proof) | Not started |
> | P09a-8 | [Bounded live pilot and outcome](#live-pilot-evidence) | Not started |

## Goal

Help a learner choose a lesson for a specific goal, meet the instructor they
chose and decide what to learn next. Help an independent instructor or an
institution reach that learner, teach what they promised and understand what
they earned. Both sides should know what to do when a plan falls through.

The proposed pilot sells **one scheduled, standalone one-to-one online lesson**
per order. Validate each seller type separately. Institutions can also operate
their own sites independently. Start with the [pilot brief](#pilot-brief), walk
through the [lesson journey](#lesson-journey) and judge the result against
[live pilot evidence](#live-pilot-evidence).

[ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md) owns product
direction and approval. [Marketplace scoping](../architecture/34-course-marketplace-scoping.md)
owns proposed domain, data, operations and recovery boundaries.
[Execution order](README.md#execution-order-after-phase-03) owns cross-phase sequencing.

## Scope

### Lesson journey

Use one example throughout design, implementation and review. A learner wants
to practise a skill after work this week, within a budget. They compare a lesson
offered by an independent instructor with one offered by a school. At the school,
one person publishes and another teaches. The learner returns on a phone after
sign-in, attends and considers another lesson. Rehearse with controlled data
for each offer and with neither time available. Only approved seller paths
can enter the live pilot.

| Moment | What the person needs to see or do | Proof owner |
|---|---|---|
| Decide what to teach | Describe who the lesson suits, what the learner will practise, prerequisites, teaching language and preparation. Preview the offer as a learner and see what blocks publication. | [Seller admission](#seller-workflow) and [publication](#publication-and-moderation) |
| Choose a lesson | Compare the actual instructors, lesson fit, total cost, change terms and next suitable times. Inspect an offer before deciding to sign in. | [Learner discovery](#learner-discovery) |
| Commit to a time | Return to the intended offer, review current terms and confirm one payment. Find the order again after an interruption. | [Checkout and aftercare](#checkout-and-aftercare) |
| Prepare and meet | Both participants can find the next lesson, check the time and equipment, change plans or get help, then meet in the portal. | [Booking](phase-08b-scheduling.md#standalone-session-booking-readiness) and [classroom](phase-08c-classroom.md#standalone-session-delivery-readiness) |
| Finish and decide | Check what happened, resolve a problem, revisit the learning goal and choose a next step. The seller can trace the amount due and its status. | [Checkout and aftercare](#checkout-and-aftercare) and [pilot evidence](#live-pilot-evidence) |

### Planning boundaries

- Start with one curated adult learner segment, one market, currency and
  LearnStack-operated regional SaaS installation. Adult English speaking practice is
  a candidate segment. P09a-0 tests supply, demand, geography and payment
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

### Pilot brief

P09a-0 produces a single decision package in the delivery log. Review the
[ADR-0049 checklist](../decisions/0049-institution-sites-and-course-marketplace.md#implementation-notes)
and distinguish the product decisions needed to proceed from later contracts.
Name an owner and first consumer for each outstanding decision. Before collecting
personal data, including research records, apply the relevant M5 and rights checks.

1. **Match a real need to supply.** Describe the learner goal, level, language,
   preferred times, price range and how learners will reach the pilot. Compare
   these with hours instructors are willing to offer at the proposed net price,
   separately for both seller paths. Count overlapping instructor time once.
   Show which requests go unanswered and why. Use interviews, a manual matching
   exercise or comparable evidence. Identify assumptions and evidence gaps.
2. **Walk the journey before building it.** Use a low-fidelity offer, schedule,
   checkout summary and receipt. Ask learners to explain the choice, who will
   teach, the total and how to change it. Ask sellers to publish, resolve a
   calendar conflict and explain what they would receive. Test a poor match
   and a failed lesson. Record where people need prompting and revise the flow.
3. **Verify each route to delivery.** Trace one independent instructor and one
   institution from source ownership through eligible reservations, room access
   and settlement. Show how a learner new to LearnStack reaches the lesson.
   Identify the required authority for each step, including any tenant or
   organization provisioning, and who owns the first missing capability.
   Pair each path with M1 evidence and a worked example of normal delivery,
   cancellation and failed payment or payout.
4. **Decide what to build.** Record the selected scope, excluded cases, reasons
   to proceed, revise or stop, the M11 measurement plan and which gate parts
   each first consumer needs. If the proposed hours and prices cannot serve
   the target learners, revisit the segment or supply before building checkout.
   Manual matches and prototype results inform this decision. Only real
   marketplace orders count toward paid purchase, delivery and repeat measures.

### Inputs and timing

- P09a-0 starts from the [verified Phase 03 baseline](phase-03-exit-evidence.md#phase-exit-conditions)
  under [Decision Timing](README.md#decision-timing). On entry, create the Phase 09a
  delivery log for the dated scope, gate and evidence records, link it from Status
  and generate its index with `make docs-index`. Proceeding requires explicit
  acceptance of ADR-0049 and M1 for the selected scope, with named downstream
  owners. Each downstream gate still closes before its own affected writer
  or activation.
  Before a Marketplace operation adds an assignable permission key or changes the
  closed administration-grant unions, obtain and apply the maintainer's
  [Phase 03 G20 decision](phase-03-identity-admin.md#the-decision-register).
  Marketplace staff admission remains a separate decision.
- P09a-1 and P09a-2 can develop against an agreed public projection/admission
  boundary and show approved test data on staging. Live public activation requires
  the public-read contract, seller admission and P09a-3 moderation, consent
  and withdrawal. Public discovery has its own projection and filters. Expose an
  offer as purchasable to a real buyer only in P09a-8 after P09a-7 authorizes
  that release. Verify that direct hold and checkout requests fail both before
  activation and for an ineligible account after activation.
  Authenticated seller and buyer screens use the
  [Phase 06 shared portal foundation](phase-06-renderer-admin-studio.md#shared-portal-foundation).
  M4 settles marketplace host and session admission before any authenticated
  buyer, seller or staff read or write and the applicable API/BFF changes. Authorize
  each resource in its own authority path under M4 and M7.
  The baseline can publish plain-text profiles with platform-controlled assets.
  Tenant or seller-uploaded assets use the applicable
  [Phase 04 handoff](phase-04-cms-media-pages.md#marketplace-and-institution-site-dependencies).
  Close the applicable shared URL/markup decision under Phase 04 G11 with
  Phase 05 before the first affected producer or active use of seller-authored
  links or markup, including an authenticated preview.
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
| Independent seller or new learner entering delivery | Apply the relevant parts of M2 and M4–M7 before each affected writer. Name the instructor, source, participant and delivery scope. Qualify a path compatible with the tenant and organization ownership of 08b/08c. Resolve a missing scope explicitly or return that seller path to P09a-0. |
| Authenticated buyer, seller or staff operation | M4 and the applicable M5/G20 parts. Phase 06 supplies the shell. An independently accepted marketplace session and operation contract admits actual routes. |
| Person-referencing record or analytics event | M5 and existing participant/locator obligations. The owning data scope must provide a verified rights path before the first real write, including the applicable Phase 11 [central rights handoff](phase-11-production-hardening.md#marketplace-data-rights-readiness). M11 identifies the metrics to instrument and M5 governs their data. |
| Public listing and booking entry | M3, M5 and M6 govern the projection. M4/M9 seller admission and withdrawal and the [first exposure checks](phase-11-production-hardening.md#first-marketplace-exposure) precede public activation. M2 governs the first booking-backed offer or hold. Seller-authored active content follows the applicable URL/markup gate. |
| Delayed publication, notice, support action or financial recovery | M4–M6 and M8 as applicable. Name the durable authority, replay and closure behavior before the first producer. Use the [asynchronous work boundary](../architecture/34-course-marketplace-scoping.md#financial-and-commercial-contract) for central work. |
| Booking delivery | M2 and M7 before the first affected 08b/08c writer. Approve provider room/event binding, revocation bounds and the authority for resolving missing attendance before their first consumer. |
| Charge, refund or seller transfer | M1 and M8 with the Phase 09 payment handoff. M2/M6/M9 supply authoritative eligibility at confirmation. M7 supplies booking attribution. |
| First real sale | P09a-7 verifies the combined P09a-1 through P09a-6 journey and applicable production proofs for the same release. M10 authorizes activation and M11 fixes thresholds before P09a-8 opens sales. |

### Decision register

The first-consumer register records the required decision and owner. Each accepted
answer links its dated decision record. Preparation and staging remain bounded by
the applicable gate consequences.

| Gate | First consumer and required decision | Owner / blocking point | State |
|---|---|---|---|
| M1 — commercial feasibility | Select one market and currency, platform entity, eligible seller/buyer locations and seller types. Validate onboarding, invoicing and payment roles, fees, refunds and payout feasibility for each admitted seller type with the provider and appropriate counsel | P09a-0, before commerce implementation or commercial commitments | Open |
| M2 — live product | Agree lesson duration, instructor assignment, branch where applicable, time zone, price snapshot and delivery terms. Select one booking authority across channels, with bounded hold duration and per-buyer occupancy, confirmation, changes, no-shows and failed delivery | Scheduling and Classroom, before the first affected availability/reservation/offer writer or admission | Open |
| M3 — public discovery | Agree the public field set, filter semantics, ordering and tie-breaks, claim verification, freshness and withdrawal limits, projection/store, publication permissions, host/context matrix, reader/writer roles and audit | Marketplace, before first public migration, writer or reader | Open |
| M4 — authenticated admission and operations | Agree the approved host, issuer/session and API/BFF admission for buyer, seller and staff routes. Set buyer eligibility, seller application, staff population, backoffice owner, permissions, approval/moderation/suspension and narrowly scoped private inspection with reason and audit | Identity, Marketplace and Audit, before first authenticated marketplace reader, writer or operation admission | Open |
| M5 — privacy and rights | Agree purpose and legal roles, consent, recipients, data inventory, export and erasure, closure without Membership, retained records, media rights, residency/transfers, and incident ownership. Preserve [ADR-0106 § 7](../decisions/0106-subject-data-requests-authority-and-status.md#decision)'s first-hold trigger and the Phase 11 rights handoff above | Architecture 23, Identity, Marketplace and any affected data owner, before first PII writer or source export | Open |
| M6 — source publication | Agree individual/institution source ownership, IDs and revisions, publication evidence, ordering/replay, withdrawal, suspension, invalidation and checkout revalidation | Source modules and Marketplace, before first listing producer | Open |
| M7 — attributed access | Bind purchase, booking, participant and own-order access. Decide current authority checks, active removal and reconnect bounds, evidence when provider attendance events are missing, and the authorized non-commerce reservation used to prove the early handoff. Attribute future course/cohort grants separately and preserve independent grants | 08b/08c before affected access, callback or admission, P09a-4 before purchase attribution, P09a-5 before paid room entry, Phase 07 before an applicable marketplace course grant | Open |
| M8 — recoverable commerce | Agree purchase terms, provider account and object binding, confirmation, delivery evidence and release conditions, buyer/seller status, payment/refund/transfer semantics, replay, reconciliation, loss allocation and recovery owner with authority and audit | Marketplace and Phase 09 payment owner, before first affected order, money or recovery writer | Open |
| M9 — participation | Distinguish buyer eligibility, plan eligibility, seller approval, listing consent and safety suspension. Decide conflicts when a buyer also teaches or represents the seller of that offer. Name the stop-sales and reopening authorities and apply a disposition to new sales, in-flight holds and payments, confirmed reservations and outstanding money. Use existing entitlement governance for any new keys | P09a-0 identifies dependencies. Close applicable parts before first registry change, seller admission, listing activation or buyer eligibility check and before P09a-4 confirmation | Open |
| M10 — launch readiness | Name the supported topology, applicable production controls, bounded release, access, accessibility, recovery, support and launch operator evidence | P09a-0 identifies changes that affect delivery design. Phase 11 verifies each [first exposure](phase-11-production-hardening.md#first-marketplace-exposure). Phase 11 and P09a-7 verify launch qualification before real sales | Open |
| M11 — pilot evidence | Name the segment, invited supply, offer/fee hypotheses, measurement owners, denominators and capture, sample/window and numeric thresholds for the [pilot measures](#live-pilot-evidence) including support, refunds and contribution | P09a-0 defines the measurement plan. Accept the applicable capture contract under M5 before first instrumentation. Fix each threshold before observing the corresponding live cohort and all launch thresholds before real sales. Record results before expansion | Open |

### Proposed packets

Use one reviewable pull request per packet. The [execution order](README.md#execution-order-after-phase-03)
groups them by what a learner and seller can demonstrate. The decisions above
apply at first use even when the full journey runs in a later packet.

| Packet | Work and dependencies | Proof to bring to review |
|---|---|---|
| P09a-0 | [Pilot brief](#pilot-brief) from the verified Phase 03 baseline | Record proceed, revise or stop with evidence and owners. Proceed requires accepted ADR-0049 and M1 for the selected scope. |
| P09a-1 | [Learner discovery](#learner-discovery) with controlled profiles and offers after P09a-0 and applicable M3/M5/M6 decisions | Compare offers, change a filter, recover from no results and revisit a withdrawn offer. |
| P09a-2 | [Seller applications](#seller-workflow) and staff decisions after P09a-0, the portal handoff and applicable M4/M5/M9 decisions | Exercise correction, refusal, appeal and approval for each seller path. Prove the M10 intake checks before real applications. |
| P09a-3 | [Publication and moderation](#publication-and-moderation) joins P09a-1 and P09a-2 under M3–M6 and M9. Apply M2 before booking-backed offers. | Publish, report, correct and withdraw one revision through both workflows in staging. Public activation also requires M10 exposure checks. |
| P09a-4 | [Checkout](#checkout-and-aftercare) from an approved offer with 08a notices, 08b reservation and 09 payment capability under M2 and M6–M9 | Recover a paid booking after interruption. Trace a late payment to a durable remedy obligation. Use controlled provider inputs. |
| P09a-5 | [Lesson management and aftercare](#checkout-and-aftercare) from P09a-4 with 08c delivery, P09a-3 support and M7/M8 | Attend, change or dispute the lesson. Prove access and delivery evidence, the authorized remedy decision and a distinct repeat booking. |
| P09a-6 | [Financial resolution](#financial-resolution) from P09a-4 orders, P09a-5 outcomes and Phase 09 provider operations under M8 | Reconcile a completed lesson, a failed booking, a seller transfer failure and a refund after payout for each seller type. |
| P09a-7 | [Pre-live proof](#pre-live-journey-proof) across the previous packets with applicable Phase 11 production evidence | Record a launch or hold decision for the tested release. Require accepted M10/M11, a capacity bound and a named operator for launch. |
| P09a-8 | [Live pilot](#live-pilot-evidence) within the P09a-7 authorization | Follow the first purchases through settlement. Record the outcome against M11, remaining obligations and the [exit decision](#phase-exit-decision). |

P09a-1 and P09a-2 can proceed in parallel. Use controlled times until the
Scheduling handoff. Rehearse a lesson through the approved non-commerce path
with 08a/08b/08c before testing the connected paid journey. Prepare provider
and production proofs as their contracts become available. Keep real holds,
charges and seller transfers disabled through P09a-7.

### Learner discovery

P09a-1 starts from a learning goal or a direct offer link. Use a consistent
comparison across both seller types. Show the lesson activity, intended level,
teaching language, instructor, seller, duration, total in the pilot currency
and availability in the learner's identifiable time zone. Keep interface
language separate from teaching language. Show what a verification claim
covers and distinguish it from a seller's description. Explain the default
ordering. Public ratings, paid placement and personalized ranking each need a
later Phase 09a scope decision.

Prove these paths under M3 and M6.

- Filter by fit, time and budget. Open two results and return to the same
  filters and position. The detail view adds preparation, delivery format,
  access requirements and change terms. Give learners a way to clarify an
  unanswered question or report a misleading offer before buying. Test a new
  instructor with no marketplace history.
- Use [explicit mappings](../architecture/34-course-marketplace-scoping.md#public-catalog-and-search)
  for level and subject filters. Test two sellers who use the same level
  label for different skills. Show what the learner should already be able
  to do. Exclude unmapped claims from filters that imply equivalence.
- Distinguish no matches, no suitable times and a failed availability read.
  Offer a specific filter change, another day or a retry. Preserve the other
  choices and identify which constraint the learner would be relaxing.
- Revisit a changed or withdrawn offer through a direct link, a previous
  results page and a new search. Enforce the agreed withdrawal bound across
  public surfaces. Reject a stale selection at the authoritative booking
  boundary and offer a fresh choice. Confirmed buyers retain their private
  booking and support path under M9.

### Seller workflow

P09a-2 takes the applicant through admission. Show outstanding requirements
and review status. Explain the decision where permitted and offer the
appropriate correction or appeal path. Keep verification evidence private.

Apply as an individual or act for an authorized institution and branch.
Explain eligibility and required evidence before asking for documents.
Let an applicant return to the next unfinished step under the same identity.
Bind the seller and eligible payee. Show the next action on approval.
Admission alone publishes nothing.

### Publication and moderation

P09a-3 connects the admitted seller to their first offer.

1. Identify the teaching instructor and confirm their assignment and permission
   to publish the displayed information. Show the seller the proposed price,
   deductions, expected proceeds and conditions for release before publication.
2. Draft the offer, preview the exact public fields and submit a revision.
   Staff can return it for correction. Test resubmission and a concurrent edit
   during review. Only the approved revision may reach discovery. M6 decides
   whether the previous revision stays visible while changes are reviewed.
3. Show why a listing is hidden, visible without times or ready to book.
   Link the instructor to [availability](phase-08b-scheduling.md#standalone-session-booking-readiness).
   Prove that pausing and resuming a listing respects consent, staff decisions
   and existing obligations. A school can withdraw one listing while its own
   site and other eligible listings continue independently.

Before public discovery opens, route questions and reports to an authorized
team with the listing revision attached. Acknowledge receipt and explain how
to follow up. Send urgent cases to a named escalation owner. Exercise a report
about the person managing the listing. Keep the reporter's details private
from the seller and have independent staff decide any restriction, record the
reason and handle an appeal. Recheck publication eligibility before restoring
visibility.

### Checkout and aftercare

P09a-4 owns steps 1–2. P09a-5 owns steps 3–5. Exercise each step through
the product with controlled inputs and qualify the connected journey before
launch.

1. **Review and reserve.** Explain the pilot's eligibility and when a time
   becomes reserved. Let an invited first-time learner establish an account
   under M4 and return to the same offer. After sign-in, recheck eligibility,
   revision, price and slot. Explain any change and request a fresh choice.
   If the time was taken during sign-in, show the nearest alternatives for
   that instructor and a way back to the filtered results.
   Show the actual hold deadline, expiry warning and available actions. Never
   silently substitute a different instructor, time or price.
2. **Pay and return.** Show the current payment and reservation outcomes
   independently. Give a pending buyer a durable reference, time to check back
   and a help route. Recover the same order after a lost response, closed tab
   or new session. Offer a new payment attempt only when the previous effect
   is resolved and the current terms still permit one.
3. **Manage the lesson.** Give both participants an upcoming lesson view with
   local time, preparation, join state, available changes and help. Preview
   the effects on time and money before a change. Surface the resulting
   booking and any pending adjustment even when email fails.
4. **Resolve problems.** Extend the [reporting path](#publication-and-moderation)
   to the booking and order. Cover a missing participant, an interrupted lesson and
   a disputed charge. Show the next update target, outcome and escalation
   route to each authorized party. A report alone grants no refund, settlement
   or access to another person's private account.
5. **Continue learning.** After the lesson, let the learner revisit the goal
   in the booked offer, privately indicate whether the lesson met that goal,
   get help or select another time or instructor. Feedback is optional, scoped
   by M5 and independent of attendance and payout. Rebooking uses current
   availability and terms.

### Financial resolution

P09a-6 follows each order through [provider reconciliation](phase-09-billing-integrations-analytics.md#marketplace-payment-capability).
Show the buyer the remedy and whether it is pending or complete. Let the
seller trace an expected amount to a release, adjustment or withheld balance
and challenge a discrepancy. Give support the authorized case history and
next action. Test a failed transfer and a refund after payout. Reconcile
each party's view again after recovery.

M8 defines the obligations and recovery ownership before the first order
writer in P09a-4 or any earlier money writer. P09a-6 proves their discharge.

## Deliverables

- Accepted scope and gate records, module specification, permission and audit matrices.
- Learner search, offer comparison and detail, seller application, listing
  management and staff review with evidence of correction and withdrawal.
- Standalone lesson checkout and one authoritative booking for both eligible sales
  channels.
- Traceable fulfillment, scoped classroom admission and recoverable payment, refund
  and payout handling.
- Participant and seller views for upcoming and past lessons, order and earnings
  status, help, private feedback and repeat booking.
- Launch proofs, support and recovery runbooks, pilot measures and a dated decision.

## Completion Criteria

### Pre-live journey proof

Record evidence with each packet. Re-run the connected journey on the candidate
release using the same listing, order and booking references across roles. Bind
evidence to the revision, configuration, locale, device, seller type and outcome.
Include controlled failures and observed task completion by representative
learners, instructors and school staff. Record where someone needed help,
resolve blockers and repeat the affected task before widening access. P09a-7
passes a case only when the observed outcome matches the conditions below
for each applicable seller path. Apply the accepted [M11 thresholds](#decision-register)
to measured outcomes at the specified review point. Missing evidence leaves
the corresponding check open.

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
- Run [discovery](#learner-discovery), [seller admission](#seller-workflow) and
  [publication](#publication-and-moderation) together. Verify only approved
  public fields reach search and details. Only the authorized seller and
  assigned reviewers can preview an unpublished revision.
  Staff approve, suspend and support with audited permissions and scoped access.
  An eligible first-time learner can book without a prior school relationship.
  A person buying and teaching different lessons sees only the active role's
  actions, bookings and money. For the same offer, the result must match M9's
  conflict rule on both the direct route and the role switch.
- Take a slot while the learner is signing in. Verify the learner can choose
  another time without losing their search or being charged for the lost slot.
  Race two requests for the same instructor and time. At most one booking
  can be confirmed. Include the direct channel wherever it shares capacity.
  Otherwise prove the restriction to one scheduling context under
  [Phase 08b](phase-08b-scheduling.md#standalone-session-booking-readiness).
  Separate requests cannot exceed the buyer's hold limit.
- The buyer sees the contractual seller, assigned instructor, duration, start time
  in an identifiable zone, total price/currency and change/refund terms before
  commitment. The receipt, order view and authorized notices preserve those terms
  and the agreed time across locale, offset changes and rescheduling. A cancelled
  return or pending provider response shows the actual state and a safe recovery
  path under the same order. Returning from the payment provider is insufficient
  evidence of payment or confirmation.
- Buyer and instructor can attend from their portals through their scoped admission.
  A different buyer cannot reuse the booking. After revocation of a booking
  or assignment, an issued token cannot restore access and an active connection
  ends within the M7 removal and reconnect bounds. The purchase, delivery
  decision and seller settlement are traceable.
- After delivery, declining feedback leaves help and repeat booking available.
  A learner who reports a problem can track it without posting a public review.
  The seller challenge and support handoff stay linked to the same incident.
  The final remedy and seller statement reconcile with the order.
- The authenticated buyer can return from their own booking history or the offer
  and complete a second purchase for a new slot. The two reservations, orders and
  settlements remain independently attributable.
- For cancellation at the cutoff by either party, either party's no-show,
  failed delivery and missing attendance, the calendar, room access, reminders,
  buyer remedy and seller balance match the applicable M2, M7 and M8 decision.
  Expired holds, ambiguous or reordered provider outcomes and post-payout
  refunds resolve once or remain visible to the named recovery owner. Stopping
  sales or withdrawing eligibility during payment yields the M9 disposition
  and preserves refund and settlement paths for outstanding liabilities.
- Demonstrate the critical buyer, seller and support operations in the admitted UI
  locales, including discovery, checkout and return, session entry and recovery.
  Capture keyboard, focus and assistive-technology evidence and the applicable
  browser checks under [Accessibility Standards](../standards/16-accessibility.md)
  and [ADR-0027](../decisions/0027-frontend-i18n.md). Include narrow reflow,
  a mobile browser, interrupted sign-in, hold timeout, payment return and
  recovery states. Each participant can finish or safely resume the task
  through the actual provider flow or its approved alternative within the
  M10 accessibility and support conditions.
- For each admitted seller type, provider and processing purpose, the release
  matches the market and data-use approvals under M1 and M5. An unqualified
  combination stays closed.

P09a-7 records the launch decision for the tested release. A hold names
the failed check, owner and evidence required for another review. Approval
names the admitted seller paths, learner cohort, operating window and
stop conditions. Verify that the release and configuration still match that
record before admitting the first buyer.

### Live pilot evidence

- Before admitting real sales in P09a-8, verify the applicable
  [Phase 11 launch proofs](phase-11-production-hardening.md#marketplace-pilot-production-readiness)
  and accepted M10/M11 decisions on the release that runs the pilot.
- Verify the first bounded production purchases after activation, including actual
  delivery and settlement. Review discrepancies under the approved support and
  stop-sales policy before opening further admissions under the pilot.

Use the [architecture measurement scope](../architecture/34-course-marketplace-scoping.md#pilot-evidence)
for M11. Specify the eligible population, time window, minimum sample, target,
stop condition, source, owner and review point for each measure before launch.
Define how retries, exclusions, unresolved cases and late reversals are counted.

| Question | How to read the evidence |
|---|---|
| Can sellers start teaching? | Of eligible applicants, count those approved, those with a published offer and a usable slot, and those who delivered a first lesson. Track elapsed time and where applicants stalled by seller type. |
| Can learners find a fit? | Of eligible discovery sessions, count those with a matching bookable slot. Break out no matches, unavailable times, lookup failures and slots lost at selection. Count distinct capacity across listings. |
| Does a choice become a lesson? | Follow selection, hold, checkout, paid order, confirmed booking and verified delivery. Report stage losses. For all paid orders whose original lesson time has passed, show the share delivered by the cutoff. Break out future reschedules, paid but unconfirmed, cancelled, refunded and unresolved cases. |
| Was it useful? | Report voluntary responses about fit alongside the response rate for delivered lessons. Separately measure learners making a second paid booking after first attendance among first attendees with a full follow-up window. Exclude reschedules, payment retries and replacement remedies. |
| Can both sides sustain it? | Reconcile seller amounts due, paid and overdue. Report support effort, cancellations, no-shows, refunds and disputes per paid order and marketplace contribution after the agreed costs. Include failed orders in the cost accounting. |

Separate assisted matches from self-service discovery and direct traffic from
marketplace acquisition. Reconcile counts with the underlying records under M5.
Report each seller path with its sample and missing observations. An undersized
sample or incomplete follow-up leaves the result inconclusive. Scope expansion
requires a positive, explicit decision.

## Risks

- Thin available supply in the same segment and time windows limits actual matches
  and repeat bookings.
- A technically successful lesson can miss the learner's goal. Review lesson fit,
  reasons for complaints and repeat behavior together before expanding supply.
- The platform may be able to take buyer payments while one seller type lacks an
  approved path for onboarding, refund or payout.
- Payment confirmation can arrive after expiry or cancellation. It can also succeed
  when delivery fails. Both cases require attributable recovery.
- A public projection, shared availability or customer support can leak source
  organization or learner data unless each interface minimizes what crosses it.
- Growth in disputes, refunds, acquisition and support can erase contribution even
  if the number of bookings grows.

## Phase Exit Decision

Record the exact outcome in the delivery log. Link each applicable gate and
journey to its evidence, including limits on what the sample supports.

- **Stop or re-scope before launch.** Preserve feasibility findings, the decision and
  the stage actually reached. A new scope returns to its affected gates before
  implementation or activation resumes.
- **Conclude a launched pilot.** Preserve the actual scope, accepted contracts,
  launch and delivery evidence, unresolved liabilities and recovery ownership, and a
  dated decision based on M11. An early operational stop retains these responsibilities.
  Identify what happens to future lessons, how each party receives updates and
  who follows outstanding cases through resolution. For inconclusive evidence,
  specify the missing observation and a bounded follow-up or pause admissions.

Expanding to another segment, seller type, jurisdiction, lesson format or deployment
topology requires positive pilot evidence relevant to the expansion and its own
approved boundaries.
