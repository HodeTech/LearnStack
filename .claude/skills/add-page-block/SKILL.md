---
name: add-page-block
description: >
  Add a page block to LearnStack's two-tier block registry — either a **built-in
  primitive** (code; closed set; ships with the platform) or a **tenant-defined
  block** (data; `TenantPageBlock` row pointing at a composite renderer key).
  USE FOR: adding a generic block every tenant might use (built-in primitive),
  authoring a tenant-specific block via tenant customization data, defining a new
  composite renderer key the runtime resolves to a React component.
  DO NOT USE FOR: per-domain block keys (`english.vocabulary-list` is forbidden —
  use a `TenantPageBlock` row for the English tenant), bypassing the schema versioning
  rules in ADR-0013, or registering a tenant's block in code.
---

# Adding a page block

## Purpose

Land a new page block correctly in the two-tier registry per
[ADR-0013 Page Block Schema Versioning](../../../docs/decisions/0013-page-block-schema-versioning.md)
+ [ADR-0018 Tenant-Driven Customization Model](../../../docs/decisions/0018-tenant-driven-customization-model.md)
and [17-page-builder.md](../../../docs/architecture/17-page-builder.md).

## When to use

- A new **built-in primitive** block (`hero`, `rich-text`, `image`, …) that
  every tenant might use.
- A new **composite renderer key** (`default-card`, `content-list`, …) — these are
  code-registered renderers that tenant-defined blocks can dispatch to.
- A **tenant-defined block** authored as a `TenantPageBlock` row pointing at one
  of the composite renderer keys.

## When not to use

- A domain-specific block in code (`english.vocabulary-list`, `yoga.asana-card`).
  For example, the English tenant could use `TenantPageBlock(key="vocabulary-list")`
  with the `content-list` composite.
- A breaking schema change to an existing block's `(key, version)`. Ship a new
  version (`v2`); never edit `v1` in place.
- A block whose schema can't be expressed as JSON Schema — that's a sign the
  primitive set needs a new composite, not a one-off block.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Block key | Yes | Lowercase with single interior hyphens where needed, e.g. `hero`, `rich-text`. No domain prefixes in code. |
| Block tier | Yes | **Primitive** (code) / **Composite renderer** (code) / **Tenant block** (data). |
| Schema version | Yes | New primitive starts at v1; tenant block also at v1. |
| JSON Schema | Yes | The block's payload shape. |
| Renderer component | Primitive / Composite only | The React component (Server / Client). |

## Workflow

### Step 1: Pick the tier

Use the [Phase 06 registry rules](../../../docs/roadmap/phase-06-renderer-admin-studio.md#block-registry--one-canonical-location)
for new keys. [Phase 04 G2](../../../docs/roadmap/phase-04-cms-media-pages.md#the-decision-register)
owns the first block contract. Confirm the accepted locations before adding files.

| Tier | Planned location | Authorship | When |
|------|-------------|------------|------|
| **Primitive** | Phase 04 C# block registry and React renderer. | LearnStack engineering. | Every tenant might use it (`hero`, `rich-text`, `image`, `cta`). |
| **Composite renderer** | Phase 04/06 registry and React renderer (`default-card`, `content-list`, `card-grid`). | LearnStack engineering. | Tenants compose this in `TenantPageBlock` rows. |
| **Tenant block** | Phase 04 `tenant_page_blocks` row (data only). | Tenant admin via Studio editor. | Tenant-specific shape (`vocabulary-list` for English, `asana-card` for yoga). |

> **P02d-6 G41 subset implemented — Step 3, 2026-10-10.** The first
> ordered plain-string `default-card` views live in
> [`components/public/`](../../../frontend/apps/web/src/components/public/), with bounded unavailable fallbacks
> and no active URL sink. The wider registry and component sketches below remain
> Phase 04/05 and Phase 06 targets. The existing key lists in
> `src/lib/customization/` are not renderer implementations. See the
> [accepted package](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-6-accepted-answers).

`RegisterPrimitive`, `BlockRenderer`, `resolver.registerPrimitive` and
`useContentEntries` below are illustrative future APIs, not existing symbols to
import. G41 chooses app-local `components/public` for the shipped subset; it does
not create `packages/blocks` or the wider registry.

### Step 2: Primitive block (path A)

#### A.1 — Author the JSON Schema

```jsonc
// Phase 04 example: Hero v1 schema
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "type": "object",
  "required": ["heading"],
  "properties": {
    "heading": { "type": "string", "maxLength": 200 },
    "subheading": { "type": "string", "maxLength": 400 }
  }
}
```

Preserve the published validation contract. Apply Step 5 to classify edits.

#### A.2 — Register in code

```csharp
// Phase 04 example: primitive registration
registry.RegisterPrimitive(
    key: "hero",
    schemaVersion: 1,
    schemaPath: "PageBlocks/Hero/v1/schema.json");
```

#### A.3 — React renderer

```tsx
// Phase 04/06 example: Hero renderer
export const HeroBlockV1: BlockRenderer<HeroPayloadV1> = ({ data }) => (
  <section className="hero">
    <h1>{data.heading}</h1>
    {data.subheading && <p>{data.subheading}</p>}
  </section>
);
```

Register the renderer:

```ts
// Phase 04/06 example: renderer registry
resolver.registerPrimitive("hero", 1, HeroBlockV1);
```

### Step 3: Composite renderer (path B)

A composite renderer is a generic primitive that tenant-defined blocks dispatch
to. Examples: `default-card`, `content-list`, `card-grid`.

Composites accept:

- A `TenantContentType` reference (which content type to fetch).
- Layout knobs (columns, sort, filter).
- Style knobs (theme overrides).

```tsx
// Phase 04/06 example: composite renderer
export const ContentListComposite: CompositeRenderer = ({ payload }) => {
  const items = useContentEntries(payload.contentTypeKey, payload.filter);
  return (
    <ul className={`columns-${payload.columns ?? 1}`}>
      {items.map((item) => <li key={item.id}>{renderEntry(item)}</li>)}
    </ul>
  );
};

resolver.registerComposite("content-list", ContentListComposite);
```

Composite renderer keys are **closed in code**; tenants cannot bring new
composites. Adding a composite is a LearnStack release decision.

### Step 4: Tenant block (path C)

#### C.1 — Tenant authors via Studio

In Admin Studio's customization editor:

1. Create a `TenantPageBlock` row.
2. Provide a key (`vocabulary-list`).
3. Provide a JSON Schema for the payload.
4. Pick a composite renderer key from the dropdown (e.g. `content-list`).
5. Map schema fields → composite's payload knobs (e.g.
   `payload.contentTypeKey = "vocabulary-card"` — a customization key, so lowercase
   with single interior hyphens, as the key guard requires).

No code change.

#### C.2 — Runtime resolution

At render time, the resolver:

1. Looks up the `TenantPageBlock` row by `(tenant_id, key, schemaVersion)`.
2. Validates the block instance's payload against the schema.
3. Resolves the composite renderer via the row's `composite_renderer_key`.
4. Dispatches.

### Step 5: Schema versioning

[ADR-0013](../../../docs/decisions/0013-page-block-schema-versioning.md) pins a
block instance to `(key, schemaVersion)` within its owning scope.

- An optional field with a default keeps the same major. The
  [customization model](../../../docs/architecture/32-tenant-customization-model.md#4-schema-versioning)
  describes the `schema_revision` bump. [Phase 04 G1](../../../docs/roadmap/phase-04-cms-media-pages.md#customization-key-shape-and-immutable-schema-versions)
  owns when and how to apply it while preserving published history.
- A breaking change, such as a new required field, needs a new major and a
  matching renderer. Keep the previous version while any instance references it.
  Migrate lazily on Studio save or through an audited platform-admin bulk run.

### Step 6: Renderer-safety placeholders

Unknown `(key, version)`:

- Known `key`, unknown `version` → `UnknownVersionBlock` placeholder + warning log.
- Unknown `key` → `UnknownBlock` placeholder + warning log.

Each block renders inside a React error boundary; one block crashing doesn't crash
the page.

### Step 7: Tests

- JSON Schema validation test for the new primitive / tenant schema.
- Check existing payloads against an additive revision and verify the old
  renderer still handles its pinned instances after a major change.
- Renderer snapshot test.
- Full automated `axe-core` through Playwright belongs to
  [Phase 06](../../../docs/roadmap/phase-06-renderer-admin-studio.md), per
  [Testing Standards](../../../docs/standards/06-testing.md#end-to-end-tests).
  Accepted P02d-6/G43 requires applicable jsx-a11y error rules with actual-config
  planted controls, localized product-page semantics and real manual keyboard,
  focus, reflow, contrast and screen-reader evidence. Step 3 implements the
  applicable lint controls and synchronous lesson semantics. The
  [Step 4 record](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-6-step-4-product-proof-and-accessibility-closeout)
  records product proofs and the scoped manual browser/screen-reader checks.
- [Performance Standards](../../../docs/standards/15-performance.md) governs pages
  embedding the block. P02d-7's shared `make demo DEMO_MODE=ci` proof supplies
  nine-page browser/Lighthouse checks; follow
  [run-tests-locally](../run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse)
  for prerequisites and evidence scope. Phase 06 owns full Playwright Test/axe.

## Validation

- `dotnet build` and `pnpm build` pass.
- The future block-registry implementation must supply its schema-immutability
  proof; `Block_Schemas_Are_Immutable_After_Publish` is not a shipped test today.
- For a primitive: the block appears in the Studio block picker.
- For a composite: tenant admins can reference it from their `TenantPageBlock`
  editor.
- For a tenant block: a page can be authored that uses the new block; the
  renderer dispatches correctly.
- Accessibility: a keyboard walkthrough of the block and a contrast check of its text
  and UI colours pass, per
  [Accessibility Standards § Testing](../../../docs/standards/16-accessibility.md#testing),
  recorded in the PR description. Automated `axe-core` is not a gate yet — Step 7 names
  its Phase 06 owner and Accepted G43's earlier P6 obligations.

## Common pitfalls

- **Per-domain block key in code.** `english.vocabulary-list` is forbidden. Use a
  `TenantPageBlock(key="vocabulary-list")` row in the English tenant's data.
- **Changing the validation contract in place.** Use a new major for breaking
  changes and follow Step 5 for compatible additions.
- **Closing the composite registry too tightly.** Composites are the
  generalisation point. Adding a composite is normal; adding a *primitive* is
  rarer.
- **Renderer reading the tenant context.** Block renderers receive their payload;
  they don't read tenant id directly. Avoid coupling to context.
- **Forgetting the placeholder path.** Schema drift WILL happen; the placeholder
  is the safety net.
- **Client Component for a static block.** Server Component first; only use
  Client when interactivity (forms, video, classroom panel) demands it.
