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
  duration and seller. Validate time zone and daylight-saving transitions
  when publishing availability. Preserve the booked instant and the time
  zone needed to display and explain
  it. The booking binds the learner, instructor and session from authoritative records.
- Let the instructor preview a week as a learner would see it, set exceptions
  and close new availability. Under M2, decide lead time, booking horizon,
  preparation buffers, the learner overlap policy and how to handle ambiguous
  or missing local times. Test exact boundaries, partial overlaps and a
  daylight-saving change. Expose the next suitable slot and the selected day's
  times through the approved availability read. Distinguish no openings from
  an unavailable calendar. A calendar edit preserves confirmed obligations.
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
  stale/duplicate confirmations, expiry, cancellation and rescheduling. P09a-4
  repeats the reservation cases through checkout, including expiry during
  payment. P09a-5 verifies later changes. Phase 09a owns the customer remedy
  when a successful payment cannot be fulfilled, including the resulting
  release or refund.
- From the booking, show each party the permitted changes, cutoff in local
  time and consequences before confirmation. For a reschedule, preserve the
  original reservation until the replacement is secured. Prove that losing
  the new slot, a duplicate request or concurrent cancellation leaves one
  explainable outcome. Release obsolete capacity, retire superseded admission
  and reminders, and link the change to the original order where one exists.
  Exercise seller cancellation and a proposed instructor change under M2/M8.
  Require explicit learner agreement to a replacement or follow the
  approved remedy.
- Confirmations, changes, cancellations and reminders pass through the
  [booking notification handoff](phase-08a-assessment-notifications.md#booking-notification-readiness).
- Prove a standalone booking without a course or cohort. Before the first
  availability or booking writer, name the delivery scope, eligible participants,
  authorization and audit contracts for each seller type. Return any unsupported
  scope to the [pilot brief](phase-09a-course-marketplace-pilot.md#pilot-brief).

Before the first person-referencing booking or availability writer, classify the
stored references and register the participant and locator under
[ADR-0107 § 1](../decisions/0107-data-request-fulfillment-and-account-closure.md#1-participants).
Decide export, erasure and retained reconciliation evidence at that writer. Use
the accepted lifecycle for cancelling or reconciling a reservation or paid booking.

### Notifications Wiring

[Phase 08a](phase-08a-assessment-notifications.md#booking-notification-readiness)
owns dispatch, channel adapters, delivery status and template resolution.
Scheduling supplies the triggers, template keys and occurrence lifecycle.
Tenant reminders use the scoped [Phase 02b](phase-02b-events-auth.md) job
host. Verify the approved sender and scope separately for marketplace notices.

- Booking confirmation.
- Session reminders (24h, 1h) for occurrences still in the future.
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

- A recurring window, one-off exception and daylight-saving transition
  produce the slots selected by M2 in both instructor preview and learner
  search. Closing availability removes unbooked times and preserves confirmed
  reservations. Calendar failure is distinguishable from no openings.
- An authorized learner or administrator can book an available slot.
  Concurrent attempts at the last place yield one confirmation. Overlapping
  instructor bookings, excess holds and stale confirmations cannot increase
  occupancy. Include both channels when they share capacity.
- A failed reschedule preserves the original reservation. A successful one
  leaves one active reservation. Replaying a cancellation releases capacity
  only once and leaves no valid admission for the cancelled slot.
- Controlled clock tests show the session opens at its start, ends at the
  scheduled end or explicit close and cannot reopen through a stale job.
- [Phase 08a](phase-08a-assessment-notifications.md#booking-notification-readiness)
  receives the scoped confirmation, change or cancellation and only reminders
  still due for the current booking revision. A retry cannot revive a
  superseded reminder.
- Studio shows the correct local time, assigned instructor, status and
  remaining capacity after a booking, change or cancellation. The authorized
  course or cohort view resolves its session and attached materials.
- Run tenant and organization isolation tests as `learnstack_app`. A scoped
  actor in another tenant or sibling organization cannot read or mutate
  private availability, bookings, rosters or material links through the API
  or the underlying data path. An authorized control sees the same fixture.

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
