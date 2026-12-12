# Phase 04: Headless CMS, Page Builder, and Media Library

> **Status (2026-12-12).** Entry preparation is complete. The
> [Phase 03 exit](phase-03-identity-admin.md) satisfies the preceding phase
> dependency. The [baseline check](phase-04-delivery-log.md#phase-03-exit-baseline-2026-12-12)
> records the inherited contracts. No implementation packet has started.
> Follow the [execution order](README.md#execution-order-after-phase-03) and
> recheck the decision register against the current source when opening P04-1.
>
> | Packet | Title | State |
> |---|---|---|
> | P04-0 | Entry preparation | Complete — [reconciliation](phase-04-delivery-log.md#entry-preparation-2026-12-03) and [baseline check](phase-04-delivery-log.md#phase-03-exit-baseline-2026-12-12) |
> | P04-1 | Customization lifecycle and protected writers | Not started |
> | P04-2 | Tenant-defined page blocks | Not started |
> | P04-3 | Content entries | Not started |
> | P04-4 | Pages, routes, redirects and navigation | Not started |
> | P04-5 | Public CMS read and minimum page renderer | Not started |
> | P04-6 | Media storage, upload and images | Not started |
> | P04-7 | Video transcoding | Not started |
> | P04-8 | Tenant search | Not started |
> | P04-9 | Exit enforcement | Not started |

## Goal

Give institutions an education-aware headless CMS for their independent branded
sites. This phase enables landing pages, blog content, catalog pages, campaign pages,
and tenant-defined page blocks.

[Phase 02d](phase-02d-walking-skeleton.md) delivered the anonymous public read API, the
trusted server transport, the catalog, course-detail/outline and lesson pages, and the
two-host demo; its [exit evidence](phase-02d-exit-evidence.md) maps that baseline to its
proof. Its bounded renderer uses fixed section names and ADR-0051's ordered plain-text
profile. This phase adds an authored, versioned, localized content system that a tenant
admin drives from Admin Studio, the richer primitive field set, the media pipeline, and
the first route that renders a published page.
[Phase 06](phase-06-renderer-admin-studio.md) completes that renderer;
[§ Rendering boundary with Phase 06](#rendering-boundary-with-phase-06) draws the line.

Decisions consumed in this phase:

- [ADR-0008 Localization Schema](../decisions/0008-localization-schema.md). Every
  tenant-owned content table introduced here adopts the side-table or JSONB-localized
  pattern the ADR declares. `tenant_locales` is owned by the Tenancy module and
  landed in [Phase 02a Packet 6](phase-02a-kernel-tenancy.md); this phase consumes it.
- [ADR-0013 Page Block Schema Versioning](../decisions/0013-page-block-schema-versioning.md).
  Every block carries a `(key, schemaVersion)` tuple, an immutable validation contract,
  and a registered renderer. The `UnknownVersionBlock` / `UnknownBlock` placeholders are
  part of this phase's renderer from its first page. The ADR's lazy and bulk migration
  assume a coded `migrate` function, which a tenant-authored schema does not have; G4
  decides how stored instances move between versions.
- [ADR-0018 Tenant-Driven Customization Model](../decisions/0018-tenant-driven-customization-model.md).
  Content shapes are `TenantContentType` rows; page blocks are `TenantPageBlock` rows.
  Both are tenant data, not code. The 2026-08-08 Amendment's genericity boundary applies
  directly here: presentation and content shape are inside it, so nothing in this phase
  needs a code branch per tenant.
- [ADR-0027 Frontend i18n](../decisions/0027-frontend-i18n.md). P02d-6 installed exact
  `next-intl` 4.14.9, server-first request configuration and app-local
  `src/i18n/messages/<locale>/<namespace>.json` catalogues. This phase extends them with
  CMS and Studio messages and checked ICU/callsite coverage; it does not reselect the
  library. Tenant-authored content localization remains this phase's responsibility.
- [ADR-0047 Transactional Background Job Runtime](../decisions/0047-transactional-background-job-runtime.md),
  delivered by [P02b-4](phase-02b-delivery-log.md#p02b-4-merge-and-closeout-2026-10-19).
  Its [workload table](../decisions/0047-transactional-background-job-runtime.md#workload-envelope-and-first-consumer-obligations)
  names this phase the owner of the ffmpeg adapter, media definitions and scans, and the
  production capacity group with its coordinated Hard `LimitKey`.

## Scope

### Marketplace and institution site dependencies

[Phase 09a](phase-09a-course-marketplace-pilot.md#inputs-and-timing) owns marketplace
profiles, listings, and public discovery over its approved projection. The standalone
session pilot does not depend on tenant-authored pages or P04-8 tenant search. If the
pilot chooses to display uploaded profile or listing assets through the shared Media
pipeline, it takes the approved, evidenced storage and public-asset handoff from
P04-6 before its first such consumer. The platform asset classification,
publication rights, and withdrawal policy still belong to Phase 09a. P04-7 video
transcoding stays in institution-site delivery. Any later reuse of
institution-authored content requires its source publication contract and the
Phase 09a approval and projection handoff.

For a shared listing image, test the learner view with the asset missing,
replaced and withdrawn. Keep the instructor, lesson and booking terms legible
without an image. Verify publication rights for the exact variant and revision,
including preview, thumbnail and cached copies. A tenant-library upload alone
grants no marketplace visibility. Qualify the agreed removal time with
[Phase 09a discovery](phase-09a-course-marketplace-pilot.md#learner-discovery).

[Phase 05](phase-05-education-learning-content.md#course-delivery-dependencies)
consumes P04-1's revision lifecycle and the shared route, URL/markup, and validation
decisions where its writers reach them. Phase 06's tenant renderer consumes the
published-page contract and the relevant media handoff. Those dependencies refer
to the contracts the consumers use. P04-9 closes the full institution-site CMS
scope against the proof below, including media and tenant search.

### Packets and decision gates

Each packet is independently reviewable and mergeable. Its decision pass re-verifies the
current code, corpus, Hub repository and pinned packages before accepting its gates, per
[Decision Timing](README.md#decision-timing). A migration, a dormant adapter, a
permission key, a job definition and an active URL or markup sink are first writers too;
route activation is not the only decision boundary.

| Packet | Result | Dependencies | Gates before the first affected writer |
|---|---|---|---|
| P04-0 | Reconciled plan, rendering boundary with Phase 06, packet boundaries, decision register and proof ownership | Recheck the baseline at Phase 03 exit | Documentation preparation only |
| P04-1 | Customization revision lifecycle (revise, publish, deprecate, delete, rename and stranding guards), the first protected non-Seed Customization writers and their permission keys, the closed field-type and `x-language` sets, and the content-type Studio editor | Phase 03 exit | Phase 03 G20 before the first assignable key; G1, G3, G9, G12, G13 (Customization part), G14 (Customization part), G24 (first screen) |
| P04-2 | `TenantPageBlock` aggregate and migration, this phase's Tier-1 block keys, the page-block quota, its cache family and the page-block editor | P04-1 | G2, G13 (page-block keys), G23 (its table), G24 (its editor) |
| P04-3 | Content module: `ContentEntry` with draft and published states, translations and references, instance migration and the validating bulk importer, DSAR participation, module spec and entry editors | P04-1 | G4, G5, G13 (Content part), G14 (Content part), G19 (content-limit part), G21 (Content part), G23 (its tables), G24 (its editors) |
| P04-4 | Page, page version, route namespace, redirect and navigation models with their editors and publish controls | P04-2, P04-3 | G6, G7, G8, G13 (Pages part), G14 (Pages part), G19 (page-version limit), G21 (Pages part), G23 (its tables), G24 (its editors) |
| P04-5 | Public CMS read contract, minimum page renderer with placeholders and per-block failure containment, draft preview through it, and the first active URL and markup sinks | P04-4 | G10, G11 (closes jointly with Phase 05), G6 preview part, G13 and G14 (preview parts) |
| P04-6 | Storage port and adapter, upload and finalise, `MediaAsset` and variants, image processing, access tiers and the media-origin policy, the media library editor, and the ADR-0107 object-storage adapter decision | P04-1 | G15, G16, G17, G11 media-sink part, G13 (Media part), G14 (Media part), G21 (Media part), G23 (its tables), G24 (its editor and upload), G22 at the latest |
| P04-7 | ffmpeg transcoding behind `IVideoTranscoder`, media job definitions and recurrences, the coordinated concurrency limit, process-tree supervision and job recovery | P04-6 | G18, G19 (transcode part), G23 (its tables) |
| P04-8 | `ITenantSearch` and its PostgreSQL full-text implementation over the kinds G20 accepts | P04-3, P04-4; P04-6 if media is indexed | G20 |
| P04-9 | Phase-exit evidence, the vertical-slice re-run, inherited catalogue obligations and accessibility evidence | Every implementation packet | G25 |

The table is a dependency plan, not a total execution order. The media and search lane
(P04-6 to P04-8) runs largely independently of the page lane (P04-2 to P04-5) and meets
it only in the exit criterion of a published page with media. G26 binds whichever packet
first grows CI beyond its accepted plan, and G25's seed part whichever packet first
seeds a CMS shape. If a chosen mechanism needs a later packet's capability, close that
gate and deliver the minimum prerequisite before its first consumer; never introduce a
forward dependency or silently broaden an earlier packet's authority.

#### The decision register

Contract answers use an ADR or a bounded dated disclosure where an existing Accepted
record is affected. Detail lands in its owning standard or module spec and in the
packet's dated decision package. Do not reserve ADR or amendment numbers in advance.
Split gates close only for the named part, and the register links each explicit
acceptance and vehicle.

**Inherited dependency.**
[Phase 03 G20](phase-03-identity-admin.md#the-decision-register) asks how the closed
administration grant contract grows when the pinned OpenAPI gate refuses every further
assignable permission key. The Phase 03 register retains this decision.
The first packet across CMS and [marketplace](phase-09a-course-marketplace-pilot.md#inputs-and-timing)
to add an assignable key or change the grant unions must obtain and apply
the maintainer's decision before the change. P04-1 is the first such consumer
in this phase.

| Gate | Question | Existing boundary / required answer | First consumer | Vehicle | Status |
|---|---|---|---|---|---|
| G1 | What is the lifecycle of a published customization revision? | Shipped: the versioned key shape below, a `Draft`-only `ReviseSchema`, and publication that deprecates the incumbent in one transaction; no standalone deprecate, delete or rename command exists ([Customization spec § Risks](../modules/customization/README.md#risks-and-open-questions)). Decide where a `schema_revision` bump sits ([ADR-0043 § 6](../decisions/0043-customization-payload-validation.md#6-there-is-no-compiled-validator-cache)), the server-side additive/breaking diff, post-publish label and presentation edits, republishing an older revision, standalone deprecation, soft-delete and rename guards, and stranding. `TenantContentType.SetRendererKey` can run after publication and skips ADR-0051's `x-fields` ⇒ `default-card` check; close that path before its first caller | P04-1 first revise, deprecate, delete or rename writer | ADR-0043/0013 dated amendments or a successor ADR; Customization spec | Open |
| G2 | What are the `TenantPageBlock` contract and this phase's Tier-1 block set? | The versioned key shape below; the composite renderer key comes from the closed set in [Architecture 32 § 2](../architecture/32-tenant-customization-model.md#2-generic-primitive-renderers); enablement is the row's existence. Tier-1 keys enter [Page Builder](../architecture/17-page-builder.md) before the code, under [Phase 06's registry rules](phase-06-renderer-admin-studio.md#block-registry--one-canonical-location); Page Builder lists `card-grid`, which Phase 06 moves to the composite set. Decide the Tier-1 keys this phase registers and their schemas, the `data_source` query contract and the minimum bounds that ship before its first anonymous read ([Phase 11](phase-11-production-hardening.md) sets the full cost ceiling), `limits.max_page_block_definitions` accounting (Hard, Hub-defined, lifted with the content-type limit by `customization.unlimited_content_types`), the cache family, and the cost re-measurement the [P02d-3 package](phase-02d-delivery-log.md#customization-projection-and-cache-contract) owes this phase | P04-2 migration | Customization spec and dated package; ADR if `data_source` reads another module | Open |
| G3 | How are revision pins counted across modules, and does a customization change owe an integration event? | Customization cannot read Content or Education rows, and a Customization → Content contract that Content also calls forms a cycle. Choose among [ADR-0010](../decisions/0010-cross-module-communication.md)'s four mechanisms for the delete and deprecate guards and the stranding refusal, and answer the [integration-event question](../modules/customization/README.md#integration-event-catalogue) | P04-1 first delete or deprecate guard | Bounded ADR, on the ADR-0010 amendment precedent | Open |
| G4 | How do stored instances move between schema versions, and how does the validating bulk importer write? | ADR-0013 makes lazy migration a coded `migrate` function and bulk migration a platform-admin, audited, rate-limited operation; a tenant-authored schema has no code. Decide who migrates (tenant or platform), the mechanism, dry run, job and plural audit. The importer validates through `IJsonSchemaValidator` and the shared guards that [ADR-0043](../decisions/0043-customization-payload-validation.md) and the validation code assign to it | P04-3 first migration or import writer | ADR-0013 amendment or successor; Content spec | Open |
| G5 | What is the `ContentEntry` model? | Content module ownership; table class; draft and published representation; Pattern A or B per localized field; entry, media and course references and their resolution; the exact-revision pin through the existing Customization contract; no cross-module foreign key | P04-3 migration | Content module spec; ADR if aggregate ownership changes | Open |
| G6 | What are the page, version, publication, navigation and preview models? | `Page`, `PageVersion` and `PageBlock`; draft and published snapshots; navigation items that reference pages, courses and the catalog, where a course reference crosses into Education through one of [ADR-0010](../decisions/0010-cross-module-communication.md)'s mechanisms; publication designates its audit subject ([ADR-0044](../decisions/0044-audit-write-path.md) Amendment 6); per-locale readiness; the block localization strategy in [Page Builder](../architecture/17-page-builder.md). Preview has no carrier today: [ADR-0050](../decisions/0050-publication-and-course-content-access.md) forbids body-derived bearer URLs in previews, and every document answers `x-frame-options: DENY` | P04-4 first page or navigation migration or publish command; preview part P04-5 | New ADR | Open |
| G7 | How does the tenant root namespace admit pages and redirects? | Ownership and module of `tenant_route_slugs`; reserved segments (`courses`, `status`) and today's `/` → `/courses` entry; nested paths; the slug grammar; the CMS insertion writer and its error mapping (the Education mapping is [P02d-2's G11](phase-02d-delivery-log.md#p02d-2-accepted-answers)); redirect triggers, chains and loops; how a Phase 05 slug change interacts | P04-4 first page translation writer | Localization Standards; ADR if the registry crosses modules | Open |
| G8 | What does a per-tenant locale fallback chain cover? | P02d-4's exact-locale rule: Pattern A content is exact requested-locale data, a fallback label never authorizes reading another content translation, and neither `X-Locale` nor `Accept-Language` selects content ([P02d-4 package](phase-02d-delivery-log.md#locale-and-display-applicability)). Decide whether the chain governs labels only or content, and how API-returned messages negotiate ([Error Handling § Validation Errors](../standards/09-error-handling.md#validation-errors)) | P04-4 first stored chain, or P04-5 first CMS public read | Localization Standards; ADR if the P02d-4 rule changes | Open |
| G9 | Where does a tenant admin enter per-locale values of translatable fields, and where are untranslated gaps shown? | The question in [§ Admin Studio CMS Screens](#admin-studio-cms-screens), covering this phase's entities and the courses and lessons [Phase 02d](phase-02d-walking-skeleton.md) seeds | P04-1 first Studio screen | Phase package and a row in [Phase 06 § screen ownership](phase-06-renderer-admin-studio.md#admin-studio--screen-ownership) | Open |
| G10 | What does the public CMS read return? | [ADR-0052](../decisions/0052-anonymous-public-read-boundary.md) adds no CMS or media API, and [API Design Standards](../standards/04-api-design.md) hold a closed public route table; P02d-4's public contracts hold (masked not-found, exact locale, `no-store`, read-only public surface); the page route keeps P02d-6's metadata baseline, with canonical URLs from the verified request host ([§ Rendering boundary](#rendering-boundary-with-phase-06)). Decide one composed page document without N+1 reads, the navigation read that omits an item whose target is unpublished in the requested locale, and server-side failure containment | P04-5 first public page, navigation or media endpoint | ADR-0052 amendment or successor; Page Builder's placeholder rules, with a dated ADR-0013 amendment if its error-boundary statement no longer holds | Open |
| G11 | Which URL, markup and media-origin policy governs active sinks? | [ADR-0051](../decisions/0051-ordered-text-card-presentation.md) admits no active sink and requires this phase and Phase 05 to settle a shared URL/markup policy with Security Standards before their first producers; this phase owns the tenant media-origin allow-policy. Decide the rich-text format and sanitizer, schemes and hosts for navigation links, calls to action and Open Graph images, CSP ownership for public and Studio documents, SVG serving, `embed-html` (Phase 05 owns its sanitisation contract) and `data:` URLs, which Architecture 32 strips and Phase 05 admits for images | Before the first affected producer or active sink across P04-5, P04-6, Phase 05 and [Phase 09a](phase-09a-course-marketplace-pilot.md#inputs-and-timing), including seller preview | New ADR and Security Standards; closes jointly with Phase 05 | Open |
| G12 | How does the closed field-type set map onto the renderer primitives and `x-*` keywords? | `x-renderer` resolves against twelve primitives, `x-taxonomy` against the tenant's taxonomies, and `x-language` is admitted unresolved ([Architecture 32 § 8.1](../architecture/32-tenant-customization-model.md)); `image`, `video`, `embed-html` and `link` are accepted on save today with no URL policy. Decide the closed field-type set (the candidate is in [§ Content Type System](#content-type-system--one-concept-one-aggregate)), the `x-language` set (no seed schema declares one) and how active-sink primitives wait for G11 | P04-1 first field-type admission change | ADR-0043/0051 amendments | Open |
| G13 | Which permission keys, scopes and role defaults does CMS add? | Closed action set, with publication and preview as sub-resources (the [Customization matrix](../modules/customization/permissions.md) precedent); built-in roles exist and `Editor` holds no grant in `IdentityFoundationManifest.Version1`; content-type and taxonomy writers are Seed-only today. An assignable key needs Phase 03 G20 | Each module's first keyed endpoint: Customization P04-1, page blocks P04-2, Content P04-3, Pages P04-4, preview P04-5, Media P04-6 | Permission Standards, module matrices and a role-manifest version | Open |
| G14 | Which Content and Media operations are audited, and how? | [Audit Coverage Standards](../standards/18-audit-coverage.md) list page publication, content-type schema change and redirect change; nothing yet covers upload, deletion, media access issuance, preview, navigation, entry publication or origin-policy change. Page publication designates its subject; bulk operations write plural intents | First writer per module (P04-1, P04-3, P04-4, P04-6) and first preview (P04-5) | Module specs and Audit Coverage Standards | Open |
| G15 | What are the storage port and upload path? | No storage port exists. [ADR-0029](../decisions/0029-object-storage-seaweedfs.md)'s statement that `IStorageProvider` already abstracts the adapter was false when written, so an [ADR-0041](../decisions/0041-correcting-false-statements-in-accepted-adrs.md) erratum and dated Amendment are owed; [Architecture 06](../architecture/06-extension-model.md) calls the port `IFileStorageService`. [Media Pipeline](../architecture/16-media-pipeline.md) describes a presigned direct-to-storage PUT, while the API caps request bodies at 1 MiB and the native BFF caps input at 16 KiB. Decide presigned or proxied upload, CORS and `connect-src`, the object-key layout, MIME sniffing, malware scanning, source retention, `limits.media_storage_gb` enforcement at upload (Hard; a nightly computation cannot refuse a write), and whether `IDataExportArtifactStore` adopts the object-storage adapter, whose [ADR-0107 § 4](../decisions/0107-data-request-fulfillment-and-account-closure.md#4-artifact-custody-retrieval-and-expiry) trigger is this phase shipping the port | P04-6 first upload or finalise writer | New ADR; ADR-0029 erratum and amendment; ADR-0107 amendment if the trigger is not honoured as written | Open |
| G16 | How are public, tenant-scoped and per-user media served? | [ADR-0050](../decisions/0050-publication-and-course-content-access.md): no protected body-derived media or bearer URL in public DTOs, previews, logs or errors, and the first protected media producer enforces access on issuance and retrieval; the protected course-content evaluator belongs to Phase 07; ADR-0107's export retrieval issues no bearer URL; public responses are `no-store`, which a CDN path must reconcile | P04-6 first media URL issuance | New ADR, which may merge with G15's | Open |
| G17 | Which image library, variant set and processing rules? | The library and its licence (the backend has no dependency-licence policy, and Self-Hosted distributes the binary); variant set and formats; the synchronous or queued threshold; EXIF handling; SVG sanitisation and serving; alt text as authored, localized data. [Media Pipeline](../architecture/16-media-pipeline.md) describes a candidate profile, not a decision | P04-6 first variant writer | New ADR | Open |
| G18 | Where and how does ffmpeg run? | [ADR-0047](../decisions/0047-transactional-background-job-runtime.md): this phase uses the existing API host, adds no service and owns ffmpeg's image, process and resource limits. The runtime's single job registry is composed in Identity's infrastructure with its pools hard-coded there, and no production recurrence is registered. No container image exists; [Phase 11](phase-11-production-hardening.md) owns production images. Decide the ffmpeg build, pin and acquisition for development, CI and Self-Hosted; its licence (GPL or LGPL build, codecs); sandboxing; process-tree supervision and termination evidence; stale-output rejection; the failure policy; job recovery, which [ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md) leaves to the phase whose adapter can supply process-tree termination evidence; CPU and memory budgets; the recurrences of ADR-0047's daily media scans and per-scope jobs | P04-7 first media job definition | New ADR; ADR-0047 and ADR-0103 amendments | Open |
| G19 | Which new limits does this phase enforce, and how do they enter the Hub vocabulary? | Limit keys are the Hub's ([ADR-0045](../decisions/0045-entitlement-and-feature-flag-socket.md) Amendment 1), so a new key lands in the Hub first. Parts: (a) the coordinated Hard `LimitKey` ADR-0047 requires for transcode capacity; (b) the write-time limits in [Phase 05 § Customization runtime cost model](phase-05-education-learning-content.md#customization-runtime-cost-model) that this phase's writers reach first — block instances per page version, reference depth and resolved references, array items — each a plan-raisable key or a fixed platform ceiling | Part (b): P04-3 or P04-4, the first writer bound by it; part (a): P04-7 first media job definition | ADR-0021/0045 amendment and the Hub counterpart; Phase 05's limits table | Open |
| G20 | What are the search port and its PostgreSQL design? | [ADR-0012](../decisions/0012-search-strategy.md) gives no signatures and still names Meilisearch the engine; [ADR-0035](../decisions/0035-demand-gated-infrastructure.md) gates Meilisearch behind `ITenantSearch` with a PostgreSQL default. Decide the port shape, its owning module without cross-module SQL, the indexed kinds ([Search](../architecture/20-search.md) lists content entries and media and no page kind), `searchable` and facet keywords, the locale-to-`regconfig` mapping for an open BCP 47 locale set, and outbox-driven indexing versus generated columns. `IPlatformSearch` remains [Phase 09](phase-09-billing-integrations-analytics.md)'s | P04-8 first search port | New ADR amending ADR-0012; ADR-0035 row | Open |
| G21 | How do this phase's person-referencing stores join DSAR? | [ADR-0107 § 1](../decisions/0107-data-request-fulfillment-and-account-closure.md#1-participants): every module that adds a table holding a person reference registers a participant and a locator before its first writer, and the census covers every classified module; ADR-0107's implementation notes put each new table in the durable asynchronous store inventory or its exclusion list; [Data Protection](../architecture/23-data-protection.md) expects this phase's first PII categories. Uploaded bytes, file names and EXIF/GPS need a classification and an export and erasure treatment | First person-referencing table per module (P04-3, P04-4, P04-6) | Data Protection and module specs; ADR-0107 amendment if the contract changes | Open |
| G22 | Who owns the tenant-side custom-domain submission surface? | [ADR-0022](../decisions/0022-custom-domain-tls.md), [ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) (`POST /api/v1/internal/tenants/{id}/custom-domains` through `IHubTenantSync`) and [Architecture 27](../architecture/27-custom-domain-tls.md) §§ 8 and 11 place a Studio submission screen in this phase; [Phase 06 § screen ownership](phase-06-renderer-admin-studio.md#admin-studio--screen-ownership) places registration in the operator portal and gives Studio read-only status. Neither `IHubTenantSync` nor the Hub endpoint is implemented. Decide the owner with the Hub | Any tenant custom-domain surface; answered no later than P04-6's decision pass, so that a surface assigned here lands in a named packet before exit | ADR-0022 amendment with the Hub, or a packet under the existing ADRs; the Phase 06 row | Open |
| G23 | Which new aggregates are `[OrganizationScoped]`? | Decides columns, RLS policies ([Database Standards](../standards/05-database.md)) and query filters for every new table; slug keys stay flat ([§ Localization and Slug Uniqueness](#localization-and-slug-uniqueness)) | Each first migration, P04-2 to P04-7 | Database Standards table classes; module specs | Open |
| G24 | How do this phase's Studio editors and uploads reach the API? | The native BFF admits closed unions (`BFF_POST_PATHS`, `NativeOperation`, `PageView`) with 16 KiB input, 256 KiB default responses and per-visitor budgets ([ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md), [ADR-0079](../decisions/0079-bounded-identity-administration.md)). [ADR-0110](../decisions/0110-bounded-export-download-and-retained-continuation.md#download-contract) allows 1.5 MiB only for two export batch responses. [Frontend Architecture § Admin Studio](../standards/07-frontend-architecture.md#admin-studio) requires separate admission for data-heavy editors. | P04-1 first CMS Studio screen and each later editor in P04-2 to P04-4 and P04-6, including uploads | New ADR in the ADR-0078/0079 class | Open |
| G25 | Which real subjects and journeys prove phase exit? | Every deliverable and criterion with actual subjects on both seed tenants, the [vertical-slice](../architecture/19-mvp-vertical-slice.md) re-run, inherited catalogue obligations without skips or empty censuses, accessibility evidence per UI packet and complete source-bound CI evidence, indexed in a `phase-04-exit-evidence.md`. The [seed-tenant workflow](../../.claude/skills/seed-tenant/SKILL.md) expects this phase's CMS shapes in the Seeder, which converges through the request pipeline; decide which shapes it seeds for the two tenants and which stay test fixtures | The first packet that seeds a CMS shape; P04-9; packets retain their own proof | Phase package and exit evidence index | Open |
| G26 | How does CI absorb this phase's suites and fixtures? | [ADR-0105](../decisions/0105-ci-selector-filter-and-argument-bounds.md) records twelve ordinary shards as the Accepted upper count; fixture images are pulled inside a bounded setup window; no object-storage or ffmpeg fixture exists | The first packet whose suites exceed the accepted shard plan or add a fixture image | ADR-0063/0105 successor where a bound changes; the shard plan | Open |

### Entry and activation boundaries

- Re-verify this register before P04-1's decision pass. Its first commit records
  acceptance of G1, G3, G9, G12, the Customization parts of G13 and G14 and the
  first-screen part of G24. Apply Phase 03 G20 before the first affected change.
- No table, permission key, active sink, public route, job definition or Studio screen
  lands before its gate is Accepted. A dormant adapter or an unused migration is a first
  writer.
- Inherited and not reopened: the [content-type quota](#content-type-quota-accounting);
  the exact-revision contract and the Education slug mapping accepted in
  [P02d-2](phase-02d-delivery-log.md#p02d-2-accepted-answers); ADR-0027's localization
  foundation; the ADR-0047 runtime; and ADR-0107 § 1's participant-before-first-writer
  rule.
- Closed sets are deliberate. Public route, SDK and BFF unions, renderer and block keys,
  job manifests, the locator census and the async-store inventory are pinned by equality
  tests; each addition edits its pin in the same commit and never loosens it. A
  module's first handler and first migration chain also join the API host's MediatR
  scan list, the `make migrate` loop in its required order and the integration suite's
  `MigrationChains`; the chain lands under `Persistence/Migrations`, where the coverage
  tests look.
- New migrations do not copy `pg_current_xact_id()::text::xid`, which fails once a
  cluster passes its first transaction-id epoch
  ([Phase 03 record](phase-03-delivery-log.md#p03-10--owed-adr-amendments-and-maintainer-decisions-2026-11-23),
  item 12).
- Each UI packet carries its own accessibility evidence; Studio screens are not deferred
  to the last packet.

### Rendering boundary with Phase 06

[Phase 06](phase-06-renderer-admin-studio.md) completes the public renderer this phase
starts. Phase 04 demonstrates a published tenant page through its own production
route. Phase 06 consumes that contract for full tenant-site composition. The split:

| Concern | Phase 04 | Phase 06 |
|---|---|---|
| Published page | The public CMS read contract and a minimum production route that renders a published page through the two-tier resolver for the blocks this phase registers | The complete resolver over every registered key; catalog and course pages composed from tenant blocks |
| Placeholders and failure containment | `UnknownVersionBlock`, `UnknownBlock` and per-block failure containment on that route | Full placeholder coverage across every renderer surface |
| Preview | Draft page preview through that renderer, under G6 | Preview of draft courses and lessons; the Studio preview pane |
| Media and markup | The first active media and markup sinks, under G11 | Coverage of later sinks backed by the same contract |
| Metadata | The page's localized title as its document title and the metadata baseline P02d-6 delivered under its G40: verified live host and local segments, actual eligible alternates; authored SEO fields are stored and edited here | Rendering authored SEO titles and descriptions, a stored canonical host, Open Graph, sitemap, `robots.txt` |
| Navigation | Model, editor and public read | Header and footer rendering |
| Redirects | Model and automatic creation on slug change | Serving redirects; tenant-authored error pages |
| Block registry | Its own Tier-1 keys, entered registry-first under [Phase 06's rules](phase-06-renderer-admin-studio.md#block-registry--one-canonical-location) | Reconciliation of every key kind, `card-grid` included |
| Studio | This phase's CMS editors, admitted under G24 | Consolidation, information architecture and branding |

Phase 02d's out-of-scope rows assign the complete resolver, the full placeholders and
the preview of draft courses and lessons to Phase 06; this boundary keeps them.

### Content Type System — one concept, one aggregate

The corpus modelled a content-type schema twice: a `ContentType` under **Content** and
`TenantContentType` under **Tenant Customization** — the same aggregate with two owning
modules, two write paths, two validators and two permission keys.

**`TenantContentType` survives.** It is the only aggregate in LearnStack that declares a
content shape. It lives in `LearnStack.Modules.Customization`, shipped in
[Phase 02a Packet 8](phase-02a-kernel-tenancy.md), and gains its editor and runtime
surface here. `ContentType` is removed rather than renamed: the
[Domain Model](../architecture/02-domain-model.md), the glossary and
[Search](../architecture/20-search.md)'s `content_type_key` mapping resolve to
`TenantContentType`, and no code type re-creates it.

The Content module keeps the half that is genuinely its own:

- `ContentEntry` — an instance of a content shape, with draft and published states. It
  stores `content_type_key` and `schema_version` as plain columns and validates its
  `data` payload against the referenced schema revision on every write.
- **No database foreign key crosses the module boundary.** `content_entries` belongs to
  the Content module and `tenant_content_types` to Customization. Every table lives in
  the single `public` schema ([Database Standards](../standards/05-database.md)), so the
  boundary is the module, not a schema: a foreign key between them would be exactly the
  cross-module join [ADR-0010](../decisions/0010-cross-module-communication.md) forbids.
  The reference is validated through Mechanism #1 — an application contract in
  `Customization.Application.Contracts` that resolves a `(tenant_id, key,
  schema_version)` tuple to its JSON Schema and reports whether the revision is still
  publishable. P02d-2's lesson writer already consumes the uncached exact-revision
  application interface: new bindings require Active; existing-pin writes permit
  Active or Deprecated. P02d-3 supplies the separate generation-keyed display
  projection. These accepted G12 contracts are owned by the
  [Customization module](../modules/customization/README.md).
- Referential integrity is therefore enforced in the application, and the failure mode
  is explicit: deleting a schema revision requires a zero-instance count across the
  tenant, per [ADR-0013](../decisions/0013-page-block-schema-versioning.md). G3 decides
  how Customization learns that count without reading another module's rows.

Also in scope:

- `TenantContentType` JSON Schema editor in Admin Studio; the schema is validated as a
  schema on save, not merely stored.
- Authored field ordering and per-locale field-label editing under
  [ADR-0051](../decisions/0051-ordered-text-card-presentation.md), preserving the
  ordered `x-fields` contract and localized visible labels when extending the
  plain-text profile to richer primitives.
- The customization revision lifecycle — revise, publish, deprecate, delete and rename,
  with their Studio controls — under G1. Per-band taxonomy editing is delivered with
  [Phase 05](phase-05-education-learning-content.md#admin-studio-education-screens)
  and consolidated by [Phase 06](phase-06-renderer-admin-studio.md#admin-studio--screen-ownership).
  Existing exact revision pins remain readable.
- Built-in primitive field types composed by the JSON Schema. The set is closed and
  changes only with a LearnStack release; G12 fixes it, starting from the candidate
  text, rich text, number, boolean, date/time, media reference, entry reference,
  select / multi-select and JSON / object, and maps it onto the renderer primitives and
  `x-*` keywords.
- **The closed set of languages a `code` field may declare**, and the `x-language`
  resolution that then refuses an unknown one on save. Phase 02a Packet 8 resolves
  `x-renderer` and `x-taxonomy` against registries that exist and admits `x-language`
  unresolved, because nothing decides which languages LearnStack renders until the
  field type that carries one lands here
  ([32 § 8.1](../architecture/32-tenant-customization-model.md)).
- `ContentEntry` CRUD per type, with draft and published states.
- Schema-version instance migration and the **validating bulk importer**
  ([ADR-0043](../decisions/0043-customization-payload-validation.md),
  [Architecture 32 § 12](../architecture/32-tenant-customization-model.md#12-phasing)),
  under G4. Content arriving outside a request body passes the same validator and
  shared guards a request write does. ADR-0013 makes bulk migration a platform-admin
  operation; who runs it for a tenant-authored schema is G4's.
- Whether a customization change owes an integration event, per
  [the Customization spec § Integration-event catalogue](../modules/customization/README.md#integration-event-catalogue),
  under G3.

A content entry's fields are its content type's schema. `TenantCustomFieldDef`
([ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md)) attaches
custom fields to built-in entities — Membership today, the later targets in
[Architecture 32 § 5](../architecture/32-tenant-customization-model.md#5-custom-fields-on-built-in-entities)
— and `ContentEntry` is not one of them, because a second field mechanism on a
tenant-defined shape would re-create the duplication this section removes.

### Content-type quota accounting

**Accepted — 2026-10-19, @cemil.** The maintainer approved the accounting below
before implementation. The existing registration command did not enforce
`LimitKeys.MaxCustomContentTypes`; the registered key alone was not a write-time
quota. The correction implements this rule in that shared writer.

The rule counts distinct, nondeleted, tenant-authored content-type keys.
Schema revisions share one slot; the built-in `card` definition uses none. A soft
deletion frees a slot only when no nondeleted revision of that custom key remains.
The unlimited entitlement or a limit of `-1` removes the ceiling; zero permits
no new custom key. Existing revisions remain writable at the ceiling. A new key's
count and insert serialize under one tenant-wide transaction advisory lock;
per-key locks alone cannot prevent two different keys exceeding the quota.

The rule is delivered in the shared registration writer, with refusal and allowance
controls, revision, default and deletion accounting, tenant isolation and a concurrent
PostgreSQL count/insert proof; the
[P02b-4 merge closeout](phase-02b-delivery-log.md#p02b-4-merge-and-closeout-2026-10-19)
records it. This phase inherits the rule and does not reopen it. The first delete
command (G1) must keep the soft-deletion clause true, and G2 decides how
`limits.max_page_block_definitions` is counted.

### Customization Key Shape and Immutable Schema Versions

[ADR-0013](../decisions/0013-page-block-schema-versioning.md) requires immutable
versioned schemas: a breaking change ships as a new `schemaVersion` and the previous
version stays supported while any instance references it.
[Tenant Customization Model § 11](../architecture/32-tenant-customization-model.md#11-hard-architectural-invariants)
and [Phase 02a Packet 8](phase-02a-kernel-tenancy.md#delivery-record-packet-8)
already implement the versioned key for content types and taxonomies. The earlier
`UNIQUE (tenant_id, key)` design would have rejected the second revision of a concept;
this phase extends the corrected shape to its new aggregates.

The key shape LearnStack ships, for every versioned customization aggregate
(`TenantContentType`, `TenantPageBlock`, and `TenantLessonItemType` when
[Phase 05](phase-05-education-learning-content.md) adds it):

| Constraint | Purpose |
|---|---|
| `UNIQUE (tenant_id, key, schema_version)` | Identity of one immutable schema revision |
| `UNIQUE (tenant_id, key) WHERE status = 'Active' AND deleted_at IS NULL` (partial index) | At most one publishable revision per concept, and a retired one releases its key |

`(tenant_id, key)` names the concept; `(tenant_id, key, schema_version)` names the
revision. The partial index preserves what § 10's rule was actually protecting — a
tenant cannot have two live definitions of `vocabulary-list` — without forbidding the
version history the ADR requires.

Immutability is scoped precisely, because ADR-0013 permits additive edits within a
version and the corpus does not currently say which edits those are. The first rule and
the status sequence are settled; the rest is the candidate G1 starts from:

- The **validation contract** of a `(tenant_id, key, schema_version)` tuple is
  immutable after first publish. Any change a stored instance could fail — a removed
  field, a narrowed type, a new required field, a tightened enum — raises
  `schema_version`.
- Candidate: strictly additive changes — an optional field with a default, a widened
  enum, a new facet — raise `schema_revision` within the same `schema_version`.
  Instances pin `schema_version` only; `schema_revision` is not part of any unique key.
  The shipped `TenantContentType.ReviseSchema` permits body changes only while the
  row is `Draft`; this counter does not permit mutating a published schema body
  ([Customization spec § Risks and open questions](../modules/customization/README.md#risks-and-open-questions)).
- Candidate: the classification is not left to the author's judgement. On save, a
  server-side diff of the submitted schema against the current revision refuses an
  additive claim that removes or narrows anything.
- `status` moves `draft → active → deprecated`. Which columns stay mutable after first
  publish — `status` and presentation metadata are the candidate — and which save-time
  checks a presentation edit repeats are G1's.

[ADR-0043 § 6](../decisions/0043-customization-payload-validation.md#6-there-is-no-compiled-validator-cache)
deliberately leaves the lifecycle stage of a `schema_revision` bump unresolved. G1
answers it before the editor's revision workflow is implemented or extended to this
phase's new customization aggregates, including how additive changes after publication
fit the versioned identity and published-history requirements above.

### Page Model

- `Page`, `PageVersion` (draft and published snapshots), `PageBlock` instances inside a
  version, under G6.
- Per-locale slugs and SEO metadata through the side-table pattern below.
- Locale readiness — which locales a page is publishable in.
- Draft / publish workflow, draft preview through this phase's renderer (G6), and a
  `Redirect` model that the CMS auto-creates when a published slug changes (G7).
- Page publication is a MUST-class audited act that designates its subject (G14), and a
  page's author references join DSAR (G21).

### Localization and Slug Uniqueness

[Phase 02d](phase-02d-walking-skeleton.md) already ships the side-table pattern for
`Course` and `Lesson`, with the constraint below, and
[Localization Standards § Pattern A](../standards/08-localization.md) already publishes it
as the rule every translation table follows. This phase applies that rule to every routable
entity it introduces — `Page`, `ContentEntry`, `Redirect`, navigation items — and adds the
one thing a per-table constraint cannot do.

- Every `<entity>_translations` table carries `tenant_id` as a real column and declares its
  own Row Level Security policy. Row Level Security is per table; it is not inherited
  through a parent check constraint, and a translation table without a policy is
  unprotected while holding the title and the slug.
- Slug uniqueness is `UNIQUE (tenant_id, locale, slug)` — **flat across organizations**.
  `organization_id` is not in the key. Two reasons, and the second survives fixing the
  first: a nullable column in a standard `UNIQUE` constraint does not constrain the rows
  where it is null, because PostgreSQL treats nulls as distinct — so
  `UNIQUE (tenant_id, organization_id, locale, slug)` constrains no tenant-wide row at all;
  and even repaired with `NULLS NOT DISTINCT`, an organization-scoped row and a tenant-wide
  row could still claim one slug, while a host resolving to `(tenant_id, organization_id)`
  serves **both** tiers and would have to pick a winner at render time. Preferring the more
  specific row is an unauthored slug change at a stable URL with no redirect — the failure
  [Localization § Risks](../architecture/12-localization.md) already calls breaking.
- The per-locale primary key `(<entity>_id, locale)` stays. It expresses "one translation
  row per entity per locale" and is not the slug constraint.
- Entity types that share one URL segment namespace — `Page` and `Redirect` both live at
  the tenant root — resolve through a single `tenant_route_slugs` registry keyed
  `UNIQUE (tenant_id, locale, path)`, on the same flat namespace and for the same reason.
  Per-table uniqueness cannot see across tables, and a page silently shadowing a redirect
  is the same class of defect as an organization row shadowing a tenant-wide one. G7
  decides the registry's owner, its reserved segments and the slug grammar.
- A slug collision returns `Result.Fail(business_rule_violation, …)` from the command
  responsible for the conflicting write. It names the conflicting entity when the
  caller may read it — tenant-wide rows and the caller's own organization's rows both
  qualify under the canonical policy — and
  otherwise names only the slug and the locale, because naming a row in another
  organization would leak across the boundary Row Level Security exists to hold. It is
  never resolved by picking a winner at render time.

The Education mapping is delivered:
[P02d-2's G11](phase-02d-delivery-log.md#p02d-2-accepted-answers) has
`AddCourseTranslationCommand` and `AddLessonTranslationCommand` map their named
localized-slug constraints to `business_rule_violation` at insertion, and publication
reserves no slug. The CMS insertion writer and its error mapping are G7's, named before
implementation.

Also in scope: the `/{locale}/{slug}` routing shape, per-locale publish readiness, and
locale negotiation from `Accept-Language` for API-returned messages
([Error Handling Standards § Validation Errors](../standards/09-error-handling.md#validation-errors)).
A per-tenant locale fallback chain is G8: P02d-4's exact-locale rule makes Pattern A
content exact requested-locale data, and a fallback label never authorizes reading
another content translation. Frontend UI messages consume Accepted ADR-0027's separate
whole-catalogue fallback contract; that fallback never changes the admitted content
locale. Public route admission remains signed-source and live-membership based;
`Accept-Language` is not route authority.

### Page Blocks — Two-Tier Registry

The page-builder resolver consults two tiers in order
([Page Builder](../architecture/17-page-builder.md)):

**Tier 1 — built-in primitive blocks**, code-registered, a closed set that changes only
with a LearnStack release. G2 fixes the keys this phase registers, starting from the
candidate:

- Hero, rich text, image, video, CTA.
- Feature list, FAQ, testimonial.

Each key enters [Page Builder](../architecture/17-page-builder.md) before the code,
under [Phase 06's registry rules](phase-06-renderer-admin-studio.md#block-registry--one-canonical-location),
whose frontend test asserts that the shipped registry and the registry documents agree.

**Tier 2 — tenant-defined blocks** via `TenantPageBlock` rows. A tenant declares a JSON
Schema plus a composite-renderer key from the closed set in
[Architecture 32 § 2](../architecture/32-tenant-customization-model.md#2-generic-primitive-renderers)
— `default-card`, `content-list`, `media-gallery` and `rich-page` are registered in the
frontend today — for example `vocabulary-list` → `content-list`; the runtime reads the
schema, queries the data, and dispatches to the chosen composite. `card-grid` is in no
registry; Phase 06 settles it. There are **no vertical-prefixed block keys in code** —
a tenant's "vocabulary list" is a row, not an identifier.

**`TenantPageBlock` lands here in full**, moved out of
[Phase 02a Packet 8](phase-02a-kernel-tenancy.md), which now ships only
`TenantContentType` and `TenantLevelTaxonomy`. This phase owns the aggregate, its
migration under the key shape above, its Studio editor, its cache family, and its path
through this phase's renderer. Packet 8 kept the two aggregates the walking skeleton
needs to render two tenants; a block aggregate with no editor, no renderer and no
consumer for two phases is schema shipped ahead of its rules — and the versioning
rules are decided in this phase.

The block system ships with:

- Versioned block schemas under the `(tenant_id, key, schema_version)` shape above.
- Safe rendering on this phase's page route: known key and version renders the
  component, known key with an unknown version renders `UnknownVersionBlock`, an unknown
  key renders `UnknownBlock`, and a failure in one block degrades to its placeholder
  without taking the page down. G10 decides the server-side containment mechanism,
  because a React error boundary does not catch a server render.
- Per-tenant block enablement through the existence of the `TenantPageBlock` row itself
  — there is no separate flag table.
- `limits.max_page_block_definitions`, a Hard limit the Hub already defines, enforced at
  write time under G2.
- A schema-driven editor form serving both tiers from the same code path.

### Navigation

- Header and footer menus, nested menu items.
- External links, internal page references, course and catalog references.
- Menu items are localized through the same translation pattern as pages, and a menu
  item pointing at an unpublished page in the requested locale is omitted from the
  public navigation read rather than rendered as a dead link.
- This phase ships the model (G6), the editor and the public read (G10); rendering
  header and footer menus is Phase 06's.

### Media Library and the Transcoding Pipeline

This phase owns the full media and storage surface below.

[ADR-0107 § 4](../decisions/0107-data-request-fulfillment-and-account-closure.md#4-artifact-custody-retrieval-and-expiry)
keeps DSAR export artifacts in `PostgresDataExportArtifactStore` and names this phase
the owner of an object-storage adapter, triggered when this phase ships its storage
port. Shipping the port fires that trigger, so G15 decides whether
`IDataExportArtifactStore` adopts the adapter, or records with a dated ADR-0107
amendment why it does not. The media library itself is a DSAR participant under
ADR-0107 § 1 (G21).

Storage and asset management:

- Upload to SeaweedFS through the storage port G15 names
  ([ADR-0029](../decisions/0029-object-storage-seaweedfs.md)), under the object-key
  layout G15 fixes with G23's scoping;
  [Media Pipeline](../architecture/16-media-pipeline.md) describes the candidate.
- `MediaAsset` and `MediaVariant`, asset metadata, folder and tag organisation, image
  dimensions, file-type validation, size limits, and `limits.media_storage_gb` (Hard)
  enforced at upload. `limits.media_bandwidth_gb_per_month` (Soft) is measured, not
  refused, because a visitor spends it.
- Public / tenant-scoped / per-user access tiers and the public asset URL strategy,
  under G16.

  Accepted [ADR-0050](../decisions/0050-publication-and-course-content-access.md)
  makes protected Education media an explicit first-producer boundary: public DTOs
  emit no protected bearer URL; issuance and retrieval require effective access.
  The protected course-content evaluator belongs to Phase 07. The first
  active URL/markup sink also needs the shared safety contract named in ADR-0051.
  This phase owns the tenant media-origin allow-policy: approved origin provenance,
  permitted schemes/hosts and enforcement at authored URL validation and the first
  active media sink. G11 settles the policy before introducing that sink; Phase 02d's
  inert plain-text fields authorize no media URL or markup.

**This phase owns the media processing pipeline.** No other phase does:
[Media Pipeline](../architecture/16-media-pipeline.md) describes `IVideoTranscoder`,
ffmpeg workers, HLS renditions and a managed-service scale path, while
[Phase 08c](phase-08c-classroom.md) explicitly states that classroom recordings are
*not* transcoded there. Media is authored in this phase, so the pipeline belongs here.
Media Pipeline's numbers — variant widths, formats, thresholds, rendition ladders,
retention days — are candidates for G15 to G18, not decisions.

- **Images** — `IImageProcessor` under G17, which fixes the library, the variants, the
  synchronous or queued threshold, EXIF handling and SVG treatment. Media Pipeline's
  candidate is in-process, strips EXIF except orientation and sanitises SVG of scripts,
  external references and event handlers before it is ever served.
- **Video** — `IVideoTranscoder` in `LearnStack.SharedKernel`, with an **ffmpeg-backed
  worker as the default implementation**: `ffprobe` metadata and the outputs G18 fixes,
  whose candidate is HLS renditions, a poster image and a sprite-sheet strip. It runs
  in the existing API host on its own dispatch pool, because ADR-0047 adds no service
  for it; a separate worker host needs a named extension of credential confinement.
  G18 decides how the ffmpeg binary is built, pinned and acquired for development, CI
  and Self-Hosted, and how its version is asserted at startup.
- **The managed alternative is not built here.** Mux, AWS MediaConvert and Cloudflare
  Stream sit behind the same `IVideoTranscoder` port and land in
  [Phase 11](phase-11-production-hardening.md), on the demand-gating discipline of
  [ADR-0035](../decisions/0035-demand-gated-infrastructure.md), under the trigger:
  in-house transcode backlog or per-minute cost exceeds the managed alternative. Until
  that trigger fires there is one implementation, and adopting a managed service is a
  composition-root change.
- Whether source files are retained so that an encoding-profile change can be
  replayed, for how long and where, is G15's.
- Transcoding is a per-tenant resource cost. Concurrent transcode jobs per tenant are
  bounded by the coordinated Hard `LimitKey` ADR-0047 requires, which enters the Hub's
  vocabulary first (G19).

The [ADR-0047](../decisions/0047-transactional-background-job-runtime.md) runtime is
delivered: prepare/execute/finalize, dedicated dispatch slots, tenant reservations and
recurrence/fan-out. This phase supplies ffmpeg/process-tree supervision, stable
operation/artifact reconciliation and positive quiescence evidence, the media
definitions and recurrences, the production capacity group and its coordinated limit,
and the job-recovery decision
[ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md) assigns to the
first adapter that can supply process-tree termination evidence.
CPU/memory/process budgets are this phase's responsibility; dedicated queue slots alone
do not isolate those resources. Actual media cancellation, stale-output rejection,
tenant limits and the scan, orphan and retention flows G15 and G18 accept are proved
before exit (C23).

### Search — the port and its PostgreSQL default

[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) demand-gates Meilisearch
behind `ITenantSearch`, with a PostgreSQL full-text default. This is the first phase
with tenant CMS content to index, so the port and its default land here.
Marketplace discovery uses the
[Phase 09a public projection](../architecture/34-course-marketplace-scoping.md#public-catalog-and-search).

- `ITenantSearch` in `LearnStack.SharedKernel`.
  [ADR-0012](../decisions/0012-search-strategy.md) specifies no signatures and still
  names Meilisearch the engine; G20 decides the port shape in a new ADR that amends it.
- A PostgreSQL full-text implementation over the kinds G20 accepts. A
  generated `tsvector` column and GIN index per locale is the candidate; G20 decides
  the locale-to-`regconfig` mapping for an open locale set, where a fixed column per
  locale would need a migration for every new locale.
- The mandatory `tenant_id` predicate is composed **inside** the implementation, not by
  callers, along with the organization term where the entity is organization-scoped.
  Direct SQL search from a handler is forbidden.
- Cross-tenant search isolation is asserted by integration test from this phase, not from
  [Phase 09](phase-09-billing-integrations-analytics.md).
- `IPlatformSearch`, the audited cross-tenant path for legal hold and abuse
  investigation, is Phase 09's. This phase has no consumer for it, and its authority is
  an operator act under [ADR-0101](../decisions/0101-platform-operator-authority.md).
- Meilisearch is **not** built here. Its trigger — search quality or scale exceeds
  PostgreSQL full-text — is expected to fire in Phase 09.

### Hosts and Canonical URLs

An anonymous page load, and the URLs it renders, never depend on a control plane being
reachable. Tenant resolution reads `platform_host_to_tenant` through
`IHostToTenantResolver` and never calls the Hub
([ADR-0034](../decisions/0034-hub-contract-surface-invariant.md)); this phase is its
first substantial consumer. That port maps a host to a tenant; it does not say which
host is a tenant's primary. This phase's page route keeps the metadata baseline P02d-6
delivered — canonical URLs from the verified request host — and a stored primary host
for canonical URLs and redirect targets is Phase 06's SEO work, which needs a
Hub-projected primary flag. This phase reads `platform_host_to_tenant` and never
writes it.

Tenant custom-domain submission is G22.
[ADR-0022](../decisions/0022-custom-domain-tls.md),
[ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) and
[Architecture 27](../architecture/27-custom-domain-tls.md) place a Studio submission
screen, proxied through `IHubTenantSync`, in this phase;
[Phase 06](phase-06-renderer-admin-studio.md#admin-studio--screen-ownership) places
registration in the operator portal and keeps Studio's read-only status viewer. Neither
the adapter nor the Hub endpoint exists yet.

### Admin Studio CMS Screens

- Content type list and detail: JSON Schema editor, revision history, the save-time
  classification G1 accepts, sample-data preview.
- Content entry list and detail: schema-driven form derived from the active revision.
- Page list and detail.
- Page builder / editor: two-tier block picker, reorder, schema-driven form, inline
  preview through this phase's renderer.
- Page-block editor: `TenantPageBlock` CRUD — schema, composite renderer key, version
  lifecycle.
- Media library with upload, folders, variant status, and transcode job state.
- Navigation editor.
- Publish and preview controls, including per-locale readiness.
- Tenant custom-domain settings, if G22 assigns them to this phase.

Every screen is admitted through G24 and carries its own accessibility evidence.

**G9, answered in this phase's decision pass before its first Studio screen:** where a
tenant admin enters the per-locale values of translatable fields — titles, bodies,
slugs, SEO metadata — for this phase's entities and for the courses and lessons
[Phase 02d](phase-02d-walking-skeleton.md) seeds. The candidates are each entity's own
editor (this phase's screens here,
[Phase 05](phase-05-education-learning-content.md)'s for courses and lessons) or a
separate translation screen. The answer is recorded as a row in
[Phase 06 § Admin Studio — screen ownership](phase-06-renderer-admin-studio.md#admin-studio--screen-ownership),
together with where untranslated gaps are shown, per
[Localization § Risks](../architecture/12-localization.md#risks).

The visual drag-and-drop schema builder is [Phase 06](phase-06-renderer-admin-studio.md);
this phase ships the picker-and-reorder Studio MVP the page-builder architecture
describes.

## Deliverables

Every row is mandatory. Its packet owns implementation and the linked criteria identify
observable proof; a later packet completes dependent end-to-end paths.

| ID | Delivered result | Packet | Completion criteria |
|---|---|---|---|
| D01 | Customization revision lifecycle — revise, publish, deprecate, delete, rename and stranding guards — under G1, including how an edit is classified and which post-publish edits repeat their save-time checks | P04-1 | C04–C06 |
| D02 | Protected non-Seed Customization writers with their permission keys, role defaults and audit rows | P04-1 | C02, C19 |
| D03 | Closed field-type and `x-language` sets enforced on save | P04-1 | C07 |
| D04 | `TenantPageBlock` complete: aggregate, migration, Tier-1 keys, page-block quota, cache family and editor | P04-2 | C03, C08 |
| D05 | Content module: `ContentEntry` with draft and published states, translations and references, module spec, permission and audit matrices | P04-3 | C01, C09, C19 |
| D06 | Schema-version instance migration and the validating bulk importer | P04-3 | C10 |
| D07 | Page, page version, `tenant_route_slugs`, redirect and navigation models with their editors and publish controls; translation tables carrying `tenant_id` and their own RLS policy | P04-4 | C11–C14 |
| D08 | Public CMS read contract, versioned per [ADR-0024](../decisions/0024-api-versioning-policy.md) | P04-5 | C15 |
| D09 | Minimum page renderer with placeholders, per-block failure containment and draft preview | P04-5 | C16, C17 |
| D10 | Shared URL/markup policy and the tenant media-origin allow-policy, enforced at authoring and at active sinks | P04-5, P04-6 | C18 |
| D11 | Storage port and adapter, upload and finalise, `MediaAsset` and `MediaVariant`, image processing, access tiers, the media-storage limit and the media library editor; the ADR-0107 adapter decision recorded | P04-6 | C21, C22 |
| D12 | `IVideoTranscoder` with its ffmpeg-backed default, media job definitions and recurrences, the coordinated concurrency limit and the job-recovery decision | P04-7 | C23 |
| D13 | `ITenantSearch` with a PostgreSQL full-text implementation over the kinds G20 accepts, tenant-filtered inside the port | P04-8 | C24 |
| D14 | DSAR participants, locators and PII categories for every person-referencing store this phase adds | P04-3, P04-4, P04-6 | C25 |
| D15 | CMS/Studio UI messages extending the ADR-0027 foundation, with complete supported catalogues and checked ICU/callsite coverage | Each UI packet | C20 |
| D16 | A single content-shape aggregate: no `ContentType` declared in the corpus or the code | P04-3 | C26 |
| D17 | Exit evidence index, vertical-slice re-run and inherited catalogue obligations | P04-9 | C27 |
| D18 | G22's owner recorded; if it is this phase, the tenant custom-domain settings surface through `IHubTenantSync` | The packet G22 names, P04-6 at the latest | C28 |

## Completion Criteria

Every criterion needs a legitimate positive and a negative that isolates the claimed
control. Isolation runs on real PostgreSQL as `learnstack_app`, never as the owner,
across both seed tenants and, where a table is organization-scoped, two organizations of
one tenant. Test-only endpoints, fake grants or empty scans do not establish shipped
behaviour. A criterion that cites a gate is checked against that gate's accepted answer.

| ID | Observable proof | Packet evidence |
|---|---|---|
| C01 | A tenant admin creates a new `TenantContentType` from Studio with a JSON Schema, creates entries against it, and references those entries from a page — **without any LearnStack code change**. The same editors and rendering pipeline serve both [Phase 02a Packet 7](phase-02a-kernel-tenancy.md) seed tenants with completely different content-type and page-block sets, with no code branching on tenant identity. | P04-1–5 |
| C02 | Every new endpoint and Studio action is classified. An underprivileged principal, a foreign tenant or organization and a guessed identifier refuse before handler dispatch; role defaults match G13's grants; the first assignable key passes the OpenAPI gate under the accepted Phase 03 G20 answer. | Each writer packet |
| C03 | A tenant admin creates a `TenantPageBlock` that dispatches to a built-in composite renderer — again, **without any LearnStack code change**. `limits.max_page_block_definitions` refuses a new definition at its Hard limit and admits it when raised or unlimited. | P04-2 |
| C04 | Publishing a breaking schema change creates `schema_version = 2`, leaves existing instances rendering against version 1, and does not violate a unique constraint — for content types and for page blocks. | P04-1, P04-2, P04-3, P04-5 |
| C05 | If G1 admits additive edits within a `schema_version`, an edit classified as additive that in fact removes or narrows a field is rejected at save time with the offending field named; otherwise no body change reaches a published revision. | P04-1 |
| C06 | At most one `Active` revision exists per `(tenant_id, key)` for every versioned customization aggregate, asserted by an integration test that attempts to activate a second. A newly registered concept may hold only drafts; publishing leaves the selected revision Active and any incumbent Deprecated. Deprecate, delete and rename follow G1; a deletion or deprecation that would strand pinned instances refuses under G3; deprecating or revising a definition preserves existing exact pins; a post-publish presentation change, where G1 admits one, repeats the checks G1 names. | P04-1, P04-2 |
| C07 | The closed field-type and `x-language` sets refuse an unknown type or language on save; an active-sink primitive is refused until G11's policy admits it. | P04-1 |
| C08 | The page-block cache family is invalidated by publication and never serves another tenant's definition; the family-wide load cost is re-measured against the P02d-3 baseline and recorded. | P04-2 |
| C09 | Entries validate against their pinned revision on every write; draft and published states are separate; references resolve within the accepted depth, refuse cycles and never cross tenants; `content_entries` carries no foreign key to a Customization table. | P04-3 |
| C10 | Instances move between schema versions only through G4's mechanism, with the dry-run, job and audit evidence G4 specifies. The bulk importer refuses an invalid row through the same validator and guards a request write uses, and an oversized import is bounded. | P04-3 |
| C11 | Two different courses in one tenant cannot reserve the same locale/slug pair: a course translation reserves its slug on insertion, including while draft. The same uniqueness rule holds for a page and a redirect competing for one root path, and for an organization-scoped entity competing with a tenant-wide one. An integration test attempts all three and the database rejects each, connected as `learnstack_app`. The reporting command returns `Result.Fail(business_rule_violation, …)` with the disclosure rules above; for courses and lessons the delivered [G11 answer](phase-02d-delivery-log.md#p02d-2-accepted-answers) applies, and CMS names and verifies its own insertion writer under G7. | P04-4 |
| C12 | When the conflicting row belongs to another organization, the failure names the slug and the locale but not the row — asserted by a test, because the constraint is enforced with Row Level Security bypassed and the handler has to make that choice deliberately. | P04-4 |
| C13 | A page and a course in **different** tenants may hold the same slug, and each host serves its own. | P04-4, P04-5 |
| C14 | Changing a published page's slug creates a redirect from the previous path with no chain or loop; reserved segments refuse; a navigation item whose target is unpublished in the requested locale is absent from the public navigation read. | P04-4, P04-5 |
| C15 | Anonymous CMS reads use only G10's accepted routes and keep the inherited public contracts — masked not-found, the locale rule as G8 leaves it and the caching rule as G10 and G16 leave it — with no draft content and no protected media URL. The route table, SDK and OpenAPI document change together, and a published page renders with the Hub unreachable. | P04-5 |
| C16 | A page can contain multiple renderable blocks across both registry tiers. A block whose key no registry resolves renders `UnknownBlock` and a known key with an unknown version renders `UnknownVersionBlock` — through the production write path where G1 to G3 leave the case reachable, otherwise at the renderer's input boundary — and a failing block degrades without taking the page down. | P04-2, P04-5 |
| C17 | Draft and published versions are separated, published pages never show draft content, and preview works for an authorized admin while an anonymous or underprivileged caller and a foreign tenant refuse, and the preview mechanism G6 accepts admits no draft once its authorization ends. | P04-4, P04-5 |
| C18 | Disallowed tenant media origins are refused at authoring and cannot load through an active sink; allowed origins render under the same tenant's policy. Rich text passes G11's sanitizer, and an SVG carrying a script never executes in a tenant document, under the treatment G11 and G17 accept. | P04-5, P04-6 |
| C19 | Each MUST-class Customization, Content and Media operation commits its audit row in the business transaction; page publication designates its subject; a forced audit failure rolls the operation back. | Each writer packet |
| C20 | New screens demonstrate enabled locales, safe tenant themes, keyboard/focus/form/error/reflow/contrast, empty/loading/conflict and outage/429/503 recovery. Studio preserves authored field order and displays translated labels in each supported locale. CMS/Studio catalogues are complete with passing ICU/callsite checks, and manual accessibility evidence is recorded per UI packet. | Each UI packet |
| C21 | An image asset uploaded through Studio produces its variants and is usable inside a page block. `limits.media_storage_gb` refuses an upload past its Hard limit at upload time; MIME and size validation refuse a disguised or oversized file; the ADR-0107 adapter decision is recorded. | P04-6 |
| C22 | Public, tenant-scoped and per-user assets follow G16: no protected media URL appears in a public DTO, preview, log or error, and another tenant's asset is unreachable. | P04-6 |
| C23 | A video asset produces the outputs G18's profile accepts through the ffmpeg-backed default. The concurrency limit holds per tenant; cancellation terminates the process tree with evidence; stale output is rejected; the scan, orphan and retention flows G15 and G18 accept run; `IVideoTranscoder` has exactly one registered implementation. | P04-7 |
| C24 | A tenant-scoped search over the kinds G20 accepts returns that tenant's rows and zero rows belonging to the other seed tenant — including with the application-layer filter removed on purpose — proven by integration test. | P04-8 |
| C25 | Every person-referencing store registers its participant and locator before its first writer; the census fails on a planted missing registration; a subject export and erasure cover this phase's stores, including G21's treatment of uploaded bytes. | P04-3, P04-4, P04-6 |
| C26 | No architecture document, glossary entry or production code type declares a `ContentType` aggregate; every content shape resolves through `TenantContentType`, and no Content-module class re-creates it. | P04-3, P04-9 |
| C27 | The vertical slice re-runs through "tenant publishes a landing page" against a clean seed; every applicable catalogue obligation has actual subjects, dirty/clean controls and zero skips; the exit evidence index maps every criterion to source-bound proof. | P04-9 |
| C28 | G22 is Accepted. If it assigns the submission surface to this phase, a tenant admin submits a domain through the Studio proxy and sees its status, and another tenant cannot. | The packet G22 names; P04-9 indexes it |

#### Inherited architecture obligations

Use the canonical
[Architecture Tests Catalogue](../standards/21-architecture-tests-catalogue.md) names.
These rows assign proof, not implementation status; the catalogue remains the
status authority. Preserve every existing isolation, module, aggregate, writer and
public-surface fence as subjects expand.

| Obligation | Packet / proof |
|---|---|
| `Block_Schemas_Are_Immutable_After_Publish` | P04-2 / C04, C06 |
| `Search_Kinds_AreNot_Domain_Prefixed_In_Code` | P04-8 / C24 |
| [`Core_Modules_HaveNo_DomainSpecific_Names`](../standards/21-architecture-tests-catalogue.md#core_modules_haveno_domainspecific_names), with the block registry as a new subject | P04-2 / C01 |
| `Composite_Renderer_Keys_Match_The_Frontend_Registry` | P04-2, P04-5 / C16 |
| `Every_PII_Module_RegistersUserReferenceLocator` | P04-3, P04-4, P04-6 / C25 |
| `Permission_Keys_Match_Convention`, `Permission_Registry_Has_DeniedTest` | P04-1 onward / C02 |
| `MustClass_Audit_Writes_Share_The_Business_Transaction`, `No_Set_Based_Write_Bypasses_The_Audit_Capture` | Each writer packet / C19 |
| `Provider_SDK_Types_NotImportedOutsideInfrastructure` | The first runtime provider SDK this phase introduces, if any; direct HTTP alone does not close the backfill |

Each packet records exact source, configuration and package versions, the actual result
population and sanitized receipts in its delivery log. No production p95, full WCAG
conformance or external exactly-once effect is inferred from local fixtures.

## Risks

- **Building a visually complex page builder too early.** The Studio MVP is a picker and
  reorder buttons with schema-driven forms. Drag-and-drop is
  [Phase 06](phase-06-renderer-admin-studio.md), and pulling it forward costs more than
  it looks because every interaction has to survive the two-tier registry.
- **Ignoring block schema versioning under deadline pressure.** Editing a published
  schema in place is one line and works in every test a developer writes, because their
  test data is new. It breaks the tenant whose pages are three months old. The save-time
  diff exists precisely because the failure is invisible to the person making it.
- **Re-introducing per-domain block keys into code.** `english.*` and `yoga.*`
  identifiers are forbidden by ADR-0018.
  [`Core_Modules_HaveNo_DomainSpecific_Names`](../standards/21-architecture-tests-catalogue.md#core_modules_haveno_domainspecific_names)
  holds the names the platform ships from Phase 02a Packet 10, renderer keys among them,
  and its entry lists every subject; this phase adds the block registry to that list.
  Tenant data expresses the per-domain shape.
- **The unified content-type decision half-landing.** Deleting `ContentType` from the
  domain model is easy; the risk is a Content-module class quietly re-creating it
  because reading Customization through an application contract is slightly more work
  than a navigation property. A cross-module EF navigation is forbidden by ADR-0010 and
  is what a reviewer should look for first in this phase's diffs.
- **Slug uniqueness drifting back into per-table folklore.** The rule lives in
  [Localization Standards § Pattern A](../standards/08-localization.md) as the pattern every
  translation table follows, and [Phase 02d](phase-02d-walking-skeleton.md) already applies
  it to `Course` and `Lesson`. The recurring temptation is to add `organization_id` to the
  key when an entity is `[OrganizationScoped]` — it reads as the careful thing to do, and it
  is the defect: it stops constraining tenant-wide rows entirely, and it re-opens the
  cross-tier collision. A migration review that sees `organization_id` inside a slug unique
  key should stop there.
- **The transcoding pipeline becoming an operational surprise.** ffmpeg workers are
  CPU-heavy and easy to under-provision, and they share the API host. The per-tenant
  concurrency bound and the queue's own metrics ship with the worker, not after the
  first backlog.
- **Designing media access without public / private separation**, or building CMS and
  the education catalog as disconnected systems. Both are corpus-level regressions: the
  catalog pages [Phase 06](phase-06-renderer-admin-studio.md) composes over
  [Phase 05](phase-05-education-learning-content.md)'s data use the same blocks and the
  same content types.
- **Bypassing the accepted localization foundation.** A second catalogue home or
  unchecked CMS/Studio literals recreate the drift Accepted ADR-0027 closed. Extend
  ADR-0027's app-local namespaces and checks rather than introducing another UI runtime.
- **Pre-answering a gate from an architecture document.** Media Pipeline and Page
  Builder carry concrete numbers and mechanisms — variant widths, retention days,
  rendition ladders, a preview token — that read as decisions. They are inputs to their
  gates; copying them into code before the gate closes is the drift
  [Decision Timing](README.md#decision-timing) exists to prevent.
- **A limit that arrives after its first writer.** Phase 05's write-time limits and
  Phase 11's `data_source` ceiling govern shapes this phase writes first. A limit added
  later constrains nothing already stored, so G2 and G19 close before those writers.
- **Underestimating closed sets and CI capacity.** Every addition edits a pinned set on
  purpose, and CI already runs at its accepted shard count (G26). A phase of this size
  re-measures CI in every packet rather than at exit.

## Phase Exit Decision

Cross-phase consumers use the [named handoffs](#marketplace-and-institution-site-dependencies).
Phase 04 closes its institution-site CMS scope once the following proof is complete.

- A tenant admin composes a complete, localized, published page from tenant-defined
  content types and page blocks, with media, without a LearnStack code change — on both
  seed tenants, with different shapes — and the page renders through this phase's
  renderer with the Hub unreachable.
- The versioned key shape is in the schema, a breaking change ships as a new
  `schema_version`, at most one revision is Active per key, and, where G1 admits
  additive edits within a version, a mis-declared one is rejected.
- No architecture document, glossary entry or production code type declares a
  `ContentType` aggregate; every content shape resolves through `TenantContentType`.
- Slug uniqueness is enforced by a constraint that can actually reject a row — proven by
  integration tests for the same-tier, cross-tier and cross-table cases — and
  `tenant_route_slugs` covers the shared root namespace that no per-table constraint can
  see.
- Image and video assets are processed end to end by the in-house pipeline, and
  `IVideoTranscoder` has exactly one registered implementation with the managed
  alternative recorded against [Phase 11](phase-11-production-hardening.md) and its
  trigger.
- Every person-referencing store this phase adds participates in DSAR export and
  erasure.
- CMS/Studio UI coverage uses the P02d-6 ADR-0027 foundation, with complete supported
  catalogues and passing ICU/callsite checks.
- Every gate in the register is Accepted or explicitly transferred to a named owning
  phase, G22 included, and an exit evidence index maps each criterion to its proof.
- Public rendering and Admin Studio work can proceed against a stable content contract —
  which is what [Phase 06](phase-06-renderer-admin-studio.md) assumes.
