# Phase 06: Public Site Renderer and Admin Studio

## Goal

Deliver the shared authenticated portal foundation early. Complete the public
renderer and Admin Studio for institutions that operate independent branded sites.
Marketplace surfaces use the shared foundation under their own
[Phase 09a](phase-09a-course-marketplace-pilot.md) admission and presentation contracts.

[Phase 02d](phase-02d-walking-skeleton.md) delivers the public read API and trusted
server transport through P02d-5. P02d-6 owns catalog, course-detail/outline and
lesson pages, now implemented with product proofs and passing manual accessibility
smoke. P02d-7 implements the demo, narrow Playwright library browser proof and
Lighthouse audits.
[Phase 04](phase-04-cms-media-pages.md#rendering-boundary-with-phase-06) adds a minimum
published-page renderer, its first media and markup sinks and page preview. This phase
deepens that bounded path with authored navigation, tenant error pages, complete block
composition and editing surfaces.

After this phase, LearnStack publishes a simple but real education website for a tenant,
and a non-developer tenant admin can maintain it.

## Scope

### Shared portal foundation

After the [Phase 03](phase-03-identity-admin.md) exit, deliver the authenticated
`(portal)` shell in `apps/web`, with verified session entry, role-aware navigation,
localized status and error states, and the SDK and accessibility controls needed
by its first screens. Establish the protected browser test foundation with the
shell. Evidence covers a real-provider sign-in and a protected route, refusal of
a caller without the required authority, and session and scope isolation across
the two seeded tenant hosts. Existing response, cookie and history protections
apply as new operations are admitted.

Phase 09a, [Phase 08b](phase-08b-scheduling.md), and
[Phase 08c](phase-08c-classroom.md) consume this handoff for their authenticated
screens. Public marketplace discovery has its own
[Phase 09a projection and host decisions](phase-09a-course-marketplace-pilot.md#decision-register).
Authenticated marketplace buyer and seller routes also need their own admitted
host, session, permissions and API/BFF operations under those decisions. A tenant
role in the shared shell grants only the authority of that tenant context.

Give the first consuming screen a visible account and acting context, a route
back to the relevant task and localized pending, empty, expired and retry states.
Test narrow screens, keyboard navigation and focus after sign-in, scope
changes and authorization failure. Preserve the verified destination where
allowed. Recheck current scope and reload private data on return.

The first marketplace consumer extends those proofs with a learner who also
teaches. Distinguish personal bookings, teaching assignments and, where
authorized, acting for a named institution and branch. Test a return from
sign-in in the wrong account, revoked staff access, browser Back after a
switch and a stale open tab. Discard incompatible drafts and private state.
Restore an eligible public offer selection for review without replaying a
hold, payment or publication. [Phase 09a](phase-09a-course-marketplace-pilot.md#lesson-journey)
owns the task screens and the evidence for those contexts.

The shared shell uses Phase 03's session and authorization foundation. Its handoff
is evidenced independently of the tenant renderer, course-specific portal screens,
and the complete Studio and browser suite below. The institution-site renderer takes
the published CMS contract from [Phase 04](phase-04-cms-media-pages.md#rendering-boundary-with-phase-06)
and the course catalog contract from
[Phase 05](phase-05-education-learning-content.md#course-delivery-dependencies).

<a id="what-phase-02d-already-shipped"></a>

### What Phase 02d supplies

Rows identify P02d-6 scope merged through PR #27; its
[merge closeout](phase-02d-delivery-log.md#p02d-6-merge-and-closeout-2026-10-10)
records final verification. P02d-7's
[delivery record](phase-02d-delivery-log.md#p02d-7-step-3--browser-and-audit-proof-2026-10-11)
records the narrow browser/audit proof; the canonical Phase 02d closeout records
its CI enforcement and phase-exit state.

| Phase 02d foundation | Phase 06 adds |
|---|---|
| Host-based tenant + organization resolution, end to end | Per-organization branding override on the resolved context |
| Anonymous `(public)` catalog/course Server Component pages delivered P02d-6 Step 2; lesson page delivered Step 3 in [Phase 02d § Public renderer](phase-02d-walking-skeleton.md#public-renderer) | Navigation, SEO metadata beyond G40, tenant-authored error pages, redirect handling, full page composition |
| ADR-0051 ordered plain-text lesson presentation, API projection delivered P02d-4 and bounded renderer delivered P02d-6 Step 3 | The complete two-tier block registry with safe-render placeholders |
| Four-color public theme projection delivered P02d-4; safe document injection delivered P02d-6 Step 1 | The branding configuration surface, additional tokens and organization override |
| The `apps/web` Vitest suite and P02d-7's pinned Playwright library/Lighthouse proof over nine seed-derived product URLs | The full Playwright Test project and direct axe suite across public, Studio and portal flows |

**P02d-6 inheritance — Accepted 2026-10-09; Steps 1–4 implemented.**
[ADR-0027](../decisions/0027-frontend-i18n.md) selects exact `next-intl` 4.14.9,
app-local `src/i18n/messages/<locale>/<namespace>.json` and complete `en`/`tr`
`public` messages. This phase extends its namespaces for full Studio/portal and
renderer UI. It preserves shared verified request admission, exact content locale,
whole-catalogue UI fallback and missing-key failure; the SDK owns no translations.

The [P02d-6 package](phase-02d-delivery-log.md#p02d-6-decision-package-2026-10-09)
uses plain same-host anchors, opaque signed-target pagination, safe four-color
injection and local 307→404 navigation to `/{locale}/status/not-found`. The URL
changes; known content-call failures are translated HTTP 200 noindex states.
Tenant-authored errors, menus, expanded renderer composition and organization
overrides remain here; media and markup sinks on published pages arrive with Phase 04's
minimum renderer. P02d-7's Playwright 1.64.0 library proof and
Lighthouse 13.5.0 audits exercise the seeded production public pages; Lighthouse's
transitive axe audit is part of that bounded proof. This phase owns the full
`@playwright/test` project and direct axe suite, including authenticated Studio and
portal flows. [Phase 11](phase-11-production-hardening.md#observability) owns
web-vitals telemetry. These future consumers are not Phase 02d delivery.

### Public site renderer

The Next.js `apps/web` app supports:

- Tenant + **organization** resolution by host via `IHostToTenantResolver`, reading
  `platform_host_to_tenant` and never the Hub
  ([ADR-0034](../decisions/0034-hub-contract-surface-invariant.md)).
- The complete two-tier block resolver behind published pages, deepening
  [Phase 04](phase-04-cms-media-pages.md#rendering-boundary-with-phase-06)'s minimum
  page renderer: every built-in primitive block (Tier 1) and tenant-defined block
  (Tier 2) via `TenantPageBlock`, with `UnknownVersionBlock` / `UnknownBlock`
  placeholders and per-block failure containment on every renderer surface
  ([ADR-0013](../decisions/0013-page-block-schema-versioning.md)).
- Navigation rendering — header, footer, nested items, internal page and catalog
  references.
- Localized section names and their admission/redirect policy, extending P02d-6's
  fixed `courses` / `lessons` segments under
  [Localization Standards](../standards/08-localization.md#locale-model).
- Course catalog page and course detail page, driven by tenant-defined blocks over the
  [Phase 05](phase-05-education-learning-content.md) catalog data.
- SEO metadata: rendering the per-page SEO title and description
  [Phase 04](phase-04-cms-media-pages.md#rendering-boundary-with-phase-06) stores,
  canonical URLs, Open Graph, sitemap and `robots.txt` per host.
- 404 and redirect handling, including the redirect model
  [Phase 04](phase-04-cms-media-pages.md) ships. An unknown **host** returns 404 with no
  platform disclosure; an unknown **path on a known host** returns the tenant's own 404
  page.
- Theme tokens with optional **per-organization branding override** merged on top of
  tenant defaults.
- **Entitlement-aware UI** — `useFeatureFlag(FeatureKey)` and `useLimit(LimitKey)` read
  the entitlement projection. Feature gating hides nav items and tabs rather than
  disabling them; limit visualisation shows `current/limit` in Studio. The UI mirrors
  the server's decision; it never is the decision.
- WCAG 2.2 AA across public site, Studio and portal
  ([Accessibility Standards](../standards/16-accessibility.md)).

### Block registry — one canonical location

Block and renderer keys have drifted across the corpus: the same identifier appears as a
built-in block in one document, as a composite renderer in another, and in the glossary
as an example of a set it belongs to in neither. `card-grid` is the concrete case — it
is named as a built-in block in
[17-page-builder.md](../architecture/17-page-builder.md), registered as a block in the
resolver example in
[14-frontend-architecture.md](../architecture/14-frontend-architecture.md), described as
a composite renderer key in the [glossary](../glossary.md) and in phase documents, and
it appears in **no** registry at all.

Phase 04's minimum renderer registers its own Tier-1 block keys under the rules below.
This phase completes the registry, so this is where the drift is settled. Two
registries, two owners, no overlap:

| Key kind | Canonical location | Example |
|---|---|---|
| Built-in **block** keys (Tier 1 of the page-builder resolver) | [17-page-builder.md](../architecture/17-page-builder.md) | `hero`, `rich-text`, `image` |
| **Primitive** and **composite renderer** keys (what blocks and tenant-defined types dispatch to) | [32-tenant-customization-model.md § 2](../architecture/32-tenant-customization-model.md) | `markdown`, `default-card`, `content-list`, `lesson-shell` |

Rules that follow:

- `card-grid` is a **composite renderer key**. It is added to the composite set in
  32-tenant-customization-model and removed from the built-in block list in
  17-page-builder, which is where it was miscategorised.
- The [glossary](../glossary.md) **cites** these registries and never introduces a key.
  A term document that invents a member of a closed set makes the set open.
- A new key enters the registry document first, then the code, then any prose that
  mentions it — the same order [Standards 21](../standards/21-architecture-tests-catalogue.md)
  requires for test identifiers, and for the same reason.
- The frontend test suite asserts the shipped registry and the registry documents agree
  in both directions: every documented key resolves to a component, and every registered
  component is documented. A closed set that nothing checks is a convention.

### Tenant branding

- Logo.
- Primary and secondary colours.
- Typography tokens.
- Header / footer settings.
- Theme preview.
- **Per-organization branding override** (`OrganizationBranding`) — an optional row that
  merges on top of the tenant default at render time, applied when the resolved request
  carries an organization id.

### Admin Studio — screen ownership

Four documents have claimed overlapping sets of Studio screens. **This table is the
single ownership record**; a phase document lists its own screens, and this table says
which phase that is. The finished information architecture — how the screens group into
a menu — is described in
[32-tenant-customization-model.md § 9](../architecture/32-tenant-customization-model.md);
that tree is descriptive, not a delivery plan.

| Screen group | Owning phase |
|---|---|
| Studio shell, login, tenant switcher, org switcher, dashboard chrome, users, roles, invitations, `TenantCustomFieldDef` editor, tenant IdP federation surface | [Phase 03](phase-03-identity-admin.md) |
| Member/profile preferences, tenant-scoped self/admin data-request status and separate account-closure request surface under their admitted authority | [Phase 03](phase-03-identity-admin.md) |
| Content types, content entries, pages, page builder, `TenantPageBlock` editor, media library, navigation editor, publish / preview controls | [Phase 04](phase-04-cms-media-pages.md) |
| Programs, courses, course structure, modules, lessons, lesson items, `TenantLessonItemType` editor, `TenantLevelTaxonomy` editor, `TenantCompletionRule` editor, course publish flow | [Phase 05](phase-05-education-learning-content.md) |
| Branding and theme configuration, per-organization branding override, tenant settings (feature-flag overrides, read-only entitlement projection viewer, read-only custom-domain status), audit log viewer, **audit coverage override editor**, the customization editor consolidation, cross-phase Studio information architecture | **Phase 06** |
| Organization list / detail / create screens over the Phase 03 Tenancy endpoints; the organization switcher remains Phase 03 | **Phase 06** |
| Notification template library (`TenantTemplateLibrary`), assessment and question-bank screens, `TenantScoringRule` editor | [Phase 08a](phase-08a-assessment-notifications.md) |
| Instructor availability, session and booking management | [Phase 08b](phase-08b-scheduling.md) |
| Classroom session monitoring and recording metadata | [Phase 08c](phase-08c-classroom.md) |
| Institution storefront orders, invoices, analytics dashboards | [Phase 09](phase-09-billing-integrations-analytics.md) |
| Marketplace discovery, seller applications, listings and earnings, learner orders, aftercare and staff review | [Phase 09a](phase-09a-course-marketplace-pilot.md#lesson-journey) under its own admission decisions |

Operator-facing screens — plan editing, tenant provisioning, custom-domain registration,
licence issuance — are **not** Admin Studio. They belong to the operator portal, a
separate application in the `learnstack-hub` repository
([ADR-0019](../decisions/0019-learnstack-hub.md)). Studio's custom-domain surface is
read-only status. [ADR-0022](../decisions/0022-custom-domain-tls.md),
[ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) and
[27-custom-domain-tls.md](../architecture/27-custom-domain-tls.md) instead place a
tenant submission screen, proxied through `IHubTenantSync`, in Phase 04; that conflict
is [Phase 04's G22](phase-04-cms-media-pages.md#the-decision-register), and this
paragraph and the table above change with its answer.

**Phase 06's own Studio work**, in detail:

- Tenant branding configuration surface (logo, theme tokens, header / footer) plus the
  per-organization override editor.
- Tenant settings: feature-flag editor for `tenant_feature_flags` overrides
  ([21-feature-flags.md](../architecture/21-feature-flags.md)), read-only entitlement
  projection viewer for plan-level features and limits, read-only custom-domain status
  viewer. The editor is the table's first writer, so it ships the
  `{tenant_id}:tenancy:feature-flags` invalidation with it — a generation counter the write
  bumps, embedded in the key — which Packet 9 left as a 60-second TTL because there was
  nothing to invalidate ([Infrastructure Stack § Cache layer cheat sheet](../standards/20-infrastructure-stack.md)).
- **Audit log viewer** — deliver the protected, paginated read API and its
  filterable Studio view together. Before the first read, approve the
  [scoped permissions](../modules/audit/permissions.md), resolve
  [Phase 03 G20](phase-03-identity-admin.md#the-decision-register) for affected
  grants and verify tenant and organization visibility independently. Decide
  separately whether to activate the proposed administrative export and
  cross-tenant reads in [Audit Subsystem § 11](../architecture/31-audit-subsystem.md#11-querying-audit-log).
- **Audit coverage override editor** — the only writer `audit_config` ever gets, and the
  reason it is named here rather than left implied. Phase 02a
  Packet 9 creates that table
  with `SELECT` for both runtime roles and **no** `INSERT`, `UPDATE` or `DELETE`, because
  [Database Standards § GRANT matrix](../standards/05-database.md) writes each grant in
  the migration that ships the command needing it. This phase therefore delivers three
  things together: the screen, the commands behind it gated by `audit.config.write` /
  `audit.config.delete` from [the module's matrix](../modules/audit/permissions.md), and
  the migration that grants `learnstack_app` those three privileges. What the editor can
  do is bounded and the bound is the point — a row narrows a SHOULD
  or a MAY and can never
  remove a MUST, because `ClassifyAsync` re-applies the catalogue's floor after reading
  the override ([ADR-0033](../decisions/0033-audit-durability-model.md)), so a compromised
  tenant admin cannot switch off the detector that would catch the next cross-tenant
  probe. Until this ships the table is empty, which reads as "no overrides" — the safe
  answer, and why the gap costs nothing while it lasts.
- **Customization editor consolidation** — the per-aggregate editors ship with their
  owning phases; Phase 06 assembles them into one coherent surface with a shared JSON
  Schema editor component and a shared sandboxed-DSL editor component, so a tenant admin
  meets one editing idiom rather than four.
- Preview of draft courses and lessons, and of published content, through the
  production renderer in preview mode, extending the page preview of
  [Phase 04](phase-04-cms-media-pages.md#rendering-boundary-with-phase-06).
- The Studio information-architecture pass: navigation, permission-aware menu
  construction, and empty / loading / error states applied consistently across screens
  delivered by Phases 03 through 05.

### Portals — the `(portal)` route group and the instructor portal

The [shared portal foundation](#shared-portal-foundation) comes first. Course
and session operations join it when their owning phases deliver them.

- Phase 06 delivers the instructor's course list over the Phase 05 catalog, their
  tenant-context profile with tenant-defined custom fields, and preview-as-learner
  for content they author.
- [Phase 07](phase-07-enrollment-learner-portal.md) adds the course learner screens:
  my courses, course overview, lesson player, and progress.
- [Phase 08b](phase-08b-scheduling.md) adds availability, booking management and the
  instructor digest. [Phase 08c](phase-08c-classroom.md) adds session entry.
  Phase 09a adds marketplace account and seller/buyer screens in the existing
  `apps/web` surface under
  [ADR-0009](../decisions/0009-frontend-single-app-first.md).

### UI foundation

- Shared UI package.
- Form components.
- Data table.
- Modal / drawer.
- Toast / notification.
- Empty / loading / error states.
- Permission-aware UI elements.

### API client

- Typed frontend SDK, generated from the OpenAPI document
  ([Phase 02a Packet 4](phase-02a-kernel-tenancy.md) ships the generation scaffold; this
  phase is where it has a full surface to generate from).
- Authenticated request handling.
- Tenant context handling.
- Error mapping from RFC 7807 Problem Details to typed client errors.

P02b-5's [closed API contract](../decisions/0064-tenant-api-authentication-boundary.md)
already separates public/authenticated generated GET ownership. P02b-7 supplies
session transport and its guarded page; this phase expands that foundation to the
full authenticated browser/Studio/Portal journeys. It does not reintroduce token
storage in browser JavaScript or make AccountSite an anonymous public wrapper.
The authenticated browser matrix covers Chromium, Firefox and WebKit against
the real provider and API, extending P02b-7's separate controlled-browser and
real-provider proofs. It includes cold API discovery failure under
[ADR-0071](../decisions/0071-uncertain-account-site-refusals.md), not only a warm
cached-key success path.

### End-to-end test stack — a carried dependency

P02d-7 delivers a narrow Playwright library browser and Lighthouse harness through
the shared demo lifecycle. Phase 06 adds the full Playwright Test/axe suite and
retains the ephemeral end-to-end stack dependency.
`infra/compose/e2e.yml` overlays the development stack with `volumes: !reset []`,
which discards more than the named volumes:
it also discards the **PostgreSQL init script** and the **SeaweedFS S3 identity file**.
A browser suite launched against that stack meets a database without the
`learnstack_app` / `learnstack_migration` roles the init script creates and an object
store with no S3 identity — so the run either fails at boot or, worse, proceeds against
a stack where the isolation roles are absent and every isolation assumption the browser
tests inherit is quietly untrue. The same overlay leaves Valkey on its named volume, so
cache and rate-limit state leaks between runs.

The fix landed in [Phase 02a Packet 3b](phase-02a-kernel-tenancy.md#delivery-record-packet-3b). It is recorded here
because Phase 06 is its consumer and the phase that notices if it regresses: a green
browser suite against a mis-provisioned stack is worse evidence than no suite.

## Deliverables

- A complete public site renderer: navigation, SEO, error and redirect handling, the
  full two-tier block registry with safe-render placeholders, and per-organization
  branding.
- The reconciled block / renderer registry, canonical in one document per key kind, with
  the code and the documents asserted to agree.
- Admin Studio's Phase 06 surface: branding, tenant settings, entitlement viewer, audit
  log viewer, customization editor consolidation, preview, and the cross-phase
  information-architecture pass.
- The [shared portal foundation](#shared-portal-foundation) and the institution
  instructor's course and profile screens.
- Shared UI package and the typed SDK over the full API surface.
- The full Playwright Test/axe end-to-end suite running against the fixed ephemeral
  stack, extending the narrow P02d-7 public browser/audit proof.
- Real-provider sign-in/AccountSite/extension/sign-out and protected navigation
  journeys in Chromium, Firefox and WebKit, including both tenant hosts,
  cookie/history isolation and controlled dependency refusals.

## Completion Criteria

- The [shared portal foundation](#shared-portal-foundation) has its own protected
  browser and access evidence before a consuming phase extends the shell.
- A homepage can be published for a tenant and is visible on both the tenant-default
  host and a custom domain resolved via `IHostToTenantResolver`.
- Course catalog and course detail pages render with tenant-defined block shapes; an
  unknown block key renders the placeholder rather than breaking the page.
- Navigation, SEO metadata, sitemap, `robots.txt`, tenant 404 and redirects work per
  host.
- Tenant branding is reflected on the public site; the per-organization override applies
  when the resolved request carries an organization id.
- **Every block and renderer key that appears in any document resolves in the shipped
  registry, and every registered key is documented** — asserted by a test, in both
  directions.
- Admin Studio is usable for the content, catalog and customization workflows a
  non-developer tenant admin needs: authoring a new `TenantContentType` or
  `TenantPageBlock` end to end, with no code change.
- The entitlement projection viewer reflects the current tenant's plan feature and limit
  set; the audit log viewer surfaces the last 200 entries with filters by module, actor
  and outcome.
- An instructor signs in, reaches the portal, and sees their own courses; a learner
  reaching an instructor-only route is refused by the API, not merely hidden by the UI.
- The browser end-to-end suite runs green against `infra/compose/e2e.yml` with the
  PostgreSQL init script and the SeaweedFS S3 identity file **present**, and two
  consecutive runs are independent of one another.
- The full Playwright/axe suite covers the critical public and Studio flows,
  alongside the manual checks required by
  [Accessibility Standards](../standards/16-accessibility.md#testing).
- Chromium, Firefox and WebKit complete the real-provider authenticated journey
  on both hosts. Raw response attributes and actual cookie storage/send agree;
  logout and browser history cannot restore protected content. Cold API discovery
  failure with a fresh session withholds checked content without an ordinary-read
  idle touch; callback and post-refresh refusal still follow ADR-0071's stricter
  publication rules. Timeout warnings, truthful extension/recovery and no-JavaScript
  alternatives have the required keyboard and assistive-technology observations.
- Both seed tenants — the English school and the yoga studio — produce visually and
  structurally different published sites from the same binary, now with navigation, SEO
  and full page composition rather than the skeleton pages Phase 02d ships, whose set is
  G25 in
  [Phase 02d's decision register](phase-02d-walking-skeleton.md#the-decision-register).

## Risks

- **Polishing Admin Studio instead of validating workflows.** The measure is whether a
  tenant admin completes an authoring task unaided, not how the screen looks.
- **Writing the renderer with a single-tenant assumption.** Two tenants have existed
  since [Phase 02a Packet 7](phase-02a-kernel-tenancy.md) and both have been rendering
  since Phase 02d; a single-tenant assumption now is a regression, not an oversight.
- **Coupling block rendering to the editing model.** The public renderer must not import
  editor code; the editor composes the same registry, from the other side.
- **Treating SEO as a later patch.** Metadata, canonical URLs and
  sitemaps are structural
  in an App Router application, and retrofitting them means touching every route.
- **The registry drifting again.** Two canonical locations only work if new keys enter
  through them. Mitigated by the bidirectional registry test — the drift that produced
  `card-grid` was invisible precisely because nothing compared prose to code.
- **A green browser suite on a mis-provisioned stack.** If the Packet 3b compose fix
  regresses, the end-to-end suite still goes green while running without the isolation
  roles. Mitigated by asserting the init script and S3 identity are present as part of
  the suite's own preconditions.
- **A consumer opening a second portal.** Deliver the shared shell and its access
  proof before its first authenticated consumer, then add each screen through
  that consumer's approved route and permission contract.

## Phase Exit Decision

[Phase 07](phase-07-enrollment-learner-portal.md) can consume the
[shared portal foundation](#shared-portal-foundation) and the named Phase 05
course dependencies as soon as their evidence is available. Phase 06 closes its
complete renderer, Studio and portal scope once the following proof is complete.

- A tenant admin publishes a complete site — pages, navigation, catalog, SEO, error
  pages — for both seed tenants, without a code change, and the two sites differ in
  structure rather than only in strings.
- The block and renderer registries are canonical in one document per key kind, and the
  bidirectional registry test is green.
- The Admin Studio screen ownership table above matches what actually shipped in
  Phases 03 through 06; a screen owned by no phase is an exit blocker, not a backlog
  item.
- The shared shell and instructor course/profile workflows meet their applicable
  browser, authorization and accessibility criteria.
- The browser end-to-end suite is green against the repaired ephemeral stack, with the
  PostgreSQL init script and the SeaweedFS S3 identity file present and Valkey state
  reset between runs.
