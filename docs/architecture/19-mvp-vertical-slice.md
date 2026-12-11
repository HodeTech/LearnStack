# MVP Vertical Slice

Use a narrow learner journey to verify the marketplace and a separate tenant
journey to verify the institution-site capabilities.

## Relationship to the Roadmap

Use the [roadmap execution order](../roadmap/README.md#execution-order-after-phase-03)
to choose work. The journeys below describe the evidence to capture when a
capability is handed over. [Proposed Phase 09a](../roadmap/phase-09a-course-marketplace-pilot.md)
assigns the marketplace proof and pilot admission. Each institution phase retains
its completion criteria and provides the corresponding regression evidence.

## Goal

Prove that an eligible seller can deliver a live lesson to a learner who discovers
and pays for it in LearnStack. Separately prove that a tenant can operate its own
education site and learning journey on the same generic foundation.

## Slice

### Marketplace lesson

```mermaid
flowchart LR
    Seller[Admit seller and approve offer] --> Browse[Learner finds offer and available time]
    Browse --> Reserve[Hold a time slot]
    Reserve --> Buy[Pay and confirm reservation]
    Buy --> Attend[Learner and instructor join]
    Attend --> Deliver[Record lesson outcome]
    Deliver --> Settle[Reconcile seller settlement]
```

Admit the seller and publish the offer. The learner discovers it, selects a time,
pays and receives a confirmed booking. Both parties join through the portal.
The delivery outcome and seller settlement are traceable to that purchase. Run it
with each seller path approved for the pilot. Exercise competing reservations,
expired holds, payment without confirmed delivery, cancellation and refund,
wrong-session admission and replayed provider events. The
[Phase 09a proof](../roadmap/phase-09a-course-marketplace-pilot.md#completion-criteria)
and [Phase 11 readiness](../roadmap/phase-11-production-hardening.md#marketplace-pilot-production-readiness)
determine when a real sale is admissible.

### Institution site and course

```mermaid
flowchart LR
    Tenant["Create tenant"] --> Page["Publish landing page"]
    Page --> Course["Publish one course"]
    Course --> Enroll["Manually enroll learner"]
    Enroll --> Lesson["Learner completes lesson"]
    Lesson --> Session["Book live speaking session"]
    Session --> Room["Join in-app classroom"]
    Room --> Attendance["Record attendance"]
```

Publish a branded landing page and course on a tenant host. Enroll a learner in
the published version, complete a lesson, book a session and verify classroom
attendance. The [Phase 10 showcase](../roadmap/phase-10-english-learning-mvp.md)
uses tenant-authored placement scoring, taxonomy, content and completion rules.
The English school and yoga studio exercise equivalent generic paths with
different content and isolated records.

## Included

For the marketplace, the selected offer is a standalone scheduled online
one-to-one lesson, with an approved seller, one reservation, one order, and
recoverable payment, refund and seller settlement. The agreed session admission
checks authorize the learner and instructor who belong to that booking.

For the institution proof:

- One tenant.
- One public landing page.
- One course with one published version.
- One module and a few lessons.
- Manual enrollment.
- Learner portal.
- Instructor availability.
- One-on-one live speaking session.
- In-app classroom via provider adapter.
- Attendance from classroom events.
- Recording metadata and consent model, even if recording is disabled initially.

## Excluded

- Recurring or prepaid marketplace session packages, group-course sales and
  cross-installation fulfillment for the first marketplace pilot.
- Full storefront billing as a prerequisite for the institution validation.
- Full page builder polish.
- Advanced assessment engine.
- AI pronunciation feedback.
- Multi-region classroom operations.

## Why This Matters

The marketplace path tests whether public discovery, private booking, live
delivery and money agree across failures. The institution path tests whether
different tenants can operate their own schools with the same core implementation.

