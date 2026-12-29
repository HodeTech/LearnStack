---
name: standards-check
description: >
  Validate a change against the LearnStack standards corpus and the project's
  hard rules — the mechanical checklist a careful reviewer runs before merge.
  USE FOR: pre-commit conformance pass on your own diff, gap analysis between
  a draft (code or docs) and the corpus, identifying which standards / ADRs a
  change needs to cite or update, walking a PR's structural compliance before
  the deeper `code-review`. DO NOT USE FOR: code-quality / bug / security
  review (use `code-review` — broader scope), automated test execution (use
  `run-tests-locally`), introducing a brand-new rule (use `write-adr` to add
  the rule first; this skill enforces existing rules), or scoping a task
  before knowing what to do (use `start-task`).
---

# Standards check

## Purpose

Walk every applicable LearnStack standard + the hard-rule list in
[CLAUDE.md](../../../CLAUDE.md) over a specific diff and report gaps. The skill
is intentionally **mechanical**: it asks "does the change satisfy rule X?",
not "is the design good?". The latter is [code-review](../code-review/SKILL.md).

A clean `standards-check` is a **necessary but not sufficient** condition for
shipping; a clean `code-review` covers the rest.

## When to use

- Before commit, after you implemented and self-reviewed for quality.
- Reviewing a PR: run this first; the structural gate is fastest.
- Auditing a draft document for corpus consistency.
- Inheriting an unfamiliar branch and wanting a one-pass gap list.

## When not to use

- Code-quality review — use [code-review](../code-review/SKILL.md).
- Running the test suite — use
  [run-tests-locally](../run-tests-locally/SKILL.md).
- Defining a new rule — the rule must already exist in the corpus (an
  Accepted ADR or a standard). Use [write-adr](../write-adr/SKILL.md) to add
  it first.
- Triaging a failing CI architecture test — fix the underlying violation; the
  test message already names the rule.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Scope | Yes | Branch / commit range / PR / file list. |
| Change shape | Yes | Code (backend / frontend) / docs / both. Drives which standards apply. |
| Touched modules / route groups | No | Narrows the audit-matrix + permission-matrix walks. |
| Output format | Yes | `report` (gap list) or `pass` (boolean + log). |

## Workflow

### Step 1 — Classify the change shape

What does the diff touch?

| Shape | Treat as |
|-------|----------|
| `.cs` under `backend/src/Modules/*/Domain/` | Backend domain layer. |
| `.cs` under `backend/src/Modules/*/Application/` | Backend application layer. |
| `.cs` under `backend/src/Modules/*/Infrastructure/` | Backend infrastructure. |
| `.cs` under `backend/src/*/Migrations/` | EF migration — RLS + naming rules. |
| `.tsx` / `.ts` under `frontend/apps/web/` | Frontend. |
| `.md` under `docs/architecture/` | Architecture doc. |
| `.md` under `docs/decisions/` | ADR. |
| `.md` under `docs/standards/` | Standards doc. |
| `.md` under `docs/roadmap/` | Phase doc (the plan), delivery log (`*-delivery-log.md`, dated packet records) or exit evidence index (`*-exit-evidence.md`) — [ADR-0069](../../../docs/decisions/0069-phase-documents-and-delivery-logs.md). |
| `.md` at the root | CLAUDE.md / AGENTS.md / README.md / glossary. |
| `infra/` | Operational infra (compose, Dapr components, APISIX). |
| `.claude/skills/` | Skill catalogue. |

A diff can span multiple shapes — walk each shape's rule set.

### Step 2 — Hard rules pass (every diff)

Walk every item in [CLAUDE.md § Hard rules](../../../CLAUDE.md) and
[CLAUDE.md § Things to never do](../../../CLAUDE.md). For each, mark
✅ / ❌ / N/A:

- [ ] **English documentation language.**
- [ ] **Mermaid diagrams** in fenced blocks with text fallback.
- [ ] **Single source of truth.** No duplicated content across docs;
  link instead.
- [ ] **ADR numbers sequential, never reused.** Any new ADR uses the next
  free number or a reserved slot from `decisions/README.md`.
- [ ] **Standards changes cite an ADR** when non-trivial.
- [ ] **Four cross-module mechanisms.** No fifth.
- [ ] **Tenant + organization isolation defense-in-depth from day one** —
  marker + filter + RLS + arch test wherever a tenant-owned entity lands.
- [ ] **Self-hosted infrastructure preferred** (Keycloak with two realms,
  SeaweedFS, Meilisearch, Kafka, Vault). Apply the
  [LiveKit Cloud exception and migration trigger](../../../docs/roadmap/phase-08c-classroom.md#deployment-posture-which-livekit-and-when).
- [ ] **No domain-specific code in any module.** Domain shape = tenant data
  per ADR-0018.
- [ ] **Irreversible now, additive on demand — the one-way-door test**
  (ADR-0035). Tenant + org isolation, the outbox table, typed IDs, the
  localization schema, audit *correctness*, and the foundation **ports** are
  Phase 02a. The Dapr / Kafka / APISIX / Vault **adapters**, the Hub
  integration, signed licence keys, custom-domain TLS automation and
  `audit_log` partitioning are demand-gated to their owning phase against a
  written trigger — shipping them early is a finding, not a bonus.
- [ ] **Provider adapters everywhere.** No SaaS lock-in in Domain /
  Application.
- [ ] **Hub contract surface honours its two invariants** (ADR-0034): the Hub
  stores no tenant content, and every crossing goes through
  `IEntitlementProvider` / `IUsageReporter` / `IHubTenantSync`. Nothing else
  holds a Hub client; nothing resolves a host by calling the Hub. Adding an
  endpoint still needs an ADR — it is a cross-repository contract.
- [ ] **One binary.** Only the composition root selects implementations by
  `DeploymentMode`. Modules never branch on it.

Things to never do (forbidden — block the change if any tripped):

- [ ] Edit an Accepted ADR's body outside
  [13-documentation.md § Correcting and Amending ADRs](../../../docs/standards/13-documentation.md):
  an inline erratum by default, in-place replacement only for a canonical artifact
  for reuse, both only for a statement false when it entered the record, and both
  owing a dated Amendment **in every Accepted ADR the diff changes**. A changed
  decision is a superseding ADR.
- [ ] Introduce a 5th cross-module communication mechanism.
- [ ] Add domain-specific code (CEFR, exam, English placement, kyu/dan,
  asana, code-challenge, …) to any module.
- [ ] Add any Hub HTTPS endpoint without an ADR.
- [ ] Call Hub endpoints outside the dedicated adapters
  (`IEntitlementProvider` / `IUsageReporter` / `IHubTenantSync`).
- [ ] Inject `IConnectionMultiplexer` / `IDistributedCache` /
  `KafkaProducer` / `VaultClient` directly.
- [ ] Read `DeploymentMode` from inside a module.
- [ ] Write `audit_log` / `platform_entitlement_cache` / `outbox_messages`
  directly.
- [ ] Accept `learnstack-hub` realm tokens on tenant-facing endpoints; accept
  `learnstack` realm tokens on `/api/internal/*`.
- [ ] Reuse an ADR number.
- [ ] Add an architecture / standard doc that duplicates ownership.
- [ ] Mention a feature as "deferred to a later phase" without naming the
  owning phase.
- [ ] Reference `docs/analysis/` from a committed file.

A single ❌ on the forbidden list is a Blocker — stop and surface to the user
before continuing the rest of the walk.

### Step 3 — Standards corpus walk

For each applicable standard, run the listed checks. Skip standards whose
domain the diff doesn't touch.

#### `00-principles.md`
- [ ] Check the [engineering principles](../../../docs/standards/00-principles.md), especially
  Core Stays Generic (1), Tenant Isolation Is a Boundary Condition (2),
  Modules Talk Through Contracts (3), Providers Are Adapters (4), Explicit
  Over Implicit (5), Single Source of Truth (14).

#### `01-architecture-standards.md`
- [ ] New backend code follows the four-package layout
  (`<Module>.Application.Contracts` / `Application` / `Domain` /
  `Infrastructure`).
- [ ] Dependency direction respected (Domain → Kernel only; Application →
  Domain + others' Contracts; Infrastructure → Application + provider SDKs).
- [ ] No cross-module Domain / Infrastructure import.
- [ ] Aggregate root is the only entry point for state changes inside its
  aggregate.
- [ ] Distributed-Consistency Tier is stated for any cross-boundary command
  (1 / 2A / 2B / 3 in code comment or XML doc).
- [ ] No `LearnStack.Verticals.*` namespace / folder.

#### `02-backend-coding.md`
- [ ] Strongly-typed ids in command / query / DTO surfaces (no raw `Guid`).
- [ ] Records for DTOs / commands / queries.
- [ ] `Result<T>` for expected outcomes; exceptions only for unexpected.
- [ ] Nullable reference types respected.
- [ ] `IClock` / `IGuidFactory` injected, not static `DateTime.UtcNow` /
  `Guid.NewGuid()` in domain logic.

#### `03-frontend-coding.md`
- [ ] TypeScript strict mode honored.
- [ ] No `any` without an inline justification.
- [ ] No hand-rolled `fetch('/v1/...')`; SDK is the only API path.
- [ ] No `dangerouslySetInnerHTML` outside a sanitisation wrapper.
- [ ] Hooks called at the top level, conditional hooks absent.

#### `04-api-design.md`
- [ ] Check `/api/v1/` and [versioning exceptions](../../../docs/standards/04-api-design.md#versioning)
  for platform operators and internal routes.
- [ ] Problem Details (RFC 7807) for errors.
- [ ] Cursor pagination for list endpoints.
- [ ] Idempotency-Key header on write endpoints with external side effects.
- [ ] ETag / `If-Match` on aggregates with `row_version`.
- [ ] Correlation ID present + logged.

#### `05-database.md`
- [ ] Naming conventions (snake_case, plural tables, `ix_` / `ux_` / `ck_` /
  `tg_` / `fn_` prefixes).
- [ ] Check the [table class](../../../docs/standards/05-database.md#table-classes)
  before reviewing keys, indexes and policies. Tenant-owned tables require
  `ENABLE` and `FORCE`, one permissive policy and explicit `WITH CHECK`.
  A self-keyed tenant uses its primary key. For organization scope combine
  both predicates in the permissive policy and verify the two additional
  restrictive write guards. Two permissive policies would combine with OR
  ([ADR-0003 Amendment 3](../../../docs/decisions/0003-tenant-isolation-defense-in-depth.md)).
- [ ] `current_setting` is always called with the missing-OK second argument **and**
  wrapped in `NULLIF(…, '')` — `NULLIF(current_setting('app.tenant_id', true), '')`.
  The two cover different failure paths and both are required: missing-OK handles a
  variable never set in this session, `NULLIF` handles one that *was* set and has since
  reset. A customized (dotted) GUC's reset value is the empty string, and `''::uuid`
  raises `22P02` instead of filtering. Text comparisons such as
  `current_setting('app.scope', true) = 'tenant'` are the exception — `'' = 'tenant'`
  is already false, which is the correct fail-closed result.
- [ ] Org-scoped tables carry both `AS RESTRICTIVE` write guards, `FOR UPDATE` and
  `FOR DELETE`. The `app.scope = 'tenant'` hatch is read-only, and `USING` is the only
  gate a `DELETE` has.
- [ ] Every foreign key between two tenant-owned tables is composite on `tenant_id`,
  and the parent carries `UNIQUE (tenant_id, id)`. RI checks bypass RLS.
- [ ] Isolation tests for the table connect as **`learnstack_app`**, not as the owner
  or a `BYPASSRLS` role. A test that connects as the owner passes against an inert
  policy and proves nothing.
- [ ] Mutable aggregates carry **all six** audit columns plus `row_version`, per
  [Database Standards § Audit Columns](../../../docs/standards/05-database.md):
  `created_at` / `created_by` NOT NULL, `updated_at` / `updated_by` **nullable**
  (`MarkCreated` stamps neither, so NOT NULL rejects every insert), and
  `deleted_at` / `deleted_by` **unconditionally** (`AuditableEntity<TId>`
  implements `ISoftDelete` for every aggregate, so EF maps them either way).
- [ ] Migrations forward-only by default; destructive change has a two-step
  plan documented.
- [ ] PgBouncer transaction-pooling assumption respected (no statement-mode
  patterns).
- [ ] `correlation_id` columns are `text` (holding the full W3C traceparent), never
  `uuid`. On `outbox_messages` it is **`NOT NULL`**; on `audit_log` it stays nullable
  ([31-audit-subsystem.md](../../../docs/architecture/31-audit-subsystem.md)).

#### `06-testing.md`
- [ ] Test pyramid respected (unit > integration > E2E in volume).
- [ ] Every `[TenantOwned]` entity ships with the mandatory isolation pair
  in `LearnStack.Tests.Integration`.
- [ ] Architecture tests **non-skippable** — no `[Skip]` / `[Fact(Skip=…)]`.
- [ ] Coverage targets respected: Domain ≥ 90% line / ≥ 80% branch, Application
  ≥ 80% line, Infrastructure adapters ≥ 70% line. Reported, not enforced — the
  standard does not make coverage a blocker and no CI job collects it.
- [ ] Real Postgres via Testcontainers for integration tests; no in-memory
  substitution.

#### `07-frontend-architecture.md`
- [ ] Route group correct (`(public)` / `(studio)` / `(portal)`).
- [ ] Server Components default; `"use client"` only when needed.
- [ ] Accepted ADR-0052/0053 public scope: the API resolves tenant/organization;
  native ingress supplies verified host/peer and middleware bootstraps live locale
  membership. Pages use the configured server-only SDK caller, never raw host,
  forwarding headers or tenant IDs. Education locale comes from the canonical
  route. Secret/provenance values stay out of public data and client assets.
- [ ] Folder structure under `frontend/apps/web/`.

#### `08-localization.md`
- [ ] No `if (locale === "xx") ...` branching.
- [ ] ICU MessageFormat for plurals / select.
- [ ] Keys feature-namespaced, snake_case.
- [ ] `I18n:` trailer present if user-facing keys added / renamed / removed.

#### `09-error-handling.md`
- [ ] Expected outcomes use `Result.Fail<T>(new Error(LocalizedMessage.Of("lockey_…")))`
  — `Fail` takes an `Error`, not a `LocalizedMessage`.
- [ ] `LocalizedMessage` keys carry the `lockey_` prefix. Enforced by the constructor,
  which throws — not by serialization — so a mis-prefixed key fails where it is written.
- [ ] Exceptions for unexpected only; mapped to Problem Details by the
  pipeline.
- [ ] Frontend error boundaries (`error.tsx`) per route group.

#### `10-observability.md`
- [ ] Correlation id propagated across spans + logs.
- [ ] Structured logs (no string interpolation of fields).
- [ ] Tenant id never used as a high-cardinality metric label.
- [ ] OpenTelemetry traces emitted for handlers, outbox dispatch,
  integration-event consumption.

#### `11-security.md`
- [ ] Check protected tenant acts in order (Authn → Tenant membership →
  Role/permission → Resource scope). Apply each declared admission policy
  to operator, self-service and trusted-source operations.
- [ ] Tenant id from the resolved context, never from request body — the host lookup of
  the effective host, or validated claims plus live membership on a platform host, per
  [ADR-0036](../../../docs/decisions/0036-tenant-resolution-trusted-inputs.md);
  `X-Tenant-Id` and `X-Organization-Id` are assertions, never sources.
- [ ] ADR-0078's separately credentialed native tuple is the named additional
  source, with immutable evidence, current API Membership/lifecycle checks and
  actual-host ceiling. Browser fields and legacy assertion headers never supply
  it. Follow [Security 11](../../../docs/standards/11-security.md#native-scope-and-global-self-admission)
  and distinguish Accepted extension from qualified runtime.
- [ ] Secrets via `ISecretProvider`; no plaintext in source / `appsettings`.
- [ ] Check transport and response headers against [Security Standards](../../../docs/standards/11-security.md)
  and the [enforcement status](../../../docs/standards/README.md#honest-status-today)
  for the surface under review. Distinguish API responses from web documents.
- [ ] File-upload validation (MIME sniff, size, EXIF strip, scoped key).
- [ ] Two-realm separation enforced.

#### `12-infrastructure.md`
- [ ] Container hygiene (pinned base image, non-root, read-only FS where
  feasible, dropped caps).
- [ ] Check composition for `Development`, `SaaS`, `Dedicated`, `SelfHostedOnline`
  and `SelfHostedAirGapped` against [current support](../../../docs/architecture/25-deployment-models.md#supported-today-versus-prepared-seam).
- [ ] Migrations run as a separate job before app start.

#### `13-documentation.md`
- [ ] ADR template followed (Decision Drivers + Considered Options). For a
  lifecycle transition, verify the [status and disclosure rules](../../../docs/standards/13-documentation.md#correcting-and-amending-adrs).
- [ ] Standards 01–21 have a `Derives from:` header. Principles (00) is exempt.
- [ ] Diagrams in Mermaid with text fallback.
- [ ] Glossary updated for new project-specific terms.
- [ ] **No `docs/analysis/` references in committed files.**

#### `14-git-workflow.md`
- [ ] `type(scope): subject` commit format; subject imperative ≤ 72 chars.
- [ ] `ADR:` / `Module:` / `I18n:` trailers where applicable.
- [ ] No `--force` on `main`; no `--amend` on a published commit.

#### `15-performance.md`
- [ ] Public-route budgets in
  [15-performance.md § Initial Budgets](../../../docs/standards/15-performance.md#initial-budgets)
  and [§ Bundle Size](../../../docs/standards/15-performance.md#bundle-size) respected.
  P02d-7's `make demo DEMO_MODE=ci` proof enforces the ADR-0056 normalized
  gzip/CLS/automated-accessibility checks on nine seeded pages; timing medians
  remain advisory. Follow
  [run-tests-locally](../run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse)
  for prerequisites and inspect actual receipts rather than claiming an unrun pass.
- [ ] Backend latency budget per module respected.

#### `16-accessibility.md`
- [ ] WCAG 2.2 AA target.
- [ ] Applicable blocking jsx-a11y rules, component semantics and P7's automated
  Lighthouse accessibility checks pass. Lighthouse's transitive development axe
  audit is bounded to its nine pages; the full Playwright Test/direct axe suite
  remains [Phase 06](../../../docs/roadmap/phase-06-renderer-admin-studio.md).
  Automated scores do not replace the recorded manual checks below.
- [ ] Keyboard navigation + focus order reviewed.
- [ ] Color contrast verified per brand token.

#### `17-code-review.md`
- [ ] None of the **Automatic blockers** triggered (missing `[TenantOwned]`,
  `IgnoreQueryFilters` outside platform-admin, `app.tenant_id` not set,
  secret committed, tenant id from request body, provider SDK in
  Domain/Application, job without TenantId, …).

#### `18-audit-coverage.md`
- [ ] Each new operation has a row in the module's `docs/modules/<m>/audit.md`
  matrix whose `Operation` cell holds the
  `{module}.{resource}.{verb}` slug, and the module's `IAuditCatalogSource`
  registers the same slug with an `OperationType` (`create` / `update` /
  `delete` / `read-sensitive` / `security-event` / `platform-admin` / `action`)
  and an `OperationClass` (MUST / SHOULD / MAY) — the two are different fields.
- [ ] A matrix row written ahead of its command carries `(planned)`, and a row
  whose command lands in this diff **loses** the marker and gains its catalogue
  entry in the same commit. `(off-path)` marks operations that are not MediatR
  requests and are catalogued by slug.
- [ ] Every request type the diff adds is registered, `Off` included — an
  unregistered one is rejected at runtime with `audit_unclassified_operation`,
  not silently unaudited.
- [ ] No module names `audit_log` or `AuditEntry` outside
  `LearnStack.Modules.Audit.*`, and no handler calls `IAuditStore` itself — the
  pipeline writes for it, and `WritePlatformScopeAsync` belongs to
  `EnterPlatformAdminScope` alone.
- [ ] `[PiiSensitive]` fields redacted in snapshots.

#### `19-permissions.md`
- [ ] Permission key matches `{module}.{resource}.{action}` and `action` is
  in the closed set (`read` / `write` / `delete` / `admin`).
- [ ] Scope (Platform / Tenant / Organization) declared at registration.
- [ ] Module's `docs/modules/<m>/permissions.md` matrix updated.
- [ ] Endpoint metadata selects the correct operation policy. Verify its scoped
  permission checks against [Standard 19](../../../docs/standards/19-permissions.md#http-endpoints).
- [ ] Denied test present per registered key.

#### `20-infrastructure-stack.md`
- [ ] `IEventBus` / `ICacheService` / `ISecretProvider` used; direct SDK
  injection absent.
- [ ] Topic naming `learnstack.{module}.{aggregate}`.
- [ ] APISIX in standalone YAML-reload mode; routes under `infra/apisix/` per
  [30-api-gateway.md § 2](../../../docs/architecture/30-api-gateway.md).
- [ ] Hub contract surface still satisfies ADR-0034's two invariants; any new
  endpoint carries its ADR and lands in both repositories.
- [ ] Producer INSERT uses its announced transaction. ADR-0046 dispatcher
  transitions use fresh tokens and atomic terminal audit; transport-owned shared
  inbox acquisition precedes handler construction (P02b-3 Steps 2–3 delivered;
  Step 5 activates both real defaults).
- [ ] Manifest readiness preserves required Pending rows. Active publication
  means durable acceptance; subscriber retry/terminal/replay state is independent
  of the producer budget. Check catalogue status before claiming enforcement.

### Step 4 — Architecture-test coverage

For each rule introduced or implied by the diff:

- [ ] Does an existing architecture test enforce it? If yes, will it pass on
  this diff?
- [ ] If the rule is new, is the architecture test scheduled (use
  [add-architecture-test](../add-architecture-test/SKILL.md))?

If the architecture-test set wouldn't catch a regression of the rule, the
rule is effectively documentation-only; flag this.

### Step 5 — Cross-document update audit

A change in one corner of the corpus often needs sibling updates. Walk this
checklist:

- [ ] New domain term → glossary updated.
- [ ] New ADR → `decisions/README.md` index updated.
- [ ] Standard changed → its `Derives from:` header references the relevant
  ADR.
- [ ] Architecture doc changed → cross-references to standards + ADRs
  refreshed.
- [ ] Phase deliverable changed → `docs/roadmap/phase-NN-*.md` updated.
- [ ] Packet record written → a dated entry in the phase's delivery log, the
  packet's Status row updated, and no status narrative added to the phase doc,
  `CLAUDE.md`, the README or the roadmap index; `make docs-index` was run and
  `make lint-docs` passes.
- [ ] Module added / module spec changed → `docs/modules/<m>/audit.md` and
  `docs/modules/<m>/permissions.md` updated.
- [ ] Frontend i18n key changed → `I18n:` commit trailer present.
- [ ] Hub-side change in this repo → flagged for coordination with
  `learnstack-hub` repo (the contract surface is shared; see ADR-0034).

### Step 6 — Output

For `report` mode, group gaps by severity:

```markdown
## Standards check — <commit / branch / PR>

**Verdict.** <Pass / Pass with minor gaps / Fail.>

### Blocker (hard-rule violation — forbidden by CLAUDE.md or an Accepted ADR)
- **[file:line or doc]** <rule> — <how it's violated> — <fix>

### Major (standard violation requiring change before merge)
- …

### Minor (small gap; consistent fix expected but not strictly blocking)
- …

### Cross-document update needed (sibling docs out of sync)
- …

### Notes (informational; no action required)
- …
```

For `pass` mode, return a one-line verdict and the gap count by severity.

## Validation

- Every applicable standard walked, even with zero findings (silence is
  ambiguous; affirmative pass is not).
- Every Blocker / Major gap has a concrete fix proposal.
- No gap is silently dropped — Minor and informational gaps are visible.
- The verdict matches the gaps (no "Pass" with three Blockers).

## Common pitfalls

- **Stopping at the hard-rule pass.** Hard rules are a floor; per-standard
  rules add depth. Walk both.
- **Treating "no architecture test for this rule" as "rule doesn't apply".**
  It applies; the test gap is itself a finding.
- **Skipping the cross-document audit.** A change that's locally correct but
  doesn't propagate to glossary / matrix / ADR creates rot.
- **Conflating with code review.** This skill is mechanical — "does the rule
  hold?". Quality / design / security depth is
  [code-review](../code-review/SKILL.md)'s job.
- **Flagging style preferences.** This skill enforces written rules; if a
  rule isn't in the corpus, don't flag it — open an ADR or a PR against the
  standard.
- **Domain-flavoured names slipping through.** Easy to miss; grep the diff
  for `english`, `cefr`, `yoga`, `asana`, `kyu`, `dan`, `code_challenge`
  if you have any doubt.
- **`docs/analysis/` residual references.** Common slip in copy-paste from
  research notes. Re-scan before declaring pass.
