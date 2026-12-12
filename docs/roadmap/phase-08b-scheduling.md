# Phase 08b: Scheduling and Booking

## Goal

Build instructor availability, reservations, live session lifecycle and session
materials. Deliver the standalone one-to-one booking path first for
[Phase 09a](phase-09a-course-marketplace-pilot.md) and keep the same scheduling
boundary for independently branded sites and course-linked sessions.

This phase was originally part of a combined "08B: Scheduling and In-App Classroom". It
was split to reduce the load of a single phase (10 domain types, two largely independent
subsystems) and to keep classroom integration risk isolated.

[Phase 08c](phase-08c-classroom.md) follows and delivers the in-app classroom that
consumes the scheduling primitives built here.

Scheduling uses the Hangfire job host, tenant-aware job activator and outbox
from [Phase 02b](phase-02b-events-auth.md). Its booking notifications depend on
[Phase 08a's booking notification handoff](phase-08a-assessment-notifications.md#booking-notification-readiness).
Course and cohort links consume the applicable [Phase 07](phase-07-enrollment-learner-portal.md)
contracts when that offer type is enabled.

## Scope

### Scheduling

- Instructor availability — recurring and one-off teaching windows.
- `LiveSession` aggregate — scheduled live event with time, capacity, role mix, session
  timezone, and lifecycle (`scheduled → opened → in-progress → ended → archived`).
- `LiveBooking` — reservation that ties a learner or cohort to a session; statuses
  (`pending`, `confirmed`, `cancelled`, `no_show`).
- Group and one-on-one readiness.
- Cancellation and reschedule semantics; conflict detection.
- Session capacity enforcement.
- Session material attachment — files, links, or content entries surfaced inside the
  classroom (rendered in [Phase 08c](phase-08c-classroom.md)).

### Standalone session booking readiness

- An approved offer can sell one scheduled session for the specified instructor, time,
  duration and seller. Validate time zone and daylight-saving transitions when publishing
  availability. Preserve the booked instant and the time zone needed to display and explain
  it. The booking binds the learner, instructor and session from authoritative records.
- Under [Phase 09a's live product and commerce decisions](phase-09a-course-marketplace-pilot.md#decision-register),
  prove a bounded hold, expiry and confirmation against one reservation authority.
  Marketplace and branded-site writers use that authority when offering the same slot.
  Prove that overlapping holds or confirmations for the same instructor cannot commit
  where the instructor offers time in more than one selling context. Before activation,
  either qualify that cross-context conflict contract or bind each pilot instructor's
  availability to one authoritative scheduling context. Conflict decisions disclose
  availability and booking outcomes within scope. Private schedules and rosters remain
  within their original tenant and organization policies.
- M2 sets the bounded occupancy rule for concurrent holds per admitted buyer and
  the point where expired holds cease to count. Enforce it at the authoritative
  reservation boundary across concurrent requests and distinct operation keys.
- Approve the reservation and payment handoff before its first writer. Use durable
  references and idempotent transitions. Payment calls run outside the reservation
  transaction. Before checkout exists, use controlled confirmation and timeout
  inputs through the accepted booking boundary to prove last-slot races,
  stale/duplicate confirmations, expiry, cancellation and rescheduling. P09a-3
  repeats the applicable cases through the provider integration, including expiry
  during payment. Phase 09a owns the customer remedy when a successful payment
  cannot be fulfilled, including the resulting release or refund.
- Confirmations, changes, cancellations and reminders pass through the
  [booking notification handoff](phase-08a-assessment-notifications.md#booking-notification-readiness).
  A standalone booking can be proved with no course or cohort attached. Before an exposed
  booking writer, the owning decision also names the exact seller delivery scope, eligible
  learner and instructor, authorization and audit contracts.

Before the first person-referencing booking or availability writer, classify the
stored references and register the participant and locator under
[ADR-0107 § 1](../decisions/0107-data-request-fulfillment-and-account-closure.md#1-participants).
Decide export, erasure and retained reconciliation evidence at that writer. Use
the accepted lifecycle for cancelling or reconciling a reservation or paid booking.

### Notifications Wiring

Live-session notifications ride the notification engine built in
[Phase 08a](phase-08a-assessment-notifications.md) — dispatch orchestration, channel
adapters, delivery status and `TenantTemplateLibrary` template resolution all come from
there — and run on the Hangfire background-job host wired in
[Phase 02b](phase-02b-events-auth.md), which is also what carries tenant context into
the scheduled reminder jobs. This phase contributes only the trigger points and the
template keys; it builds no dispatch machinery of its own.

- Booking confirmation.
- Session reminder (24h, 1h).
- Cancellation / rescheduling notice.
- Instructor-side booking digest.

No-show notifications and attendance-derived notifications wait until
[Phase 08c](phase-08c-classroom.md) populates the actual attendance.

### Domain Concepts Delivered Here

- `InstructorAvailability`
- `LiveSession`
- `LiveSessionParticipant`
- `LiveBooking`
- `LiveSessionMaterial`

The classroom-runtime concepts (`LiveRoom`, `LiveRoomProvider`, `LiveRoomToken`,
`LiveAttendance`, `LiveRecording`, `LiveSessionEvent`) land in
[Phase 08c](phase-08c-classroom.md).

The delivery records behind these concepts are `[TenantOwned]` and
`[OrganizationScoped]` — a seller schedules in the approved delivery scope. Any
cross-context reservation or conflict mechanism needs an explicit owner, authority and
data-minimization decision before its first reader or writer. Delivery records carry an
EF global query filter and a Row Level Security policy built from
the canonical template in [Database Standards](../standards/05-database.md), per
[ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md).

## Deliverables

- `LearnStack.Modules.Scheduling` scaffolded — `{Domain, Application,
  Application.Contracts, Infrastructure}`, its `IModule` registration,
  `docs/modules/scheduling/audit.md`, and its permission-catalogue rows.
- Scheduling API.
- Booking flow end to end (admin / learner / instructor).
- Session material attachment.
- Notifications wired through [Phase 08a](phase-08a-assessment-notifications.md) for
  booking lifecycle events.
- Tenant timezone handling for session times.

## Completion Criteria

- Instructor availability can be defined.
- A learner or admin can create a session booking; conflicts and capacity are enforced.
- Sessions move through their lifecycle on schedule (`opened` at start time, `ended` at
  scheduled end or explicit close).
- Booking-related notifications dispatch via the
  [Phase 08a](phase-08a-assessment-notifications.md) engine, on
  [Phase 02b](phase-02b-events-auth.md) Hangfire jobs that carry tenant context into the
  reminder schedule.
- Sessions render correctly in the admin studio schedule view (without classroom
  controls — those come in [Phase 08c](phase-08c-classroom.md)).

## Risks

**Job contract prerequisite.** The runtime under ADR-0047 and the P02b-4 package
provides immediate/delayed submission and execution cancellation. Before
reminder/lifecycle writers,
this phase must define a tenant/org-scoped logical occurrence key and revision,
transactional deduplication/replacement and a stale/cancelled-intent no-op guard.
Pin cancel-versus-send behavior explicitly; a notice already sent cannot be
recalled. Phase 08a owns provider/dispatch idempotency, while this phase owns
booking/reminder occurrence semantics. See the
[ADR-0047 workload envelope](../decisions/0047-transactional-background-job-runtime.md#workload-envelope-and-first-consumer-obligations).
The accepted H1 runtime exposes no generic Cancel/Reschedule API; this phase
still owes its domain cancellation/replacement contract.

- Building scheduling as a general-purpose calendar product instead of a focused
  live-session scheduler.
- Coupling scheduling to the live-classroom runtime. Classroom uses the stable
  session id and the admitted participant/booking read contract described below.
- Timezone handling sloppiness — instructor availability windows have a timezone;
  sessions store UTC + the host's timezone at booking time.

## Phase Exit Decision

The [standalone booking handoff](#standalone-session-booking-readiness) supplies the
reservation and lifecycle evidence consumed by [Phase 08c](phase-08c-classroom.md)
and [Phase 09a](phase-09a-course-marketplace-pilot.md). Full Phase 08b exit also requires
the scheduling API and administrative view, the course/cohort and materials paths in
scope, and cross-tenant and cross-organization isolation tests under `learnstack_app`.

The classroom resolves the `LiveSession` by id through the accepted application
boundary. Admission consumes authoritative participant and booking facts through that
boundary. Scheduling retains ownership of its state and storage.
