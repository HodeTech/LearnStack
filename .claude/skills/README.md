# LearnStack Agent Skills

This directory contains reusable, task-focused instruction packs ("skills") for AI
coding agents working on LearnStack. Each subdirectory is a single skill; its
`SKILL.md` carries YAML frontmatter (`name`, `description`) that lets the agent
runtime pick or skip the skill without reading the whole body.

Skills are **project-local** and live in this repository (`.claude/skills/`). They
apply to every agent runtime that respects the Claude Code / `AGENTS.md` skills
convention.

## How to use

### Which skill runs first?

Pick one row for the user's intent. Review runs two skills in order. For
implementation, the entry point dispatches the other skills.

| User's intent | Entry point | What it does |
|---------------|-------------|--------------|
| "Implement / geliştir / yap / ekle / refactor X" (substantive work) | **[implement-task](implement-task/SKILL.md)** | The default for any non-trivial change. Step 1 dispatches `start-task` internally; subsequent steps walk the workflow-specific skill, run linter + tests, update docs, commit, and produce a review-agent prompt. |
| "Plan / scope / orient me on X, don't implement yet" | [start-task](start-task/SKILL.md) | Standalone scoping pass. Reading order + hard-rule walk + which workflow-specific skill the implementation will eventually need. Stops when the plan is clear. |
| "Review this diff / PR" | [standards-check](standards-check/SKILL.md), then [code-review](code-review/SKILL.md) | Run `standards-check` first (5-min mechanical conformance gate), then `code-review` (security + bug + optimisation + refactor + LearnStack-specific lenses). |
| "Explain / what is …" (informational) | none — answer directly | Don't load a skill to chat. |
| One-line typo / comment fix | none — edit directly | Skills are for workflows, not single-line edits. |

### Why `implement-task` is the default

The most common pattern in this project is: user describes a task →
implementation → tests → docs → commit → review. Running each phase as a
separate skill (start → workflow → tests → docs → commit) is exactly what
`implement-task` orchestrates as a single disciplined pass. Calling
`implement-task` is **not** "running the long workflow on a small task" —
trivial steps (no docs to update, no migration, …) drop out naturally.

### Composition

- `implement-task` **dispatches** `start-task` in Step 1, then `add-*` workflow
  skill(s) in Step 4, `standards-check` in Step 5 and `run-tests-locally` in
  Step 6. It uses `update-glossary` and `commit-and-pr` where applicable.
- When invoked on its own, `start-task` stops at planning.
- `code-review` and `standards-check` are **post-implementation gates**.
  `implement-task` Step 10 uses the `code-review` template to prepare a prompt.
  The user dispatches a separate reviewer to run the two review skills.

If no skill matches, default to the [Standards](../../docs/standards/README.md)
index plus the relevant [Architecture](../../docs/architecture/) doc.

## Skill catalogue

### Process

| Skill | When to use |
|-------|-------------|
| [implement-task](implement-task/SKILL.md) | The default entry point for substantive work — scope, implement, self-check, run linter + tests, update docs, commit, produce a review-agent prompt. |
| [start-task](start-task/SKILL.md) | Lightweight scoping-only entry point. Reading order + alignment check. Use when you don't need the full end-to-end workflow. |
| [write-adr](write-adr/SKILL.md) | Capturing a one-time architectural decision. Uses Decision Drivers + Considered Options template. |
| [commit-and-pr](commit-and-pr/SKILL.md) | Conventional Commit + applicable trailers + PR body conventions. |
| [update-glossary](update-glossary/SKILL.md) | Introducing a new project-specific term anywhere in the corpus. |

### Review

| Skill | When to use |
|-------|-------------|
| [code-review](code-review/SKILL.md) | End-to-end review across security, bugs / potential bugs, optimisation, refactor / Clean Code, and LearnStack-specific structural rules. Also composes the review-agent prompt for delegation. |
| [standards-check](standards-check/SKILL.md) | Mechanical conformance pass against the standards corpus + CLAUDE.md hard rules. Narrower than `code-review` and faster; run it first. |

### Backend — core workflows

| Skill | When to use |
|-------|-------------|
| [add-backend-module](add-backend-module/SKILL.md) | Scaffolding a new modular-monolith module (`LearnStack.Modules.<Name>.*` four-package layout). |
| [add-tenant-owned-entity](add-tenant-owned-entity/SKILL.md) | Adding a `[TenantOwned]` / `[OrganizationScoped]` aggregate with EF filter + RLS migration + isolation tests. |
| [add-mediatr-handler](add-mediatr-handler/SKILL.md) | Adding a command or query handler that participates in the MediatR pipeline (Result, FluentValidation, audit). |
| [add-integration-event](add-integration-event/SKILL.md) | Publishing or consuming an integration event (outbox + inbox guard + Dapr topic). |
| [add-background-job](add-background-job/SKILL.md) | Adding module-owned transactional/external jobs, delayed submissions, capacity declarations or durable recurrence through the typed H1 runtime. |
| [add-ef-migration](add-ef-migration/SKILL.md) | Producing an EF Core migration with RLS-aware patterns and the project naming convention. |
| [add-permission](add-permission/SKILL.md) | Registering a permission key with the closed action set and scope (Platform / Tenant / Organization). |
| [add-feature-key](add-feature-key/SKILL.md) | Extending the backend feature, limit and killswitch registries and reading through `IFeatureFlags`. |
| [wire-dapr-pubsub](wire-dapr-pubsub/SKILL.md) | Declaring a Dapr pub/sub topic with the `learnstack.{module}.{aggregate}` convention and `InProcessEventBus` dev fallback. |
| [wire-cross-cutting-foundation](wire-cross-cutting-foundation/SKILL.md) | One-time foundation wiring per backend host — `IExceptionHandler`, 8-step MediatR pipeline, Serilog + OTel, `TenantContextSpanProcessor`, `IErrorTrackingProvider`, `IProviderResilience<TPort>`. Phase 02a deliverable per [ADR-0032](../../docs/decisions/0032-exception-handling-logging-and-observability.md). |
| [add-provider-adapter](add-provider-adapter/SKILL.md) | Adding an external-integration adapter (LiveKit / Stripe / Iyzico / Meilisearch / SeaweedFS / Keycloak / …) with port interface, SDK-exception → `ProviderException` translation, and Polly v8 `ResiliencePipeline` via `IProviderResilience<TPort>`. |

### Backend — guard rules

| Skill | When to use |
|-------|-------------|
| [add-architecture-test](add-architecture-test/SKILL.md) | Encoding a structural rule (cross-module reference ban, naming, marker presence) as a non-skippable test. |
| [add-audit-coverage](add-audit-coverage/SKILL.md) | Extending a module's MUST/SHOULD/MAY audit matrix and wiring `AuditLogBehavior` coverage. |

### Frontend

| Skill | When to use |
|-------|-------------|
| [add-frontend-route](add-frontend-route/SKILL.md) | Adding a route under `(public)` / `(studio)` / `(portal)` with tenant + organization + locale resolution. |
| [add-page-block](add-page-block/SKILL.md) | Planning built-in blocks and tenant-defined `TenantPageBlock` data for the Phase 04/06 registry. |
| [add-i18n-key](add-i18n-key/SKILL.md) | Translation key with the proper namespace + ICU MessageFormat. |
| [add-feature-gated-ui](add-feature-gated-ui/SKILL.md) | Planning feature and limit checks in the Phase 06 UI. |

### Tenant Customization

| Skill | When to use |
|-------|-------------|
| [add-tenant-content-type](add-tenant-content-type/SKILL.md) | Authoring a `TenantContentType` JSON Schema (data, not code). |
| [add-tenant-scoring-rule](add-tenant-scoring-rule/SKILL.md) | Authoring a `TenantScoringRule` DSL expression for assessment scoring. |
| [add-tenant-completion-rule](add-tenant-completion-rule/SKILL.md) | Planning `TenantCompletionRule` for the Phase 05 evaluator and Phase 07 Enrollment consumer. |

### Tests

| Skill | When to use |
|-------|-------------|
| [add-integration-test](add-integration-test/SKILL.md) | Testcontainers integration test with the mandatory tenant + organization isolation pair. |
| [run-tests-locally](run-tests-locally/SKILL.md) | Running unit / integration / architecture / E2E suites locally and interpreting failures. |

### Operational

| Skill | When to use |
|-------|-------------|
| [local-dev-setup](local-dev-setup/SKILL.md) | `make dev` starts PostgreSQL, Keycloak, SeaweedFS, LiveKit, Meilisearch, Mailpit and Coturn. `make dev-gated` adds the [gated services](../../infra/compose/README.md) on demand. |
| [seed-tenant](seed-tenant/SKILL.md) | Converging local tenant data and demo content. `make seed` also reconciles the development realm. |

## Authoring a new skill

Each `SKILL.md` carries YAML frontmatter:

```yaml
---
name: <skill-name>            # kebab-case; matches the directory name
description: >
  <one-line summary + when-to-use + when-not-to-use>
---
```

The body follows the structure: **Purpose**, **When to use** / **When not to use**,
**Inputs**, **Workflow** (numbered steps with checkpoints), **Validation**, **Common
pitfalls**. Keep each skill under ~250 lines; split into reference files in the
skill's directory when content grows. Prefer linking to the canonical doc (ADR,
standard, architecture doc) over copying its content.

Several existing skills exceed the target. Check current lengths with
`wc -l .claude/skills/*/SKILL.md` from the repository root. The guideline
applies to new skills and helps identify existing ones that would benefit
from a separate reference file.

## What skills are not

- **Not duplicates of standards.** A skill is a *workflow* for a specific task, not a
  rewrite of [docs/standards/](../../docs/standards/). Skills cite standards; they
  don't restate them.
- **Not decisions.** Decisions live in [ADRs](../../docs/decisions/). A skill assumes
  the decision is made and walks the agent through executing the resulting work.
- **Research.** Keep exploratory notes in the private research directory.
