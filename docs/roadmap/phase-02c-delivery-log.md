# Phase 02c — delivery log

[Phase 02c](phase-02c-hub-foundation.md) owns the LearnStack integration
plan and Status. The [Hub roadmap](https://github.com/HodeTech/LearnStack-Hub/blob/main/docs/roadmap/README.md)
owns the Hub packet records.

<!-- BEGIN GENERATED INDEX: scripts/delivery-log-index.py — run `make docs-index`; do not edit by hand -->

**Index**

- [Status archive](#status-archive) — 44 lines
  - [Original Hub status and resolved branch risk (2026-12-29)](#original-hub-status-and-resolved-branch-risk-2026-12-29) — 42 lines

<!-- END GENERATED INDEX -->

## Status archive

### Original Hub status and resolved branch risk (2026-12-29)

The entries below preserve the historical summaries from the integration plan.
Links now point to their owners. See the Hub roadmap for current packet state.

> **Status (2026-05-21).** **P02c-0 — Repository bootstrap ✅**
> The sibling `learnstack-hub` git repository exists
> (GitHub: https://github.com/HodeTech/LearnStack-Hub). Backend solution
> (`LearnStack.Hub.slnx`, 7 core projects + 4 test projects) builds green;
> frontend pnpm monorepo (`apps/operator-portal` + `packages/{config,sdk,ui}`)
> typechecks, lints and builds; Hub CI (backend + frontend + meta + secret-scan)
> mirrors LearnStack's shape; documentation skeleton in place, including the
> `HUB-NNNN` Hub-internal ADR series. No Hub domain code.
>
> **Status (2026-08-08).** The Hub plan moved to the Hub repository. `P02c-1`
> through `P02c-7` — Hub domain core, Hub-side internal API, operator portal,
> custom-domain lifecycle, licence keys and the Hub exit gate — are now planned,
> tracked and shipped in [the Hub roadmap](https://github.com/HodeTech/LearnStack-Hub/blob/main/docs/roadmap/README.md), one document per packet.
> The `P02c-N` identifiers are unchanged; they are load-bearing across both
> repositories. This document is no longer a status mirror. It carries **only the
> LearnStack-side work**, which is the half that lands in this repository.
>
> **`P02c-1` on the Hub side shipped on 2026-08-09**, after a review against the
> restructured corpus found that its domain code conflicts with none of
> ADR-0033/0034/0035 — its entitlement wire shape already carries `grace_until`
> and `generation`, it hosts no endpoint, and its audit behavior is a shell.
>
> **The Hub track is frozen from `P02c-2` onward**, on this phase's trigger — see
> [Goal](phase-02c-hub-foundation.md#goal). That is where the contract surface ADR-0034 redrew actually gets
> built, so it is the packet the freeze protects; holding P02c-1's merged artefact
> would have bought nothing and cost a SharedKernel reconciliation that grows with
> every packet on top. The Hub repository's [P02c-1 record](https://github.com/HodeTech/LearnStack-Hub/blob/main/docs/roadmap/p02c-1-hub-domain-core.md) records
> the same state.

- **~~The frozen Hub branch rots.~~ Discharged 2026-08-09 by merging it.**
  `feat/phase-02c-packet-1-hub-domain-core` was 221 files against a moving base. The
  review that preceded the merge found the rot was the only certain cost: the code
  conflicts with none of ADR-0033/0034/0035, so holding it bought no safety. What it did
  leave is a SharedKernel reconciliation against
  [Packet 3b](phase-02a-kernel-tenancy.md), tracked on the Hub side, which does grow with
  every packet built on top.
