# Phase 08a: Assessment, Notifications, and Background Jobs

## Goal

Deliver the transactional email engine used by bookings, and the assessment capabilities
used by structured learning. The booking notification proof is the early handoff to
[Phase 08b](phase-08b-scheduling.md). Assessment consumes the course and rule contracts
from [Phase 05](phase-05-education-learning-content.md) and the applicable learner-access
contracts from [Phase 07](phase-07-enrollment-learner-portal.md).

### What this phase does not own

These mechanisms are routinely mis-attributed to this phase. Stated once, here, so no
reader and no later phase has to guess:

| Mechanism | Owning phase | What Phase 08a adds |
|---|---|---|
| Outbox table and ambient transaction foundation | [Phase 02a](phase-02a-kernel-tenancy.md) | Nothing |
| Immediate outbox enqueue, producer guard and transaction-owner completion under ADR-0057 | [Phase 02b](phase-02b-events-auth.md) | Event production through the existing contract |
| Outbox dispatcher — polling, retry, backoff, dead-letter, inbox guard, `IEventBus` transport | [Phase 02b](phase-02b-events-auth.md) | Event types, topics, and idempotent consumers |
| Background jobs — typed scheduling, host/storage, restored authority, retry/audit, external/capacity/recurrence foundation under Accepted ADR-0047 | [Phase 02b](phase-02b-events-auth.md) | Job/provider definitions and declared queue/profile assignments |
| Scoring / completion DSL engine — ADR-0025, sandbox, evaluator | [Phase 05](phase-05-education-learning-content.md) | Callers, answer maps, and result-band projection |

Phase 08a writes **no** dispatcher, **no** job host, and **no** expression evaluator. If
it does, each of those has two implementations that will drift apart, and the second one
is invisible until it disagrees with the first in production.

## Scope

### Assessment

- Assessment model.
- Question bank.
- Question model.
- Supported question types:
  - Single choice
  - Multiple choice
  - True/false
  - Short answer placeholder
  - Ordering placeholder
  - Matching placeholder
- Attempt.
- Attempt answer.
- Score.
- Pass/fail rule.
- Result visibility.

`Assessment`, `QuestionBank`, and `Attempt` are `[TenantOwned]`; `Assessment` is
additionally `[OrganizationScoped]` where a branch runs its own question set. Each
carries an EF global query filter and a Row Level Security policy from the canonical
template in [Database Standards](../standards/05-database.md), per
[ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md). Attempt
graded and score published are baseline MUST-audit operations
([18-audit-coverage.md](../standards/18-audit-coverage.md)), written as durable intent
inside the grading transaction per
[ADR-0033](../decisions/0033-audit-durability-model.md).

### Placement Test Readiness

The core remains generic per
[ADR-0018](../decisions/0018-tenant-driven-customization-model.md).

Core provides:

- Assessment, attempt, attempt-answer, score primitives.
- Attempt lifecycle (started → in-progress → submitted → graded → published).
- A **scoring path** that hands an attempt's answer map to the `TenantScoringRule`
  evaluator and stores the structured result.
- Result-band → recommendation projection (a band `{min, max} → level_key` mapping that
  resolves against the tenant's `TenantLevelTaxonomy`).

**The evaluator is not built here.** The DSL engine behind `TenantScoringRule` is chosen
in **ADR-0025** (open; see
[decisions/README.md § Open ADR Drafts](../decisions/README.md)) and its sandboxed
runtime ships in [Phase 05](phase-05-education-learning-content.md) before the first
assessment caller, because `TenantCompletionRule` needs the same engine. Rule bodies are stored as
opaque `text` with a `dialect` discriminator — the shape fixed in
[Phase 02a Packet 8](phase-02a-kernel-tenancy.md) and materialised as tables in
[Phase 05](phase-05-education-learning-content.md), precisely so the engine choice did
not have to precede the schema.

Phase 08a is a **consumer**: it supplies the answer map, invokes the evaluator, and
projects the result onto a level recommendation. Built-in primitive operators (sum,
weighted sum, threshold band, lookup table) are part of the Phase 05 engine's operator
set, not a parallel implementation in Assessment.

The **English tenant** ([Phase 10](phase-10-english-learning-mvp.md)) ships its placement
test as:

- A `TenantScoringRule` row that weights grammar / vocabulary / listening / speaking
  sections and emits a CEFR level recommendation.
- A `TenantLevelTaxonomy` row declaring CEFR (A1, A2, B1, B2, C1, C2).
- A `TenantContentType` for `speaking-prompt`, `vocabulary-card`, `grammar-topic` question
  content.

The **yoga tenant** seeded in [Phase 02a Packet 7](phase-02a-kernel-tenancy.md) ships the
same kind of placement test with completely different data (sections: balance /
flexibility / breath; result band → difficulty recommendation) — **same code path,
different `TenantScoringRule` and `TenantLevelTaxonomy` rows**. Both tenants exist by
this phase, so the claim is testable here rather than asserted.

### Notification Templates — `TenantTemplateLibrary`

`TenantTemplateLibrary` lands in this phase. It was scaffolded with the other
customization aggregates in [Phase 02a](phase-02a-kernel-tenancy.md)'s original plan and
re-homed to its consumer: the notification dispatcher is the only thing that reads it,
and an unread template store is a schema nobody validates.

- Owned by `LearnStack.Modules.Customization`, consistent with every other
  `Tenant*` aggregate ([32-tenant-customization-model.md](../architecture/32-tenant-customization-model.md)).
- Keyed by `(tenant_id, template_key, channel, locale)` with an optional
  per-organization override row that resolves ahead of the tenant default — a branch may
  sign its own reminders.
- Body and subject authored in Liquid / Handlebars; the dispatcher renders against the
  dispatch context.
- `[TenantOwned]` with query filter and RLS policy from the canonical template.
- Template created / updated / deleted is a baseline MUST-audit operation with both
  `before` and `after` snapshots ([18-audit-coverage.md](../standards/18-audit-coverage.md)) —
  a template is the text a learner receives, and changing it silently is a support
  incident.
- Resolution falls back locale → tenant default locale → built-in
  platform template, so a
  missing translation degrades to a delivered message rather than a dropped one.
- The Studio editor for this aggregate ships **here**, built on the shared customization
  editor components [Phase 06](phase-06-renderer-admin-studio.md) consolidates. The
  [Admin Studio screen ownership table](phase-06-renderer-admin-studio.md) is the single
  ownership record and assigns this screen to this phase — which is also the phase that
  first creates the aggregate, its migration, its policy and its audit coverage. A
  Phase 06 editor would target a table with no migration behind it.

### Notifications

This phase owns the full engine and template-driven channel orchestration.
[Phase 03 G8](phase-03-identity-admin.md#the-decision-register) owns the earlier
usable bounded invitation delivery and its privacy/idempotency/recovery contract.
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md) selects
the minimum automatic SMTP/job/encrypted-custody slice for that first consumer.
This phase integrates that boundary instead of introducing a competing sender or
retry policy; P03-4 does not assume the full engine is already running.

- Notification dispatch orchestration in the Notifications module.
- Channels: email wired through the `IEmailProvider` adapter
  ([06-extension-model.md](../architecture/06-extension-model.md)); SMS, WhatsApp, and
  in-app are placeholders behind the same port shape.
- Notification preference per user, respected before dispatch.
- Dispatch runs as a Hangfire job on the host wired in
  [Phase 02b](phase-02b-events-auth.md) — this phase defines the job, its declared
  queue/profile assignment and provider-failure translation, inheriting the runner's
  retry budgets rather than introducing a second policy.
- Delivery status, with failures visible rather than swallowed.
- Template resolution via `TenantTemplateLibrary`, above.

### Notification Use Cases

- Invitation sent.
- Course enrollment.
- Lesson reminder.
- Assessment completed.
- Live session reminder trigger points prepared for
  [Phase 08b](phase-08b-scheduling.md), which supplies the events and template keys.

For tenant-scoped use cases the producing module enqueues an integration event
in the outbox. Notifications consumes it. A central marketplace notification
needs the appropriate authority described below.
Keycloak retains password reset and verification delivery under
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md#current-provider-email-and-verification).
The transport claims the shared inbox before constructing consumers, under
[Phase 02b](phase-02b-events-auth.md). That deduplicates event handling; provider
idempotency/reconciliation must separately prevent duplicate external delivery.

### Booking notification readiness

Qualify one booking-shaped transactional email end to end on the Phase 02b
infrastructure: a scoped event reaches the durable consumer, the accepted locale and
template resolve, and the job calls the provider with a stable operation identity.
Demonstrate restored authority and observable retry or terminal failure. Redelivery
of a known successful submission reproduces the receipt. Prove separately that a
missing SMTP final reply is quarantined and triggers no second send without positive
evidence, under [ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md#confined-external-provider-source).
Show submission acceptance separately from inbox delivery. Use a scoped integration
fixture until
[Phase 08b](phase-08b-scheduling.md#notifications-wiring) owns the real producer.

This handoff supplies the email, template resolution, and delivery-status path.
Phase 08b adds confirmation, reminder, change and cancellation producers and verifies
replacement and stale-occurrence behavior. Assessment, additional channels and the full
template authoring UI are separate Phase 08a deliverables. Any centrally branded or
platform-originated marketplace notice needs [Phase 09a's accepted purpose, recipient
and sender scope](phase-09a-course-marketplace-pilot.md#decision-register) before its
producer. A platform-host request alone confers no access to a seller's templates or
learner data.

Before the first marketplace notice, agree the sender, verified recipient,
language, time zone, owning event and delivery failure route for each message.
Phase 08b owns the booking schedule. Phase 09a owns order, support and seller
status. For a paid booking, coordinate the receipt and confirmation so neither
claims an unconfirmed slot. A tenant-authored template cannot override the
marketplace price, remedy or support destination. For work outside tenant scope,
apply the [central work decision](../architecture/34-course-marketplace-scoping.md#financial-and-commercial-contract)
before introducing an event or job.

With the real producers, exercise a booking made inside the reminder window,
a time change across zones, instructor reassignment, cancellation and closure
between scheduling and dispatch. Check current occurrence, recipient authority
and eligibility at the agreed send boundary. Ensure a stale notice directs
the recipient to current, reauthorized details. Prove the affected parties can
still find the next action in the portal after delayed, failed or uncertain
email delivery. Keep private feedback and room credentials out of messages.

Before the first person-referencing notification writer, register its participant
and locator and classify delivery receipts, recipient references and retained copies
under [ADR-0107 § 1](../decisions/0107-data-request-fulfillment-and-account-closure.md#1-participants).
The first notification decision also owns the applicable restriction and objection
handling under [ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md#context)
and [Data Protection](../architecture/23-data-protection.md#right-to-restriction-of-processing).
Distinguish transactional notices from marketing and record which restrictions and
preferences each consumer enforces before enqueue and send.

### Background Jobs

The inherited runtime uses stock Hangfire wakeups with LearnStack-owned
submission, retries/audit, external
stages, capacity and recurrence/fan-out under
[ADR-0047](../decisions/0047-transactional-background-job-runtime.md).
This phase supplies notification/expiry
definitions and chooses declared queues/profiles, not a second retry policy or
activator. Provider sends require stable logical-operation idempotency and known
effect reconciliation; inbox/event dedup alone cannot prove an email was sent once.
The accepted typed job obligations replace the old payload/base-class spellings;
the inherited runtime enforces them.

Additions to the existing host, not a new one:

- Notification dispatch job.
- Attempt-expiry job for abandoned attempts.
- Job definitions inheriting P02b-4 retry budgets and audited dead-letter state.
- Job observability: queue depth, execution duration, and failure counts surfaced
  through the existing OpenTelemetry pipeline.

Typed transactional submission, exact tenant/org restoration, profile/capacity
admission and the replacement BackgroundJob_* obligations are accepted by
[P02b-4](phase-02b-delivery-log.md#p02b-4-decision-package-2026-10-15).
Their implementation/proofs are recorded in the
[P02b-4 merge closeout](phase-02b-delivery-log.md#p02b-4-merge-and-closeout-2026-10-19);
this phase consumes that foundation and adds no runner.

## Deliverables

- `LearnStack.Modules.Assessment` and `LearnStack.Modules.Notifications` scaffolded —
  each with `{Domain, Application, Application.Contracts, Infrastructure}`, its
  composition-root registration, its `docs/modules/<module>/audit.md`, and its
  permission-catalogue rows.
- Assessment MVP: assessments, question bank, attempts, grading, result visibility.
- Placement-test path scored through the Phase 05 `TenantScoringRule` evaluator, with the
  result-band → level projection.
- `TenantTemplateLibrary` aggregate, migration, RLS policy, resolution order, and audit
  coverage.
- `TenantTemplateLibrary` Studio editor: per-channel, per-locale template authoring, the
  per-organization override row, and a render preview against a sample dispatch context.
- Notification engine MVP with the `IEmailProvider` adapter wired and other channels
  behind the port.
- Integration-event consumers for the notification use cases, idempotent via the inbox
  guard.
- Notification dispatch and attempt-expiry jobs on the Phase 02b Hangfire host.

## Completion Criteria

- An admin can create a quiz; a learner can complete an attempt and view the result.
- A placement-test attempt scores through a `TenantScoringRule` row and yields a level
  recommendation from the tenant's own `TenantLevelTaxonomy`.
- Both seed tenants run a placement test whose sections, bands, and recommended levels
  differ in shape, with no branch on tenant identity anywhere in the Assessment module.
- At least one email flow is driven end to end by a `TenantTemplateLibrary` template,
  including the per-organization override and the locale fallback.
- A tenant admin creates and edits a notification template in the Admin Studio,
  including a per-organization override, with no code change.
- Redelivery after a known accepted provider submission produces one submission
  receipt and no second send. An unknown submission outcome remains visible and
  does not trigger an automatic resend.
- Background jobs preserve tenant context; retry and failure behaviour is observable in
  metrics and logs.
- MUST-class audit entries exist for attempt graded, score published, and template
  changed, committed with their business transactions.

## Risks

- **Building a full assessment engine too early.** The MVP question types are the closed
  set above; short answer, ordering, and matching stay placeholders until a tenant needs
  them.
- **Hardcoding notification providers into core logic.** Every channel goes through its
  port; the Notifications module must not import a provider SDK type.
- **Putting a domain-specific placement-test rule (CEFR mapping, asana difficulty,
  kyu/dan progression, …) into the core Assessment module.** All such rules live as
  `TenantScoringRule` rows. The architecture test
  `Core_Modules_HaveNo_DomainSpecific_Names` enforces it.
- **Re-implementing the scoring evaluator locally.** The likely trigger is a Phase 05
  evaluator that lacks one operator this phase wants. The fix is an operator added to
  the Phase 05 engine, not an expression parser in Assessment.
- **Rebuilding the dispatcher or the job host.** Both exist from Phase 02b. A "small
  local scheduler" for reminder emails is the classic version of this mistake, and it
  loses tenant context the first time it runs unattended.
- **Templates treated as configuration rather than content.** A template is user-visible
  text with a locale and an audit trail; editing it in a config file bypasses both.
- **Running background jobs without tenant context.** Mitigated by Phase 02b's
  trusted typed submission and `JobExecutor` restoration from the authoritative
  row. This phase's definitions use that runtime
  ([ADR-0047](../decisions/0047-transactional-background-job-runtime.md)).

## Phase Exit Decision

Phase 08a closes when its assessment, template and delivery completion criteria are
proven. The [booking notification handoff](#booking-notification-readiness) gates Phase
08b's booking notification integration and can close before the assessment track.
