# Phase 07: Enrollment, Learner Portal, and Progress Tracking

## Goal

Give a learner durable state for structured courses. Learners receive access to a
course version, consume its lessons, and see their progress. Institutions can enroll
learners manually or by invitation, or organize them into cohorts.

This phase consumes the versioned course structure, lesson items and completion
runtime from [Phase 05](phase-05-education-learning-content.md#course-delivery-dependencies),
the identity and membership model from [Phase 03](phase-03-identity-admin.md), the
[shared portal foundation](phase-06-renderer-admin-studio.md#shared-portal-foundation),
and the outbox and background-job infrastructure from [Phase 02b](phase-02b-events-auth.md).

### What Phase 02d did not build

**Current contract impact — 2026-10-04.**
[ADR-0050](../decisions/0050-publication-and-course-content-access.md) separates
publication from inherited course policy. P02d-2 ships the policy, migration and
writers; P02d-4 delivers anonymous-read enforcement.
Restricted courses expose marketing metadata but no anonymous lesson
inventory/body; this phase supplies the first effective learner-access evaluator.
No credentials or absent evaluator may cause public fallback. Check access before
payload/`304` and start protected responses private/no-store before any cache decision.

Worth stating plainly, because a walking skeleton is easy to over-read:

[Phase 02d](phase-02d-walking-skeleton.md) is **anonymous and read-only**. Its API
and trusted server transport are delivered through P02d-5; three product pages
(catalog, course-detail/outline and lesson) are delivered by P02d-6, with
browser/demo proof in P02d-7. There is no learner, enrollment, access grant,
progress row or learner-side write path. The anonymous lesson has no "mark complete"
control.

Manual enrollment, invitation enrollment, lesson progress and resume-learning are
new construction in this phase. The portal shell belongs to
[Phase 06](phase-06-renderer-admin-studio.md); this phase adds its learner screens.
What Phase 07 inherits from 02d is narrow and read-side only: `Course` and
`Lesson` exist (deepened into `CourseVersion`, modules and lesson items by Phase 05),
host-based tenant and organization resolution works end to end, and the public content
path exists to contrast the entitled one against.

**Accepted UI inheritance — 2026-10-09; implemented by P02d-6.**
[ADR-0027](../decisions/0027-frontend-i18n.md) selects exact `next-intl` 4.14.9
and app-local `src/i18n/messages/<locale>/<namespace>.json`. Learner screens add
feature UI namespaces through the Phase 06 portal shell, preserving complete
supported catalogues and checked ICU/callsite coverage. General UI identifiers
remain distinct from backend `lockey_*`; the SDK supplies no translations.

The [P02d-6 package](phase-02d-delivery-log.md#p02d-6-decision-package-2026-10-09)
selects anonymous page/status composition and shared verified public admission.
Its UI fallback changes no content locale or access policy. Its local 307→404 URL
change and HTTP 200 noindex content-failure states do not decide authenticated
portal response behavior. This phase still owns learner access, enrollment and
progress; public page acceptance supplies none of those implementations.

## Scope

### Course enrollment and standalone session boundary

This phase owns version-bound access to course materials and enrollment in a
course or cohort. [Phase 09a](phase-09a-course-marketplace-pilot.md#inputs-and-timing)'s
first standalone session takes the reservation from
[Phase 08b](phase-08b-scheduling.md) and the participant admission contract from
[Phase 08c](phase-08c-classroom.md). Its pilot does not create a placeholder course,
course version, enrollment, or `CourseAccess` for the booking. Session admission
still verifies the user and their authority under Phase 08c's agreed contract.

If a later offer includes a course or cohort, the offer declares what is fulfilled
by enrollment and what is fulfilled by reservation. Enrollment consumes the stable
course version and applies the course-grant attribution below. The offer's owner
and Scheduling agree the live capacity and fulfillment contract before any sale.

### Enrollment

- Enrollment model, bound to a `CourseVersion` so a republished course does not move a
  learner mid-course.
- Manual enrollment (admin grants access directly) — first built here.
- Invitation-based enrollment (the [Phase 03](phase-03-identity-admin.md) invitation
  flow extends to carry a course).
- Readiness for program, course, and cohort access models.
- Enrollment status:
  - Active
  - Suspended
  - Completed
  - Cancelled
- Enrollment source enum is defined exhaustively; only `manual` and `invitation` are
  wired in this phase:
  - `manual` — admin grants directly (here).
  - `invitation` — tenant invitation accepted with a course attached (here).
  - `billing` — a paid order emits an integration event that Enrollment consumes
    ([Phase 09](phase-09-billing-integrations-analytics.md); see § Course access).
  - `integration` — reserved for an accepted external enrollment producer.
    [Phase 09](phase-09-billing-integrations-analytics.md#integrations) prepares
    integration seams. An LTI / xAPI producer needs a separate delivery decision.
  - `bulk_import` — **no phase in this roadmap builds it.** The enum value is reserved
    so that adding a CSV import tool later is a feature, not a migration.

### Cohort

Phase 07 **owns the `Cohort` aggregate**. It is specified in full by
[Domain Model § Enrollment & Access](../architecture/02-domain-model.md), its permission
keys (`enrollment.cohort.read` / `.write` / `.delete`) are already registered against the
Enrollment module in [Permission Standards](../standards/19-permissions.md), and
[Phase 08b](phase-08b-scheduling.md)'s `LiveBooking` binds "a learner **or** a cohort" to
a live session. Without an owning phase that binding references a type nothing builds.
Enrollment is the right owner: the foreign key lives on `Enrollment` (`CohortId`,
nullable), and cohort membership *is* enrollment membership.

Built here:

- `Cohort` aggregate — `[TenantOwned]` and `[OrganizationScoped]`, because a branch runs
  its own cohorts ([ADR-0017](../decisions/0017-tenant-organization-hierarchy.md)). EF
  global query filter plus a Row Level Security policy from the canonical template in
  [Database Standards](../standards/05-database.md), per
  [ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md).
- Many-to-one binding to `CourseVersion`. Many cohorts may share one version on
  different timelines.
- Lifecycle `open → in-progress → completed → archived`.
- `Enrollment.CohortId` nullable — one-off enrollments leave it null and behave exactly
  as they do without cohorts.
- Roster read and a **derived** cohort progress projection over the member enrollments'
  `Progress` records. A projection, not an aggregate: per-cohort progress has no
  independent truth.
- Cancelling a cohort does **not** cascade-cancel its enrollments. That is an operator
  action with its own audit entry; cancelling enrollments individually is the safer
  default.

Named out of scope here, with owners, so nothing about cohorts is homeless either:

| Cohort capability | Owning phase |
|---|---|
| Cohort ↔ live session binding through `LiveBooking` | [Phase 08b](phase-08b-scheduling.md) |
| Cohort classroom rooms and attendance | [Phase 08c](phase-08c-classroom.md) |
| Cohort-level reporting and analytics | [Phase 09](phase-09-billing-integrations-analytics.md) |

Enrollment delivers cohort membership for that branch. The standalone learner
reservation in Phase 08b does not wait for cohort binding.

### Course access

Phase 07 owns the **`CourseAccess` aggregate** and the **enrollment-source grant**
path:

- The `CourseAccess` aggregate (id, tenant, user, scope, source, granted-at, revoked-at).
  Named per [the glossary's *Course Access* entry](../glossary.md) — it is **not** an
  `Entitlement`, whose subject is always a tenant and whose only author is the Hub.
- Source `manual` and `invitation` populated directly by this phase.
- Permissions `enrollment.course_access.read` / `enrollment.course_access.write`
  ([19-permissions.md](../standards/19-permissions.md)).
- Access checks at the lesson-content boundary use `CourseAccess`, not raw enrollment
  state — so paid access (Phase 09) and free access (Phase 07) share one read path.

**Billing-source course access** uses the versioned integration event from
[Phase 09](phase-09-billing-integrations-analytics.md)'s storefront orders. Phase 07
owns the consumer. Before the first paid course-grant consumer is written, agree
durable order and fulfillment attribution with the producer under a Phase 07/09
decision. Coordinate the relevant part of
[Phase 09a M7](phase-09a-course-marketplace-pilot.md#decision-register) if a
marketplace course-grant path is in scope. A storefront-first decision can close
independently, and a later marketplace consumer must reconcile with it. Re-verify
the planned `OrderPaidV1` shape against the accepted answer. Any later marketplace producer
granting course access uses a matching contract or an explicitly versioned
consumer and migration. `source = billing` classifies a grant. The order and
fulfillment attribution distinguishes independent purchases so refund or revocation
removes only the matching justification. Reserve and confirm live capacity under
the selected offer's capacity contract.

**What `CourseAccess` is not.** It is a boolean grant, not a balance. A consumable
allowance — a ten-session credit pack, "three make-up classes per term" — is *stateful
course access*, and the genericity boundary in
[ADR-0018 Amendment (2026-08-08)](../decisions/0018-tenant-driven-customization-model.md)
places it outside tenant customization data: a ledger that is decremented, refunded,
expired and audited cannot be declared by a JSON Schema. No phase in this roadmap builds
one. When a paying tenant needs it, it arrives as a platform feature in a LearnStack
release — its own ADR, built on
[Phase 09](phase-09-billing-integrations-analytics.md)'s billing primitives and
[Phase 08b](phase-08b-scheduling.md)'s booking lifecycle — never as a customization
row.

### Learner Portal

Course screens use the [shared Phase 06 foundation](phase-06-renderer-admin-studio.md#shared-portal-foundation)
under the `(portal)` route group:

- My courses.
- Course overview.
- Lesson player (dispatches to built-in lesson-item players for primitive types and to
  tenant-defined player composites via `TenantLessonItemType` for tenant-defined types).
- Lesson resources.
- Progress summary (driven by `TenantCompletionRule`).
- Profile basics (with optional tenant-defined custom fields via `TenantCustomFieldDef`
  for Membership, stored on `MembershipProfile` per
  [Phase 03 § Tenant Data Ownership](phase-03-identity-admin.md#tenant-data-ownership-dsar-boundary-and-pii-classification)).

Help returning learners resume the right course version. Show the last saved
position, the next required activity and any pending prerequisite. Where a
course requires a live session, link to the applicable booking when that
integration exists. An empty course list must still allow access to separately
authorized [standalone lessons](phase-09a-course-marketplace-pilot.md#checkout-and-aftercare)
in their own context.

### Progress Tracking

Before the first learner-behaviour writer, integrate its records with Phase 03's
DSAR export/erasure workflow and preserve the
[durable-copy prerequisites](../architecture/23-data-protection.md#erasure-authority-and-first-writer-prerequisites).

- Lesson progress.
- Module progress.
- Course progress.
- Completion timestamps.
- Last viewed lesson.
- Resume learning.

**Completion semantics come from the tenant — and the engine that evaluates them is not
built here.** Per
[ADR-0018](../decisions/0018-tenant-driven-customization-model.md), a tenant's
`TenantCompletionRule` decides when a lesson, module, or course is complete. The DSL
engine behind that rule is chosen in **ADR-0025** (open; see
[decisions/README.md § Open ADR Drafts](../decisions/README.md)) and its runtime
evaluator ships in [Phase 05](phase-05-education-learning-content.md).

Phase 07 is a **consumer** of that evaluator: Enrollment hands it the learner's lesson,
module, and attempt state and stores the verdict. It writes no rule-evaluation code of
its own. If it does, the platform has two engines and they will eventually disagree
about whether a learner finished a course.

Until a tenant supplies an override, the built-in default — "all required lessons
complete" — applies. It is a primitive check shipped by Phase 05, not a second engine.

### Learning Events

Recorded as versioned integration events through `IOutbox`:

- Course viewed.
- Lesson started.
- Lesson completed.
- Resource downloaded.
- Course completed.

The `outbox_messages` table ships in [Phase 02a](phase-02a-kernel-tenancy.md); the
dispatcher, retry, dead-letter and inbox guard ship in
[Phase 02b](phase-02b-events-auth.md). Phase 07 declares event types and topics and
builds no dispatch machinery. [Phase 09](phase-09-billing-integrations-analytics.md)
consumes the stream for reporting.

### Access Control

- Separate public course detail from enrolled course content.
- Learners can only access private lesson content for courses they are entitled to. An
  unentitled request returns 404, not 403 — the existence of another tenant's or another
  learner's content is not disclosed.
- Admin and instructor preview capabilities are separate from learner access.
- Preserve [ADR-0050](../decisions/0050-publication-and-course-content-access.md)
  on public routes. Lessons inherit the course policy. For an
  `enrollment_required` course, anonymous readers see eligible marketing
  metadata only. Apply the effective grant evaluator on the protected path.
  When both paths are available, verify that publishing a marketplace
  offer or booking a standalone lesson changes neither the public course
  response nor a learner's grants.

### Isolation and Audit

- `Enrollment`, `CourseAccess`, `Cohort`, and `Progress` are `[TenantOwned]`; `Enrollment`
  and `Cohort` are additionally `[OrganizationScoped]`. Each carries an EF global query
  filter and an RLS policy from the canonical template in
  [Database Standards](../standards/05-database.md).
- Cross-tenant and cross-organization isolation integration tests run as
  `learnstack_app`, the non-owning application role — a test that runs as the table owner
  passes even when every policy is inert.
- Baseline MUST-audit coverage applies: enrollment created / suspended / cancelled /
  completed, and course access granted / revoked
  ([18-audit-coverage.md](../standards/18-audit-coverage.md)). Per
  [ADR-0033](../decisions/0033-audit-durability-model.md) those rows are durable intent
  written inside the same transaction as the business change. A
  granted course access whose
  audit row was silently dropped is precisely the failure ADR-0033 exists to prevent.

## Deliverables

- `LearnStack.Modules.Enrollment` scaffolded — `{Domain, Application, Application.Contracts, Infrastructure}`,
  its `IModule` registration, `docs/modules/enrollment/audit.md`, and its
  permission-catalogue rows. Per
  [architecture 03](../architecture/03-module-boundaries.md) this module covers enrollment
  **and** progress; there is no separate `Progress` assembly.
- Enrollment API with manual and invitation sources, bound to `CourseVersion`.
- `Cohort` aggregate, roster, lifecycle, and derived cohort progress projection.
- `CourseAccess` aggregate with an attributable paid course-grant consumer
  contract, agreed with [Phase 09](phase-09-billing-integrations-analytics.md)
  before its first use.
- Learner portal MVP under the `(portal)` route group.
- Lesson player MVP dispatching built-in and tenant-defined item types.
- Progress tracking evaluated through the Phase 05 completion-rule runtime.
- Learning event recording through the outbox.
- Isolation integration tests for every new tenant-owned aggregate, running as
  `learnstack_app`.

## Completion Criteria

- An admin can enroll a user in a course manually, and an invited user lands enrolled
  after accepting.
- Publishing a new course version preserves an existing enrollment's reference and
  effective access to its original version under the agreed access policy.
- A learner sees their courses, resumes after an interruption and completes a
  lesson. When both paths are active, book a standalone lesson and a course
  session with the same instructor. Only the course-linked evidence can count
  toward the course rule. Cancelling either leaves the other path intact.
- Course progress is calculated by evaluating the tenant's active
  `TenantCompletionRule` through the shared evaluator.
- Both seed tenants exercise this path, and the English school's completion rule differs
  in shape from the yoga studio's — the same code path produces two different verdicts
  from two different rows.
- A cohort with at least two enrolled learners exists, its derived progress reads
  correctly, and it is bindable by id — so [Phase 08b](phase-08b-scheduling.md)'s
  `LiveBooking` has a real type to reference.
- An unentitled user requesting private lesson content receives 404.
- Cross-tenant and cross-organization isolation tests covering `Enrollment`,
  `CourseAccess`, `Cohort`, and `Progress` are green under `learnstack_app`.
- MUST-class audit entries for enrollment and course-access operations are present and
  committed with their business transaction.
- Learning events reach a consumer through the outbox at least once, idempotently.

## Risks

- **Confusing access with fulfillment.** Enrollment applies the course-grant
  contract. Scheduling confirms the session reservation. The attributed commerce
  event records the reason for each action while the delivery owner records its outcome.
- **Storing progress only as frontend state.** Progress that lives
  in the browser is lost
  on a device change and cannot drive a completion rule or a report.
- **Leaving lesson content access control to the public renderer.** The renderer mirrors
  authorization; the API enforces it. A content endpoint that trusts the caller's route
  group is a data leak waiting for a direct `curl`.
- **Failing to define the `CourseVersion` ↔ enrollment relationship clearly.** An
  enrollment bound to `Course` rather than `CourseVersion` silently changes what a
  learner is enrolled in the next time the course is republished.
- **Reimplementing completion logic locally.** The tempting shortcut is a small
  `if (allLessonsComplete)` in Progress while waiting for the Phase 05 evaluator. It
  works, it ships, and it becomes the second engine nobody remembers to delete.
- **Cohort growing into a scheduling feature.** Cohorts hold membership.
  [Phase 08b](phase-08b-scheduling.md) owns individual session times and capacity,
  and Phase 08c owns attendance. A later cohort offer needs its own accepted
  relationship between cohort places and session capacity.

## Phase Exit Decision

Phase 07 closes its course learner scope after all the following proofs pass.

- A learner on either seed tenant can be enrolled manually and by invitation, open
  the portal, complete a lesson, and see progress computed by that tenant's own
  `TenantCompletionRule` through the Phase 05 evaluator.
- An unentitled request for private lesson content returns 404. A cohort with real
  members exposes the correct derived progress read.
- The isolation suite covering `Enrollment`, `CourseAccess`, `Cohort`, and
  `Progress` is green under `learnstack_app`. MUST-class audit rows commit with their
  business transactions.

ADR-0025 and the Phase 05 evaluator remain mandatory for course completion.
[Phase 08a](phase-08a-assessment-notifications.md)'s shared notification work and
the [standalone session path](#course-enrollment-and-standalone-session-boundary)
can proceed on their own dependencies.
