# Phase 04 — delivery log

The dated record of
[Phase 04: Headless CMS, Page Builder, and Media Library](phase-04-cms-media-pages.md).
The phase document holds the plan and Status; this log holds dated records under
[ADR-0069](../decisions/0069-phase-documents-and-delivery-logs.md).

Entries are append-only after their packet ships. An explicitly Accepted decision
package is normative and its gate links the exact answer. Preparation records are
not acceptance of implementation choices. Navigate by the generated index below.

<!-- BEGIN GENERATED INDEX: scripts/delivery-log-index.py — run `make docs-index`; do not edit by hand -->

**Index**

- [P04-0 — Entry preparation](#p04-0--entry-preparation) — 205 lines
  - [Entry preparation (2026-12-03)](#entry-preparation-2026-12-03) — 171 lines
  - [Phase 03 exit baseline (2026-12-12)](#phase-03-exit-baseline-2026-12-12) — 32 lines

<!-- END GENERATED INDEX -->

## P04-0 — Entry preparation

### Entry preparation (2026-12-03)

**Scope.** Reconcile the phase plan and its connected contracts before the first CMS,
media or search writer. This entry changes documentation only: no runtime, schema,
permission, public route, job, Hub crossing or deployment. It accepts no Phase 04 gate.
Phase 03 is still in progress, and its Status block records P03-11 as unstarted, so
this preparation precedes Phase 03's exit. When Phase 03 exits, the register is
re-verified against `HEAD` before P04-1's decision pass, per
[Decision Timing](README.md#decision-timing).

**Verified baseline.** Preparation starts from `development` at
`437975d28d2789ebd736bb751164f0665dc9bd88`, with the Hub repository at `dd243a0`. The
premises the plan relies on were rechecked against that source:

- Content and Media are scaffolds holding only assembly markers. No storage, image,
  transcoding or search port exists: `IStorageProvider`, `IImageProcessor`,
  `IVideoTranscoder`, `ITenantSearch` and `IPlatformSearch` are absent.
- Customization ships the versioned key shape with its partial Active index, a
  `Draft`-only `ReviseSchema` and publication that deprecates the incumbent in the same
  transaction. No deprecate, delete or rename command exists, and the content-type and
  taxonomy writers are Seed-only. `TenantContentType.SetRendererKey` has no caller, can
  run after publication and skips ADR-0051's `x-fields` ⇒ `default-card` check.
- The content-type quota is delivered (`04b4e782`, P02b-4). The ADR-0047 runtime is
  delivered; its recurrence registry is empty and the single job-definition registry is
  composed in Identity's infrastructure, with its pools declared there.
- `PrimitiveRendererKey` holds twelve keys and `CompositeRendererKey` nine; the
  frontend's `composites.ts` registers four (`default-card`, `content-list`,
  `media-gallery`, `rich-page`). `card-grid` is in neither.
- `limits.max_page_block_definitions` (Hard, default 5), `limits.media_storage_gb`
  (Hard, default 5) and `limits.media_bandwidth_gb_per_month` (Soft, default 50) exist
  in LearnStack's and the Hub's key registries and have no LearnStack consumer.
- `CustomFieldTarget` admits only `Membership` (ADR-0095). No document names
  `ContentEntry` a custom-field target; Architecture 32 § 5 lists Membership, Course,
  Enrollment, LiveSession and Lesson.
- `IHostToTenantResolver` maps a host to a tenant only; public canonical metadata uses
  the verified request host. Neither `IHubTenantSync` nor the Hub's custom-domain
  submission endpoint is implemented; the Hub's contract surface is still a `TODO`.
- `AdministrationGrantResponse` is a closed eight-branch `oneOf`, Phase 03 G20 is
  Open, and the built-in `Editor` role holds no grant in
  `IdentityFoundationManifest.Version1`.
- The API caps request bodies at 1 MiB. The native BFF caps authentication input at
  16 KiB and responses at 256 KiB and admits closed `BFF_POST_PATHS`, `NativeOperation`
  and `PageView` unions. Documents answer `x-frame-options: DENY`.
- ADR-0107 § 4 names this phase the owner of an object-storage adapter for export
  artifacts, triggered by this phase's storage port; § 1 requires a participant and a
  locator before any person-referencing writer.
- ADR-0105 records twelve ordinary CI shards as the Accepted upper count.
- ADR-0022, ADR-0034 and Architecture 27 §§ 8 and 11 place a tenant custom-domain
  submission screen in this phase; Phase 06 § screen ownership places registration in
  the operator portal. Phase 09 already owns `IPlatformSearch`.

**Maintainer decisions (2026-12-03).**

- **Rendering boundary.** This phase delivers the public CMS read contract and a
  minimum production page route: the two-tier resolver for its own blocks,
  `UnknownVersionBlock`, `UnknownBlock` and per-block failure containment, the first
  active media and markup sinks, and draft page preview. Phase 06 keeps the complete
  resolver and registry reconciliation, navigation rendering, SEO beyond the P02d-6
  metadata baseline, redirect serving, tenant error pages, branding, course and lesson
  preview and Studio consolidation. Phase 06, Frontend Architecture (the standard and
  the architecture document), the MVP vertical slice and two Phase 02d pointers change
  in this entry so that each concern keeps one owner.
- **Custom-domain submission.** Registered as G22 rather than answered here, with the
  conflict between the Accepted ADRs and Phase 06 stated in the gate.
- **No narrowing.** Nothing is deferred to make the phase smaller. Two statements leave
  the plan because another owner already holds them, not to postpone them:
  `IPlatformSearch` is Phase 09's audited operator capability, with no Phase 04
  consumer; and custom-field values on content entries duplicated the content type's
  own schema while claiming a Phase 03 delivery that did not happen.

**Reconciliation.** Each first-writer question now has a packet, a gate, a vehicle and
an observable criterion. Detailed answers stay with their last responsible consumer.

| Concern | Canonical disposition |
|---|---|
| No Status block, packet table, register or deliverable/criterion tables | Status block, packets P04-0 to P04-9, gates G1–G26, D01–D18, C01–C28 and inherited catalogue rows |
| Content-type quota described as pending | Delivered in P02b-4; inherited, with its accepted text kept |
| ADR-0047 runtime described as pending | Delivered in P02b-4; this phase's obligations restated from ADR-0047's workload table |
| Phase 03 G16 storage prerequisite | Settled by ADR-0107 § 4; adapter adoption is G15 |
| Custom-field values on content entries | Removed; `ContentEntry` is not a custom-field target |
| `card-grid` as a Tier-2 composite | The closed composite set instead; Phase 06 settles `card-grid` |
| Canonical URLs read "through" `IHostToTenantResolver` | Request-host baseline here; a stored primary host is Phase 06 SEO, per the maintainer boundary |
| `content_entries` in a Content-module schema | One `public` schema; the foreign-key ban is cross-module |
| "The signatures ADR-0012 specifies" | ADR-0012 specifies none; G20 |
| ffmpeg pinned "in the container image" | No image exists; the API host per ADR-0047; acquisition is G18 |
| Unfalsifiable `ContentType` exit criterion | Corpus carriers corrected in this entry; C26 checks the corpus and the code |
| Bulk migration as a tenant-admin operation | Contradicts ADR-0013; G4 |
| Custom-domain registration "Hub-side, not written here" | Contradicts ADR-0022/0034; G22 |
| Per-tenant locale fallback chain | Conflicts with the P02d-4 exact-locale rule unless decided; G8 |
| Phase 05's catalog composing the same blocks | Phase 06 composes catalog pages over Phase 05 data |
| Dated narrative in the plan | Restated as plan text; the quota acceptance line stays, as ADR-0069 recorded |
| Renderer, placeholder, preview, navigation and SEO claimed by two phases | Maintainer boundary above |
| Phase 03 G20 unmentioned | Inherited dependency stated above the register |
| DSAR participation, PII categories, async-store inventory | G21, D14, C25 |
| Content and Media module specs, permission and audit matrices | G5, G13, G14; each spec is created by its module's first packet |
| Awaiting-backfill catalogue rules assigned here | Inherited obligation rows |
| Existing Hub limit keys; new limits | G2, G15, G19 |
| Validating bulk importer | G4, D06, C10 |
| `TenantPageBlock` cache family and cost re-measurement | G2, C08 |
| Rename, soft delete, standalone deprecation, stranding, `SetRendererKey` | G1, G3 |
| Accessibility evidence | Each UI packet; C20 |
| Phase 05 write-time limits and Phase 11's `data_source` ceiling on first writers | G2, G19 |
| Phase 02d public-surface contracts | G10, C15 |
| CI capacity | G26 |
| `pg_current_xact_id()::text::xid` idiom | Entry boundary |

**Conflicting carriers changed in this entry.**

- Phase 06: its goal, the Phase 02d inheritance paragraph, the published-page, SEO and
  preview bullets, the block-registry timing and the custom-domain paragraph now name
  the Phase 04 boundary and G22.
- Frontend Architecture Standards: the public renderer, write-route admission and
  Admin Studio ownership sentences. Frontend Architecture: the public renderer
  sentence.
- Phase 05: its write-time limits apply from Phase 04's first writers.
- Phase 02d, complete: two out-of-scope pointers name Phase 04's minimum resolver and
  failure containment. Its exit evidence, a record, is unchanged and already assigns
  Phase 06 the complete resolver.
- MVP vertical slice: the Phase 04 and Phase 06 checkpoints.
- Domain Model, Search and the glossary: `ContentType` is removed, and Search maps
  `content_type_key` to `TenantContentType.Key`.
- Infrastructure Stack: the PostgreSQL search default names Phase 04, as the
  transcoding row already does.
- Roadmap index: Phase 04's entry points at its Status block.

**Stale carriers left with their owner.** These do not contradict the reconciled plan.
The packet that first relies on each corrects it, or the gate named here does:

- Accepted ADRs, corrected only through their gates: ADR-0029's false
  `IStorageProvider` statement needs an ADR-0041 erratum and dated Amendment (G15);
  ADR-0029's phase pointer for the adapter (G15); ADR-0012's engine text and ADR-0035's
  search row (G20); ADR-0013's coded migration mechanism (G4) and its per-block error
  boundary (G10).
- Skills: `add-page-block` (`card-grid`, versioning guidance), `add-tenant-content-type`
  (Phase 02d gate and read-path notes), `add-feature-gated-ui` (hooks that do not exist
  yet), `add-frontend-route` (the count of protected screen owners) and
  `add-tenant-owned-entity` (the assemblies without a migration chain), corrected by the
  first packet that uses each.
- Architecture: the `card-grid` examples in Page Builder and Frontend Architecture
  (Phase 06's registry reconciliation); Page Builder's React error boundary and its
  deleted-block trigger for `UnknownBlock` (G1, G3, G10); Architecture 32's
  generation-embedded cache-key example (P04-2); Media Pipeline's key layouts and
  nightly quota, and Architecture 06's `IFileStorageService` name (G15); Search's
  Phase 04 index list, an input to G20.
- `.env.example` and the SeaweedFS infrastructure note still name an earlier phase for
  the storage adapter (P04-6).
- Records of completed phases stay as written: Phase 01's Lighthouse placeholder note
  and Phase 02a's `tenant_domains` UI pointer, which names this phase and Phase 06 and
  which G22 settles.

**Review.** An independent review of the reconciled text, run before this entry was
finalised, reported pre-answers in criteria, scope and the key-shape rules; split-gate
timing for G13, G14, G22 and G24; a false CI premise in G26; and four carriers that
still contradicted the boundary. Each item was verified against the source and fixed
here; the scope removals and the baseline facts it spot-checked held.

**Validation.** `make lint-docs` passes: the Markdown fragment audit resolves 4179
fragment links, the changed documents conform to ADR-0069's roadmap structure and the
four delivery-log indexes are current. `git diff --check` is clean and every relative
link target in the changed files exists. Nothing executable changed, so no build or
test suite ran.

**Next boundary.** When Phase 03 exits, re-verify every register premise against the
then-current `HEAD`, including whether Phase 03 G20 was closed or transferred. P04-1
then opens with the explicit acceptance of G1, G3, G9, G12, the Customization parts of
G13 and G14 and the first-screen part of G24. No later table, key, sink, route or job
may preempt its own gate.

**Preparation versus delivery.** The plan is ready for that decision pass. No CMS,
media, search or renderer behaviour exists; this entry claims none of it passed.

### Phase 03 exit baseline (2026-12-12)

The [Phase 03 closeout](phase-03-delivery-log.md#p03-11-merge-and-phase-closeout-2026-12-12)
establishes `a4fdb97f` on `main`, identical in content to `c628af49` on
`development`. The local Hub baseline remains `dd243a0`. Compared with
[entry preparation](#entry-preparation-2026-12-03) at `437975d2`:

- **G1–G14 and G23.** Customization, Education, Content and Media source
  trees are unchanged. Content and Media still contain assembly markers.
  The renderer sets remain twelve primitives, nine declared composites and
  four registered web composites. Membership remains the only custom-field
  target and the Version1 Editor grant set is empty.
- **Correction to the grant count.** At both revisions
  [`AdministrationGrantResponse`](../../backend/openapi/v1.json) has ten
  `oneOf` branches for eight distinct keys. Membership administration and
  membership profile writing each have tenant and organization variants.
  The earlier count described keys as branches. [Phase 03 G20](phase-03-identity-admin.md#the-decision-register)
  stays open at its original owner across CMS and marketplace.
- **G15–G22.** No storage, image, video, search or Hub sync port has landed.
  Identity still composes the job definitions and the recurrence registry
  defaults to empty. The export artifact storage decision remains due at
  P04-6. New person-referencing stores must join the existing rights workflow
  before their first writer. The pilot has its own public discovery scope.
- **G24–G26.** The API request limit remains 1 MiB. The native input limit
  remains 16 KiB. Only the two [export batch operations](../decisions/0110-bounded-export-download-and-retained-continuation.md#download-contract)
  may exceed the 256 KiB response cap. CMS screens and uploads need their own
  decisions. The ordinary
  CI shard ceiling remains twelve.

This check accepts no CMS gate. Recheck the relevant source and dependencies
at the [P04-1 decision pass](phase-04-cms-media-pages.md#entry-and-activation-boundaries).
