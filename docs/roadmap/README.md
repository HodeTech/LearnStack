# LearnStack Roadmap

LearnStack brings together people who want to learn and people who want to teach.
The first marketplace milestone is a lesson that a learner can find, book, pay
for and attend, and that an instructor or institution can offer and deliver.
Institutions can also run sites under their own brands and domains.
[Platform vision](../architecture/01-platform-vision.md) ·
[Lesson journey](phase-09a-course-marketplace-pilot.md#lesson-journey) ·
[Execution order](#execution-order-after-phase-03) · [Phase index](#phases)

Both product channels use the shared education foundation. Language schools,
yoga studios, music schools and coding bootcamps can shape their own sites,
catalogs and learning workflows through tenant customization data.
[Customization decision](../decisions/0018-tenant-driven-customization-model.md) ·
[Genericity boundary](../architecture/01-platform-vision.md#genericity-boundary)

The [Hub roadmap](https://github.com/HodeTech/LearnStack-Hub/blob/main/docs/roadmap/README.md)
owns control-plane work. The phases here cover LearnStack's side of the boundary
([ADR-0019](../decisions/0019-learnstack-hub.md)).

## Sequencing principle

Two kinds of decision, two treatments — the **one-way-door test** from
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md):

> If I add this six months from now, will I have to touch code that is already written?

**Yes → ship it now.** Tenant and organization isolation, the `outbox_messages` table
and its ownership, strongly-typed identifiers, the localization schema. Adding these
later means touching every query, every migration, every job payload.

**No → ship the port now, the adapter on demand.** Dapr, Kafka, APISIX, Vault, the Hub
integration, signed licence keys, custom-domain TLS automation, `audit_log`
partitioning. Each has a working default implementation, an owning phase and a written
trigger condition, and a port wherever
[ADR-0035 § The gated set](../decisions/0035-demand-gated-infrastructure.md#the-gated-set)
names one. None of them blocks a user-visible artefact.

The second consequence of that principle is **Phase 02d**: a two-tenant vertical slice
that puts a working education site in a browser immediately after the kernel is sound,
rather than five phases later. Genericity is proven continuously from Phase 02d onward,
not deferred to the showcase phase.

## Execution Order After Phase 03

**Next up is [P09a-0, the pilot brief](phase-09a-course-marketplace-pilot.md#pilot-brief).**
This is the product priority. [P04-1](phase-04-cms-media-pages.md#packets-and-decision-gates)
can proceed in parallel on the institution track under its own gates. Neither
entry requires the other packet to finish.
Use the [verified Phase 03 baseline](phase-03-exit-evidence.md#phase-exit-conditions)
to scope the pilot and its dependencies.
Phase 09a and [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
remain Proposed. Contract acceptance and the applicable first-writer gates
control which implementation can start. Resolve
[Phase 03 G20](phase-03-identity-admin.md#the-decision-register) before the
first affected administration-grant change across either track.

The first product milestone is one paid, scheduled, standalone online one-to-one
lesson delivered in LearnStack. The initial planning scope is one seller per
checkout, one market and currency, and one LearnStack-operated SaaS installation.
The pilot targets a curated group of independent instructors and institutions
subject to seller and payment feasibility. [Phase 09a](phase-09a-course-marketplace-pilot.md)
owns the pilot scope, release criteria and stop/go decision.

Read the rows in demonstration order. Prepare the shared work in parallel
as its contracts allow. Follow each link for the owning phase and its proof.

| Step | Work to advance | Evidence to capture |
|---|---|---|
| **1. Validate the match** | [P09a-0](phase-09a-course-marketplace-pilot.md#pilot-brief) tests a learner need against willing instructors, times, prices and delivery feasibility for both seller types. | A worked lesson from choice to payout, the evidence gaps and a recorded proceed, revise or stop decision. Proceed requires accepted ADR-0049 and M1. |
| **2. Publish and compare** | Build [P09a-1 discovery](phase-09a-course-marketplace-pilot.md#learner-discovery) and [P09a-2 seller admission](phase-09a-course-marketplace-pilot.md#seller-workflow) in parallel. Join them in [P09a-3 publication](phase-09a-course-marketplace-pilot.md#publication-and-moderation). Use the [06 portal](phase-06-renderer-admin-studio.md#shared-portal-foundation) for protected screens. | A seller corrects a draft and previews the approved revision. A learner compares offers, recovers from no matches and sees a withdrawal take effect. Use controlled times until Step 3. |
| **3. Reserve and teach** | Connect [08a notices](phase-08a-assessment-notifications.md#booking-notification-readiness), [08b booking](phase-08b-scheduling.md#standalone-session-booking-readiness) and [08c classroom](phase-08c-classroom.md#standalone-session-delivery-readiness) to the offer. | A learner finds a real slot, changes it, then meets the assigned instructor through the approved non-commerce test path. Verify conflicts, scoped admission, revocation and interrupted delivery. |
| **4. Complete a paid journey in testing** | Connect [P09a-4 checkout and P09a-5 delivery](phase-09a-course-marketplace-pilot.md#checkout-and-aftercare) to [P09a-6 financial resolution](phase-09a-course-marketplace-pilot.md#financial-resolution) using the [09 payment capability](phase-09-billing-integrations-analytics.md#marketplace-payment-capability). | For each admitted seller path, prove payment recovery, attendance, help, refunds, seller settlement and a separate second booking. |
| **5. Open the bounded pilot** | [P09a-7 launch review](phase-09a-course-marketplace-pilot.md#pre-live-journey-proof) verifies [11 production readiness](phase-11-production-hardening.md#marketplace-pilot-production-readiness) and M10/M11. Open [P09a-8](phase-09a-course-marketplace-pilot.md#live-pilot-evidence) only with approval for that release. | Reconcile the first purchases and lessons. Use the pilot measures to decide whether to pause, revise or expand. |

**Work that starts earlier than its demonstration**

- In Step 1, map [first consumers](phase-09a-course-marketplace-pilot.md#first-writer-and-activation-order)
  and prepare Phase 11 evidence. Verify [rights](phase-11-production-hardening.md#marketplace-data-rights-readiness)
  before the first applicable real data writer and
  [exposure checks](phase-11-production-hardening.md#first-marketplace-exposure)
  before opening seller intake or public discovery.
- While Step 2 advances, qualify notices and provider operations and prepare
  the scheduling contract. M2 precedes booking-backed offers. A delay in
  commercial integration leaves controlled booking and classroom proofs
  eligible under their own decisions.
- Use the [packet table](phase-09a-course-marketplace-pilot.md#proposed-packets)
  and [M1–M11 register](phase-09a-course-marketplace-pilot.md#decision-register)
  to follow the pilot. Record state in the owning phase's Status block, gate
  answers in its register and dated acceptance and evidence in its delivery
  log. Completing a shared handoff qualifies just that part of its parent phase.

### Continuing tracks

| Outcome | Work order |
|---|---|
| **A full institution site and learning journey** | [04 CMS and media](phase-04-cms-media-pages.md#marketplace-and-institution-site-dependencies) supplies shared authoring contracts to [05 versioned courses and rules](phase-05-education-learning-content.md#course-delivery-dependencies) and published pages to [06 institution-site rendering](phase-06-renderer-admin-studio.md). The course and portal contracts feed [07 access and progress](phase-07-enrollment-learner-portal.md#course-enrollment-and-standalone-session-boundary). The rules feed [08a assessment](phase-08a-assessment-notifications.md), while 07 feeds the course-linked extensions in 08b/08c. Verify them together in [10](phase-10-english-learning-mvp.md). Sample content may be prepared against each earlier handoff. |
| **Institution sales or a broader marketplace offer** | Extend [09](phase-09-billing-integrations-analytics.md) where the institution storefront needs it. A marketplace group or course offer starts from a new [Phase 09a scope decision](phase-09a-course-marketplace-pilot.md#phase-exit-decision), then consumes the applicable 05/07 course and capacity contracts. Choose the next offer from pilot evidence and its delivery obligations. |
| **A broader supported release** | Extend [Phase 11](phase-11-production-hardening.md#phase-exit-decision) to the products, topology and deployment modes claimed for the release. The Hub tracks and individual adapters follow the triggers below. |

## Phases

- [Phase 00: Product Strategy and Architecture Definition](phase-00-product-architecture.md) — **complete**
- [Phase 01: Repository, Tooling, and Local Infrastructure](phase-01-repository-tooling.md) — **complete**
- [Phase 02a: Platform Kernel, Multi-Tenancy, Organization, and Foundation Sockets](phase-02a-kernel-tenancy.md) — **complete** (packets 0–3, 3b and 4–10 shipped)
- [Phase 02d: Two-Tenant Walking Skeleton](phase-02d-walking-skeleton.md) —
  **complete and merged — 2026-10-11** through PR #28. Its Status block links each
  packet's merge closeout; the [individual exit evidence](phase-02d-exit-evidence.md)
  maps each exit criterion to its proof.
- [Phase 02b: Events, Background Jobs, Identity, and Session](phase-02b-events-auth.md)
  — **complete and merged — 2026-10-25**. Its Status block owns packet state and
  links the merge closeout and individual exit evidence.
- [Phase 03: Identity Domain, Authorization, and Admin Foundation](phase-03-identity-admin.md)
  — **complete and merged — 2026-12-12** through PR #49. Its Status block
  links the packet closeouts. The
  [exit evidence](phase-03-exit-evidence.md) maps each condition to its proof.
- [Phase 04: Headless CMS, Page Builder, and Media Library](phase-04-cms-media-pages.md)
  — its Status block owns packet state; its decision register holds the gates each
  packet opens with.
- [Phase 05: Education Catalog and Learning Content](phase-05-education-learning-content.md)
- [Phase 06: Public Site Renderer and Admin Studio](phase-06-renderer-admin-studio.md)
- [Phase 07: Enrollment, Learner Portal, and Progress Tracking](phase-07-enrollment-learner-portal.md)
- [Phase 08a: Assessment, Notifications, and Background Jobs](phase-08a-assessment-notifications.md)
- [Phase 08b: Scheduling and Booking](phase-08b-scheduling.md)
- [Phase 08c: In-App Live Classroom](phase-08c-classroom.md)
- [Phase 09: Billing, Integrations, and Analytics](phase-09-billing-integrations-analytics.md)
- [Phase 09a: Course Marketplace Pilot](phase-09a-course-marketplace-pilot.md)
  — Proposed. Its Status block and M1–M11 register own packet and gate state.
- [Phase 10: Tenant Customization Showcase (online English education)](phase-10-english-learning-mvp.md)
- [Phase 11: Production Hardening, Operations, and Scale](phase-11-production-hardening.md)

**Hub-side tracks.** These phases hold LearnStack's side of the boundary and point at
the Hub repository for the rest:

- [Phase 02c: Hub Integration — LearnStack side](phase-02c-hub-foundation.md)
- [Phase 09b: Hub Billing](phase-09b-hub-billing.md) — pointer; the plan lives in the Hub repository
- [Phase 12: Hub Marketplace](phase-12-hub-marketplace.md) — pointer; post-MVP, optional

> **Identifier note.** Phase identifiers are stable and load-bearing: they appear in
> commit messages, branch names, pull requests, architecture-test registrations, and
> across both repositories. `02d` was added after `02b` and `02c` already existed, so it
> sorts last alphabetically while running **before** them in dependency order.
> Phase 09a planning opens before the rest of the post-03 pilot chain. Use the
> [execution order](#execution-order-after-phase-03) and the dependency map below.

## Marketplace and Institution-Site Boundaries

- Phase 09 owns institution-storefront commerce. Phase 09a owns marketplace learner
  commerce subject to ADR-0049 acceptance. Phase 09b covers Hub software billing.
  Phase 12 covers Hub customization bundles.
- Institution-site scope continues in Phases 04–07, the education/assessment work in
  08a, and the Phase 10 customization showcase. Phase exits and their evidence still
  apply when that track consumes the full phase. The standalone pilot consumes the
  named handoffs in the execution table.
- Course Marketplace listings and public search use the approved public
  projection. Tenant CMS/search and privileged operator search keep their original
  scopes. Published courses, paid course access and booked sessions have distinct
  authorities. [Marketplace architecture](../architecture/34-course-marketplace-scoping.md)

## Phase Dependency Map

The [execution order](#execution-order-after-phase-03) and
[continuing tracks](#continuing-tracks) describe the two diagrams in text.

### Marketplace pilot

The delivered foundation runs **00 → 01 → 02a → 02d → 02b → 03**.
Phase 02c branches from 02b on [demand](#parallel-and-demand-gated-tracks).
The diagram starts at Phase 03 exit. Each arrow represents a handoff.

```mermaid
flowchart TB
    p03[Phase 03 exit] --> plan[P09a-0 pilot brief]
    p03 --> portal[06 protected portal]
    plan --> catalog[P09a-1 to 3 publish and compare]
    portal --> catalog
    plan --> notices[08a booking notices]
    plan --> pay[09 payment capability]
    portal --> booking[08b standalone booking]
    notices --> booking
    booking --> classroom[08c standalone delivery]
    catalog --> match[Rehearse booking and teaching]
    classroom --> match
    match --> sale[P09a-4 to 6 paid journey in testing]
    pay --> sale
    plan --> prep[11 rights and exposure checks]
    prep -.-> catalog
    prep --> readiness[11 pilot production proofs]
    sale --> readiness
    readiness --> launch[P09a-7 launch review]
    launch -->|if approved| pilot[P09a-8 live pilot and decision]
```

- Follow the [execution order](#execution-order-after-phase-03) for the five
  demonstrations. Use controlled reservations to prove the 08c classroom
  independently, then rehearse the full lesson from a published offer.
- Phase 11 checks rights before real personal data enters the affected
  workflow and verifies readiness before seller intake, public discovery
  and sales. Internal fixtures can precede public activation.

### Institution site and course delivery

```mermaid
flowchart TB
    p03[Phase 03 exit] --> portal[06 shared portal]
    p03 --> cms[04 CMS and media]
    cms -->|shared contracts| courses[05 versioned courses]
    cms -->|published page and applicable media| site[06 institution-site expansion]
    courses --> site
    courses --> enrollment[07 enrollment and progress]
    portal --> enrollment
    courses --> assessment[08a assessment]
    enrollment --> assessment
    enrollment --> courseLive[08b/08c course-linked reservations and admission]
    classroom[08b/08c shared booking and classroom] --> courseLive
    site --> showcase[10 full institution showcase]
    enrollment --> showcase
    assessment --> showcase
    courseLive --> showcase
```

- The [institution track](#continuing-tracks) combines the CMS, catalog,
  Studio, enrollment and assessment capabilities in the Phase 10 showcase.
- The live course journey also uses 08b/08c with course-linked reservations
  and admission. Paid storefront checkout adds the applicable Phase 09 work.

## Parallel and Demand-Gated Tracks

| Track | Relationship to the pilot | Trigger |
|---|---|---|
| Phase 02c — Hub Integration | Parallel. Pilot scope may consume its applicable capabilities. | A tenant needs software billing or plan enforcement |
| Institution sites and course delivery | Phases 04–07 and the course/assessment parts of 08a–08c. Phase 10 exercises the full institution journey. | Begin independent packets against their own entry gates. A capability joins the pilot when its selected offer consumes it. |
| Hub repository work (`P02c-*`) | Independent repository, own cadence | See [Hub packets](https://github.com/HodeTech/LearnStack-Hub/blob/main/docs/roadmap/README.md#packets) |
| Phase 09b — Hub Billing | Pointer; the plan lives in the Hub repository | A tenant must be invoiced for LearnStack software |
| Phase 12 — Hub Marketplace | Pointer; post-MVP, optional | Institutions need to share reusable customization data |
| Demand-gated adapters (Dapr, Kafka, APISIX, Vault, licence keys, custom-domain TLS, `audit_log` partitioning) | Land in Phase 11 unless their trigger fires earlier | Per the table in [ADR-0035](../decisions/0035-demand-gated-infrastructure.md) |

A demand-gated item is not "deferred". It has a working default implementation,
an owning phase and a trigger condition, all written down, and a port wherever
[ADR-0035 § The gated set](../decisions/0035-demand-gated-infrastructure.md#the-gated-set)
names one. If a trigger fires early, the item moves to the phase where it fired and
ADR-0035's table is amended.

## Roadmap Logic

The first goal is a platform core that is **correct where correctness is expensive to
retrofit**, and **thin where it is not**:

- The tenant + organization + domain model is correct from the beginning
  ([ADR-0017](../decisions/0017-tenant-organization-hierarchy.md)), and its Row Level
  Security implementation is the corrected template in
  [ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md) —
  one `AND`-ed policy, `FORCE ROW LEVEL SECURITY`, an explicit `WITH CHECK`, and a
  non-owning application role. Isolation tests run as that role, because a test that
  runs as the owner passes even when every policy is inert.
- MUST-class audit is durable from the first command
  ([ADR-0033](../decisions/0033-audit-durability-model.md)). Audit correctness cannot be
  added later; audit *scale* can, and is.
- Module boundaries stay clear; architecture tests enforce them from Phase 02a,
  including `Core_Modules_HaveNo_DomainSpecific_Names`, which keeps every name the
  platform ships free of the forbidden domain terms. That rule reads names and strips
  literals. P02d-7's
  [G20 controls](phase-02d-delivery-log.md#p02d-7-genericity-enforcement)
  add typed exact identity matching across nonempty backend/frontend/JSON subjects,
  compiled/restore-resolved Seeder-reference bans and planted dirty/clean controls.
  The production schema-replacement proof complements that source fence;
  dynamically assembled tenant comparisons remain a behavioral/review boundary.
- CMS and education catalog capabilities work together against tenant-defined content
  types, blocks, lesson items, taxonomies, and scoring / completion rules
  ([ADR-0018](../decisions/0018-tenant-driven-customization-model.md)).
- Public site, admin studio, and learner portal are powered by the same core — and so
  are tenants in unrelated domains, without code changes. **Two tenants exist from
  Phase 02a Packet 7 onward**, so every subsequent phase is tested against the
  genericity claim rather than assuming it.
- Live online classes happen inside the product through a provider-agnostic classroom
  layer.
- **No vertical packs.** The English-learning showcase is not a code module; it is the
  first tenant customization data set, exercised in depth in Phase 10.
- Use the Hub when the deployment requires its provisioning, plan or
  software billing capabilities. A learner buying a lesson does not by
  itself trigger Hub billing.

## Phase Structure

Every phase document carries the same six sections, with three declared exceptions
noted below the table:

| Section | What it answers |
|---|---|
| `## Goal` | Why this phase exists, in a few sentences |
| `## Scope` | What is built, grouped by subsystem |
| `## Deliverables` | What exists at the end that did not exist at the start |
| `## Completion Criteria` | Observable statements a reviewer can check |
| `## Risks` | What tends to go wrong here, and the mitigation |
| `## Phase Exit Decision` | What must be proved to close the full phase. The dependency map and phase handoffs identify when individual consumers can begin. |

Three exceptions, all deliberate:

- [Phase 09b](phase-09b-hub-billing.md) and [Phase 12](phase-12-hub-marketplace.md) are
  **pointer documents** into the `learnstack-hub` repository, which owns their plan.
  They carry Goal, Scope on the LearnStack side, Trigger and Phase Exit Decision, and no
  Deliverables, Completion Criteria or Risks, which live in the Hub's own roadmap.
  Restating them here would duplicate a plan this repository does not own.
- [Phase 01](phase-01-repository-tooling.md) predates the `## Phase Exit Decision`
  convention and carries `## Technical Notes` instead. Its annotation block records
  this; it is not a gap to fill.

A phase with packets additionally carries a dated `> **Status**` block above `## Goal`,
in progress and after completion: the phase's state and one packet table whose rows
link each packet's records. A **packet** is an independently reviewable,
independently mergeable slice with its own pull request; see [Glossary](../glossary.md).

**Plan and record live in separate files**
([ADR-0069](../decisions/0069-phase-documents-and-delivery-logs.md)):

- The **phase document** is the plan. Further plan sections may sit between
  `## Goal` and `## Phase Exit Decision`; nothing follows `## Phase Exit Decision`. It
  holds no records: no heading carries a date, a packet identifier (`P02b-4`) or the
  words *delivery record*, *review round*, *closeout*, *decision package* or *decision
  pass*. Its Status block stays within 40 non-blank lines and the whole file within
  2,000 lines.
- The **delivery log**, `phase-<id>-delivery-log.md`, is the phase's dated record:
  one `##` section per packet (`P02b-4 — Background jobs`), plus `Phase entry`,
  `Cross-packet records` and `Status archive` where needed, each entry a dated `###`
  heading. It is append-only; a shipped packet's entries are not rewritten. It opens
  with an index generated from its headings — `make docs-index` writes it, CI refuses
  a stale one — so a reader opens the index and then only the entry it needs.
- An optional **exit evidence index**, `phase-<id>-exit-evidence.md`, maps each exit
  criterion to its proof at phase exit, as
  [Phase 02d's](phase-02d-exit-evidence.md) does.
- **Status lives once.** Packet state lives in the Status block and gate state in the
  decision register. § Phases above gives each phase at most six lines and links no
  delivery log; `CLAUDE.md` and the repository README link none at all.

[Phase 02a](phase-02a-kernel-tenancy.md) keeps its frozen single-file shape, with its
delivery records after its exit decision. `scripts/roadmap-structure.py` and
`scripts/markdown-fragment-audit.py` hold every other phase to these rules in CI and in
`make lint-docs`.

The roadmap names responsible phases and dependencies. Record accountable
people, pilot observation windows and operating targets in the relevant
decision packages. Delivery estimates and staffing belong to capacity planning.

## Decision Timing

A phase document registers the questions its packets cannot be written without, and
answers none of them ahead of the code they govern. An answer given early is written
against code that does not exist yet, and is usually amended when that code arrives. In
Phase 02a, [ADR-0033](../decisions/0033-audit-durability-model.md) was Accepted a month
before Packet 9 implemented it and took six amendments while that packet was written,
the first titled *The write path against the code that shipped after this ADR*.

Each open question is a **gate**, answered at its last responsible moment:

- **When.** A gate is Accepted before the first packet whose code would have to change
  if it were answered differently — not earlier, and never after. It is the
  [one-way-door test](#sequencing-principle) applied to a decision rather than to a
  building block: *if this answer waited one more packet, would code written in between
  have to change?*
- **Coupled gates close together.** Gates that define one mechanism — one state
  machine, one amendment — close in the same pass. A gate whose parts shape different
  packets' code is split into parts, and each part blocks the first packet that writes
  what it decides.
- **Two layers.** The contract — ownership, invariants, the shape of a state machine —
  is the decision record, an ADR or a dated amendment, and closes before its first
  writer. The detail — DDL, slugs, metric names and labels, catalogue rows, glossary
  headwords — lives in the standard or register that owns it and lands with the first
  packet that uses it.
- **Every packet opens with a decision pass.** Each premise its gates cite is
  re-verified against `HEAD` — the code, the corpus, the Hub repository, pinned package
  versions — its records are drafted and Accepted, and the decisions and their catalogue
  rows are the packet's first commit. A contradiction the implementation finds is
  amended inside the packet, before it merges.
- **Acceptance is explicit.** Preserve each original gate question and record
  `Accepted — YYYY-MM-DD` with a link to its answer and accepted vehicle, including
  phase-doc, standard and catalogue answers. For a split gate, name exactly the part
  closed and the parts still open. Each packet's Status row and its decision package
  in the [delivery log](#phase-structure) list its closed parts. A gate whose vehicle is
  the phase document is answered in that dated decision package: once Accepted, it is
  normative exactly as the phase document's own text would be, and the register links
  it. A Proposed record closes nothing. This notation applies roadmap-wide,
  accepted in [P02d-1's decision pass](phase-02d-delivery-log.md#p02d-1-accepted-answers)
  on 2026-09-14.
- **A register pre-assigns nothing that moves.** An amendment takes the next free number
  on the day it is written. A phase that waits behind another re-verifies its register
  when that phase exits, before its first decision pass.

## Success Criteria

At the end of this roadmap, LearnStack can:

- Help a learner compare suitable lessons, book, attend, resolve a problem
  and choose a next step. Let eligible independent instructors and institutions
  publish, teach and follow their earnings through settlement. The
  [Phase 09a exit decision](phase-09a-course-marketplace-pilot.md#phase-exit-decision)
  determines expansion from evidence in the first market.
- Provision a tenant with at least one default organization — through the Hub for
  SaaS / Dedicated, through the CLI for Self-Hosted.
- Load tenant customization data (content types, page blocks, lesson item types, level
  taxonomy, scoring rules, completion rules, custom fields, templates) and render the
  tenant's product entirely from that data.
- Publish tenant-specific landing pages, navigation, course catalogs, and course detail
  pages.
- Manage courses, modules, lessons, and learning materials.
- Grant learner access to courses, gated by the tenant's plan entitlement where a plan
  exists.
- Track learner progress, with completion semantics defined by the tenant's
  `TenantCompletionRule`.
- Run quiz and placement-test flows scored by the tenant's `TenantScoringRule`.
- Run in-app live online classes with scheduling, attendance, classroom events,
  recording consent, and recording metadata.
- Extend payment, notifications, search, storage, analytics, and live-classroom
  providers through adapters.
- Target interchangeable entitlement providers selected by `DeploymentMode`, without
  module changes: `NullEntitlementProvider`, a Hub-backed provider and a signed-licence
  provider. [Deployment Models § Supported today versus prepared seam](../architecture/25-deployment-models.md#supported-today-versus-prepared-seam)
  owns current wiring and readiness; these target choices do not claim the adapters
  have shipped. Owners and triggers remain
  [ADR-0035](../decisions/0035-demand-gated-infrastructure.md)'s.
