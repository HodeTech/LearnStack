# MVP Scope

The first product milestone is a **paid live lesson through the Course Marketplace**.
The institution-site MVP remains a separate validation of the same education
foundation. The [roadmap](../roadmap/README.md#execution-order-after-phase-03)
defines when to work on each path.

The wider institution substrate below — kernel, tenancy + organization, identity, customization,
audit, content, media, education, enrollment, progress, assessment, scheduling,
classroom, notifications, analytics, integrations — ships in **every** deployment. The
domain-specific shape (CEFR levels, vocabulary cards, placement-test rules, …) is loaded
as **tenant customization data** ([ADR-0018](../decisions/0018-tenant-driven-customization-model.md))
at tenant provisioning, not compiled into the binary.

## MVP Goal

### Marketplace pilot

An eligible independent instructor or institution publishes an approved offer. A
learner discovers it, selects an available time, pays for a standalone online
one-to-one lesson, attends it inside LearnStack and can book again. The seller
receives the payment owed for a completed purchase. The pilot targets both seller
types subject to documented feasibility. [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
and [Phase 09a](../roadmap/phase-09a-course-marketplace-pilot.md) remain Proposed
and own the commercial and implementation boundaries.

### Institution-site validation

Run an end-to-end online English-learning tenant on LearnStack, driven by
customization data and supported by the same code paths as unrelated tenants:
- The public site is content-managed.
- The course catalog is real.
- Learners enroll and progress through lessons.
- Speaking practice happens **inside** an in-app live classroom. Attendance is
  recorded. Recording consent and metadata are supported under the tenant's policy.
- The tenant's domain shape (CEFR taxonomy, vocabulary content type, placement-test
  scoring rule, speaking-practice lesson item, lesson-package custom fields) is loaded
  from `TenantContentType`, `TenantLevelTaxonomy`, `TenantScoringRule`, etc. **No
  English-specific code lives in any module.**
- A second tenant — a **yoga studio** — has existed since
  [Phase 02a Packet 7](../roadmap/phase-02a-kernel-tenancy.md), holding the same
  built-in customization rows as the English school, owned per tenant.
  [Phase 02d](../roadmap/phase-02d-walking-skeleton.md) renders each tenant's
  catalog, course and lesson pages from its own taxonomy, content type and branding:
  two ordered English-school lesson fields and three Yoga fields, with distinct
  English/Turkish Yoga slugs and labels. The same renderer serves both sites
  ([§ Genericity proof](../roadmap/phase-02d-walking-skeleton.md#genericity-proof));
  P02d-7's demo and narrow browser/audit proof exercise that delivered path.

## Vertical Slice First

The [MVP Vertical Slice](19-mvp-vertical-slice.md) specifies the marketplace
journey and its end-to-end evidence. The institution-site journey continues as a
separate regression and customization proof:

```mermaid
flowchart LR
  visitor[Visitor lands on tenant site]
  signup[Signs up / placement test]
  enroll[Gets enrolled in recommended course]
  consume[Consumes lessons + progress]
  speak[Joins speaking session in classroom]
  recorded[Attendance recorded]

  visitor --> signup --> enroll --> consume --> speak --> recorded
```

Each owning phase verifies the journey at its handoff. Cross-tenant tests exercise
the second (non-English) tenant using the same core paths.

## In Scope

The sections below describe the wider institution and platform capabilities.
[Phase 09a's proposed packets](../roadmap/phase-09a-course-marketplace-pilot.md#proposed-packets)
own the narrower marketplace pilot and the shared handoffs it consumes.

### Platform Kernel
- Cross-cutting ports wired to `InProcessEventBus`, `InMemoryCacheService`, and
  `ConfigurationSecretProvider`; their Dapr → Kafka/Valkey/Vault adapters are
  demand-gated to Phase 11. See
  [29-dapr-integration.md](29-dapr-integration.md) and
  [ADR-0038](../decisions/0038-cross-cutting-port-and-event-contracts.md).
- APISIX gateway in standalone mode (YAML hot-reload) — JWT verification, CORS,
  rate-limit, custom-host routing. See [30-api-gateway.md](30-api-gateway.md) and
  [ADR-0015](../decisions/0015-api-gateway-apisix.md).
- `IEntitlementProvider` interface with `NullEntitlementProvider` as the current
  default across deployment modes. [ADR-0035](../decisions/0035-demand-gated-infrastructure.md)
  owns the trigger and delivery owner for the Hub-backed and signed-license paths.
- `IHostToTenantResolver` + `platform_host_to_tenant` projection (host → tenant_id),
  populated by Hub for SaaS / by config for Self-Hosted.
- `platform_entitlement_cache` projection (15-min TTL, eager-invalidated on the
  `learnstack.hub.entitlement` integration event — carried by `InProcessEventBus`
  today, by Dapr pub/sub once Phase 11's trigger fires; the event and its handler are
  the same either way).
- Architecture tests run **from Day 1** of Phase 02 (not added later as cleanup).

### Tenancy & Organization
- Create and manage tenants (Hub-driven for SaaS, CLI for Self-Hosted).
- **Organization** as sub-unit within a tenant — every tenant has at least one default
  organization; org-scoped entities carry `OrganizationId`; tenant-wide entities leave
  it null ([ADR-0017](../decisions/0017-tenant-organization-hierarchy.md)).
- Configure tenant branding (logo, colors, typography tokens), with optional
  per-organization override.
- Map custom domains via Hub's `CustomDomain` aggregate; LearnStack mirrors the
  host→tenant mapping. See [27-custom-domain-tls.md](27-custom-domain-tls.md).
- Per-tenant feature flags (catalog-defined; runtime via Valkey cache + Postgres). See
  [21-feature-flags.md](21-feature-flags.md).
- Per-tenant settings (locale, timezone, default notification sender).

### Identity
- Admin login via Keycloak.
- User management with **triple-keyed Membership** `(user_id, tenant_id, organization_id)`.
- Roles (`tenant-admin`, `editor`, `instructor`, `learner`) and permissions with
  explicit scope (Platform / Tenant / Organization per ADR-0017).
- Invitations bound to email + tenant + organization.

### Tenant Customization
Per [ADR-0018](../decisions/0018-tenant-driven-customization-model.md), the
customization aggregates are first-class in MVP:
- `TenantContentType` (JSON Schema for tenant-defined content types).
- `TenantPageBlock` (JSON Schema + renderer key for tenant-defined page blocks).
- `TenantLessonItemType` (JSON Schema + player key for tenant-defined lesson items).
- `TenantLevelTaxonomy` (flat list of level items — CEFR, yoga difficulty, kyu/dan,
  coding difficulty).
- `TenantScoringRule` (sandboxed DSL expression for assessment scoring).
- `TenantCompletionRule` (boolean DSL expression for lesson/module/course completion).
- `TenantCustomFieldDef` (custom fields stored on built-in entities' `custom_fields
  jsonb` column).
- `TenantTemplateLibrary` (notification templates per locale; optional per-org override).
- Admin Studio editor for all of the above.

### Audit
- `LearnStack.Modules.Audit` with `AuditEntry` aggregate, `AuditConfig` per-tenant
  override, partitioned `audit_log` table, and retention job
  ([ADR-0016](../decisions/0016-audit-log-subsystem.md)).
- Capture pipeline (`AuditChangeTrackerInterceptor` → `IAuditStateCapture` →
  `AuditLogBehavior` → `IAuditStore`) in `LearnStack.Infrastructure.Audit`, shared by
  every module.
- MUST-class audit coverage for every command and security event per the
  [Audit Coverage Standard](../standards/18-audit-coverage.md). Read API for admins
  ships with Admin Studio in Phase 06.

### CMS
- Content types backed by `TenantContentType` JSON Schemas; the built-in primitives
  (text, number, image, reference) compose with tenant-defined types.
- Pages with versions, blocks, slug, SEO metadata. Per-tenant block shapes resolve
  through `TenantPageBlock`.
- Navigation menus.
- Draft / published workflow with preview tokens.

### Media
- Upload to SeaweedFS via signed URLs.
- Asset metadata, folders, tags.
- Image variants on upload.
- Use assets inside content and page blocks.

### Education Catalog
- Programs, courses, course versions.
- Modules, lessons, lesson items (with tenant-defined item types).
- Categories, **levels backed by `TenantLevelTaxonomy`**, tags.
- Instructor profiles.
- Catalog visibility and SEO metadata.

### Enrollment & Progress
- Manual learner enrollment.
- Course access by entitlement (per-learner Enrollment entitlement; **not** the
  Hub-side plan entitlement, which is a separate concept).
- Lesson / module / course progress with completion resolved via
  `TenantCompletionRule`.
- Learning events recorded.

### Assessment
- Question banks, questions, quizzes.
- Attempts and scoring resolved via `TenantScoringRule` (e.g. placement-test → CEFR
  recommendation as a tenant-authored rule, not hard-coded English logic).

### Live Classroom
- Self-hosted LiveKit OSS via `ILiveClassProvider`.
- Schedule a Live Session.
- Generate scoped join tokens.
- Audio, video, screen share, in-room chat.
- Attendance from classroom events.
- Recording with consent flow (see [Recording & Consent](16-media-pipeline.md));
  execution **tenant-configurable and off by default**.

### Scheduling
- Instructor availability.
- Bookings (1-on-1 and small group).
- Session lifecycle (scheduled → opened → ended → archived).

### Notifications
- Email channel (transactional).
- Templates resolved through `TenantTemplateLibrary` (per-locale, per-org-override).
- Built-in template stubs for invitation, enrollment, session reminders, password reset,
  assessment completion — tenants override or extend.

### Public Rendering
- Tenant landing pages with composed blocks.
- Course catalog and detail pages.
- Tenant-customization-driven landing page (e.g. the English tenant renders a
  placement-test entry block; the coding tenant renders a track-selector block — both
  using the same page-builder pipeline against different `TenantPageBlock` data).
- 404 + redirect handling.
- Custom-domain resolution via `IHostToTenantResolver`.

### Admin Studio
- Login + tenant switcher (platform admin).
- Content, media, page builder.
- Catalog, course version editor.
- User management (with org filter).
- **Customization editor** (content types, page blocks, lesson item types, level
  taxonomy, scoring rules, completion rules, custom field defs, template library).
- Audit log viewer.
- Live-session schedule view.

### Learner & Instructor Portal
- My courses.
- Lesson player (with custom lesson-item renderers from `TenantLessonItemType`).
- Resume learning.
- Profile basics.
- Speaking session entry to in-app classroom.

### LearnStack Hub (Phase 02c — parallel track)
The Hub Foundation socket ships in parallel with Phase 02b's events/auth wiring; the
**MVP
deployment may run with `NullEntitlementProvider` and skip Hub entirely**, but the
contracts and the option to point at a Hub instance are MVP-complete:
- Separate `learnstack-hub` repository ([ADR-0019](../decisions/0019-learnstack-hub.md)).
- Separate Keycloak realm (`learnstack-hub`).
- `Plan` / `HubSubscription` / `Entitlement` aggregates on the Hub side.
- mTLS + RS256 JWT + HMAC internal API, governed by the two invariants in
  [ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) rather than by an
  endpoint count: the Hub stores no tenant content, and every crossing goes through
  `IEntitlementProvider` / `IUsageReporter` / `IHubTenantSync`. ADR-0034 § The
  endpoint set enumerates the current paths.
- Feature-based entitlement projection per
  [ADR-0021](../decisions/0021-feature-based-entitlement.md).

### First Tenant Customization Showcase (online English education)
Delivered as **tenant customization data** loaded at provisioning, **not** as code:
- `TenantLevelTaxonomy` with CEFR levels (A1, A2, B1, B2, C1, C2).
- `TenantContentType` for `vocabulary-card`, `speaking-prompt`, `lesson-package`.
- `TenantLessonItemType` for `speaking-practice` (with live-session reference).
- `TenantScoringRule` for placement-test → CEFR-level recommendation.
- `TenantCompletionRule` for English-specific lesson-package completion semantics.
- `TenantCustomFieldDef` for `Membership.preferredAccent`,
  `InstructorProfile.dialectsTaught`, etc.
- `TenantTemplateLibrary` populated with English-locale email templates.

The **second tenant already exists** — the yoga studio seeded in
[Phase 02a Packet 7](../roadmap/phase-02a-kernel-tenancy.md) and rendered in a browser
since [Phase 02d](../roadmap/phase-02d-walking-skeleton.md). Phase 10 is therefore a
**depth** showcase rather than a breadth one: its job is to exercise *every*
customization aggregate against one real tenant, proving the customization surface is
complete. The shipped public slice already demonstrates different tenant shapes.

P02d-5's required integration check renders two hosts through production ingress,
middleware and the configured caller against the real API and PostgreSQL. Its
explicitly test-owned pages prove transport; P02d-6 adds actual product page and
presentation proofs. P02d-7 implements G20's production genericity guard, the
shared `make demo` lifecycle and a narrow Playwright library/Lighthouse proof over
nine seed-derived URLs across the English school's English lane and Yoga's Turkish
and English lanes. These enforcement implementations and local audit receipts
remain distinct from required real-PR CI and protection activation, whose evidence
and phase-exit verdict belong to the [Phase 02d closeout](../roadmap/phase-02d-walking-skeleton.md).
[Phase 06](../roadmap/phase-06-renderer-admin-studio.md) retains the full Playwright
Test/axe suite and Studio expansion; [Phase 11](../roadmap/phase-11-production-hardening.md)
retains field telemetry, load testing and production performance hardening.

## Deferred

| Capability | Reason for deferral | Owning phase |
|------------|---------------------|--------------|
| Full storefront subscription lifecycle | Institution-site validation uses manual enrollment. Its optional paid storefront variant consumes Phase 09. The marketplace pilot sells a single booked lesson. | Phase 09 delivers storefront payment basics. Full subscriptions extend post-MVP. |
| Hub-side platform billing & invoicing | Hub Foundation ships entitlements; full plan/billing/invoice is Hub-roadmap. | Phase 09b (parallel Hub track) |
| Hub Marketplace (template / customization-data sharing) | Out of scope for MVP exit. | Phase 12 (optional) |
| Advanced assessment (essay grading, adaptive) | Out of scope; placeholder question types only. | Post-MVP backlog (no phase yet) |
| Native mobile apps | Web-first; mobile considered after Phase 11. | Post-MVP backlog (no phase yet) |
| Complex reporting dashboards | Read models exist; dashboards beyond the basics are post-MVP. | Phase 11 ships baseline dashboards; advanced reporting is post-MVP backlog |
| LTI / xAPI implementation | Integrations module is ready; protocol implementations are post-MVP. | Post-MVP backlog (Integrations module structure lands in Phase 09) |
| Marketplace group/course orders, prepaid lesson packs and sellers outside the pilot installation | The first paid journey exercises a standalone lesson and the smallest recoverable sales flow. | Phase 09a owns subsequent offer scope decisions. The [marketplace delivery contracts](34-course-marketplace-scoping.md#first-sale-and-delivery) identify the separate capacity, course access, ledger and external-source decisions. |
| AI features (pronunciation feedback, transcription) | Post-MVP. Hooks in the classroom event stream make later addition straightforward. | Post-MVP backlog (no phase yet) |
| Whiteboard, breakout rooms | Post-MVP. | Post-MVP backlog (no phase yet) |
| Self-service tenant signup | Tenants are provisioned by Hub admin (SaaS) or CLI (Self-Hosted) in MVP. | Post-MVP backlog (no phase yet) |

## Bar for Adding to Core

A request that initially looks like a core feature gets evaluated against:

> *Does this belong in the core because every education product will need it, or does it
> belong as **tenant customization data** because only some domains need it?*

The bar is high. CEFR levels, placement-test scoring rules, vocabulary banks, speaking
practice item types, kyu/dan ranks, asana catalogs, kata progressions, beat-counting
exercises, code-challenge runners, and exam curricula are **all** tenant customization
data, **not** core code. Core only owns generic primitives.

If a candidate feature cannot be expressed via the customization aggregates
(`TenantContentType`, `TenantPageBlock`, `TenantLessonItemType`,
`TenantLevelTaxonomy`, `TenantScoringRule`, `TenantCompletionRule`,
`TenantCustomFieldDef`, `TenantTemplateLibrary`), the first question is "should we
extend a customization aggregate?" — not "should we add a core module?".

## Exit Criteria for MVP

### Marketplace pilot exit

Apply the [Phase 09a exit decision](../roadmap/phase-09a-course-marketplace-pilot.md#phase-exit-decision).
It requires accepted first-writer contracts, applicable production readiness, a
verified purchase and delivered lesson, recoverable refund and settlement, and
measured evidence for a decision to expand, stop or revise the pilot. This is the
proposed first product exit.

### Institution-site exit

These existing institution validation criteria apply when the institution track
claims its full MVP journey.

- A visitor opens an English-tenant public site rendered by LearnStack.
- They can start a placement test.
- The test produces a CEFR-level recommendation **through `TenantScoringRule`
  evaluation against the tenant's `TenantLevelTaxonomy`** — no English-specific code
  involved.
- A tenant admin enrolls them in the recommended course.
- They open the course and complete a lesson (with completion resolved via
  `TenantCompletionRule`).
- They book a speaking session.
- They join the in-app live classroom and the instructor joins too.
- The recording metadata model and consent flow are in place, and visible to the
  instructor and tenant admin. Recording execution itself is **tenant-configurable and
  off by default** ([16-media-pipeline.md](16-media-pipeline.md)); whether any session
  actually records during MVP exit depends on the tenant's policy.
- The **second tenant** (the yoga studio, seeded in
  [Phase 02a Packet 7](../roadmap/phase-02a-kernel-tenancy.md)) still runs on the same
  code paths with a different customization data set; cross-tenant isolation tests pass
  under the `learnstack_app` role.

  > A coding bootcamp was the other candidate and was **dropped**. Its distinguishing
  > feature — running a learner's submitted code — falls outside the genericity
  > boundary drawn in
  > [ADR-0018's amendment](../decisions/0018-tenant-driven-customization-model.md):
  > external capability invocation needs a sandbox, a runtime and a resource budget,
  > so it is a plan-gated platform feature written by LearnStack, not a customization
  > row. Choosing it as the genericity proof would have proven the opposite of the
  > intended point.
- Every MUST-class audit event in [Audit Coverage Standard](../standards/18-audit-coverage.md)
  is captured for both tenants and queryable via the Audit admin API.
- LearnStack runs against either `NullEntitlementProvider` (no Hub) or against a real
  Hub instance (mTLS internal API) without code changes — only configuration.
