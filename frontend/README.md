# LearnStack Frontend Monorepo

The pnpm workspace contains one Next.js product app for institution sites,
Studio and portals. The proposed live lesson marketplace will use the same app,
with its own public catalog and scoped account workflows. The Hub operator
portal lives in the separate `learnstack-hub` repository.
[Single-app decision](../docs/decisions/0009-frontend-single-app-first.md) ·
[Marketplace pilot](../docs/roadmap/phase-09a-course-marketplace-pilot.md) ·
[Web routes](apps/web/README.md#route-groups)

## Layout

```
frontend/
  apps/
    web/                       # @learnstack/web (Next.js 15, App Router)
  packages/
    config/                    # eslint + tsconfig + tailwind presets
    sdk/                       # generated types, public helpers and server transports
    ui/                        # design-system primitives (placeholder)
```

`apps/web/src/lib/customization/` owns the web customization helpers.
[Customization runtime](apps/web/README.md#customization-runtime-adr-0018)

## Prerequisites

- Node 22.23.1 (see [.nvmrc](.nvmrc)).
- pnpm 9.12.3. Bootstrap with `corepack enable && corepack prepare pnpm@9.12.3 --activate`.

## Common Commands

```bash
node scripts/install-frontend.mjs             # frozen workspace install and verification
pnpm --filter @learnstack/web dev             # native HTTPS ingress; prepare TLS first
pnpm lint                                     # eslint across the workspace
pnpm typecheck                                # tsc --noEmit across the workspace
pnpm test                                     # guarded Vitest workspace runner
```

The managed SDK build emits all package entry points. The SDK typecheck
includes generated declarations, even though the shared TypeScript preset
skips library checks for consumers. UI lint covers React hooks and JSX
accessibility, and its test suite verifies both rules.

Before starting web, follow the root [HTTPS Quickstart](../README.md#quickstart):
`make public-env` prepares the paired private configuration; hosts and mkcert trust
remain explicit developer steps. Start `make public-api` in another terminal.
The native ingress serves the configured tenant hosts over HTTPS on port 3000.
Optional tenant sign-in and its private opt-in are documented in the
[web setup](apps/web/README.md#optional-tenant-sign-in). Public-only operation is
the default; realm configuration alone does not activate a browser session.
Use the native launcher for the localized catalog, course and lesson pages.
Phase 02d owns the delivered public renderer, manual accessibility evidence
and seeded browser proof. Phase 06 owns the broader Playwright Test/axe suite
and the shared portal foundation used by the future marketplace.
[Public renderer](../docs/roadmap/phase-02d-walking-skeleton.md) ·
[Shared portal foundation](../docs/roadmap/phase-06-renderer-admin-studio.md#shared-portal-foundation)

## Seeded browser and Lighthouse proof

From a fresh checkout without root `.env`, web `.env.local` or
`artifacts/public-demo`, run:

```bash
# from frontend/, after the locked dependency install above
pnpm exec playwright install --with-deps chromium
cd ..
make demo DEMO_MODE=ci
```

The shared lifecycle builds the production API/native renderer, seeds an isolated
tmpfs-backed Compose project, stops its Keycloak and runs nine linked product
pages plus 27 cold audits. Docker, .NET, Node, pnpm, OpenSSL and make are required;
fixed application/Compose ports must be free. It uses disposable private TLS and
certificate-specific browser trust without system hosts/trust changes. Review
`artifacts/public-demo/receipt.json`, all 27 JSON/HTML report pairs and browser
screenshots; proof and owned cleanup must both pass. Follow
[Running tests locally](../.claude/skills/run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse)
for the complete workflow. The packet's Step 4 record and
[branch protection](../.github/CONTRIBUTING.md#branch-protection-settings-on-main)
own real CI receipts and required-check activation; local success alone does not
establish activation. Human foreground `make demo` retains the manual HTTPS setup.
