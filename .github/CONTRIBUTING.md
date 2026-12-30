# Contributing to LearnStack

LearnStack is building a platform for people who want to learn or teach, starting
with a live lesson marketplace alongside independent institution sites. Start
with the [platform vision](../docs/architecture/01-platform-vision.md),
[local demo](../README.md#quickstart) and
[roadmap execution order](../docs/roadmap/README.md#execution-order-after-phase-03)
to see how your change fits. The [working agreement](../CLAUDE.md) and
[engineering standards](../docs/standards/README.md) cover repository conventions.

## Branch protection (settings on `main`)

Configure these in **GitHub → Settings → Branches → Branch protection rules
→ Branch name pattern: `main`** so the corpus matches what GitHub enforces:

> **Target settings.** Verify the branch and applicable rulesets in GitHub before
> relying on enforcement. On 2026-12-30 the GitHub API returned an unprotected
> main branch and no applicable rules. The
> [P02d-1 delivery record](../docs/roadmap/phase-02d-delivery-log.md#step-3--packet-completion-2026-09-14)
> documents the configuration verified at that time.
>
> Under the 2026-08-10 maintainer decision, keep the approval count at zero
> and administrator bypass available while only one contributor has write
> access. Activate the two target settings below when a second contributor
> gains write access.

- **Require a pull request before merging**
  - Require approvals: **1** (raise to 2 once the team grows past two
    active contributors).
  - Dismiss stale approvals when new commits are pushed: **on**.
  - Require review from CODEOWNERS: **off** (no CODEOWNERS file yet).
- **Require status checks to pass before merging**
  - Require branches to be up to date before merging: **on**.
  - Required status checks (the job names from `.github/workflows/ci.yml`):
    - `backend (build + unit + arch + contract)`
    - `frontend (typecheck + lint + build + test)`
    - `secret scan (leakwatch)`
    - `meta (compose + commit hygiene + link audit)`
    - `backend integration (Testcontainers)` — **activated in Phase 02a Packet 6**
      with the four-role provisioning suite, one packet earlier than planned:
      Packet 6 ships the first Docker-bound test and is therefore the packet that
      has to split them. The job carries no `vars.ENABLE_*` gate and no placeholder
      step, so it runs on every pull request. **Required since P02d-1,
      2026-09-14.** ADR-0062 retains this exact required name on a fail-closed
      aggregate of ordinary Docker and isolated native-proof executions. Both
      must succeed with complete, nonempty, zero-skip case results matching their
      complementary discovery manifests. Missing/failed/canceled work cannot
      pass through the aggregate. ADR-0063 adds finite ordinary shards and a
      base/Architecture aggregate under the unchanged backend name. Both
      aggregates independently verify current-attempt job/API/artifact evidence,
      exact assigned case unions and complete TRX. Base retains normal Release
      build, format and Hangfire distribution/source/replacement gates. A filter
      alone exits 0 when nothing matches. Use **Re-run all jobs** while the PR
      remains open; successful siblings from earlier attempts cannot satisfy
      the current aggregate. Finish qualification before merging: a closed PR
      may lose the API projection required for its aggregate identity.
      The [testing standard](../docs/standards/06-testing.md#complete-bounded-ci-assignments)
      owns assignment, authority and qualification requirements. All seven
      context names, GitHub Actions app binding and strict up-to-date checking
      remain unchanged.
    - `openapi diff` — **required since P02d-4, 2026-10-04.** The always-running
      job uses pinned policy fixtures, verified base/head snapshots and actual
      first-baseline proof. Its real PR run passed before activation. API read-back
      verifies all six GitHub Actions contexts, strict up-to-date checking and
      every other protection setting unchanged. The
      [packet delivery record](../docs/roadmap/phase-02d-delivery-log.md#p02d-4-step-4-contract-sdk-and-ci)
      records the successful job and activation proof.
      [ADR-0096](../docs/decisions/0096-p035-administration-contract-baseline.md)
      and [ADR-0100](../docs/decisions/0100-p038-federation-contract-transition.md)
      each permit one exact, explicitly approved incompatibility (P03-5, P03-8); raw
      findings remain retained. Additional findings, altered approval/comparison inputs or
      failed tools/controls still refuse. The installer retries only HTTP
      502, 503 and 504 from the pinned release, with at most three attempts
      sharing one 60-second connection budget. Checksum, extraction and
      version errors fail immediately. Actual API/SDK behavior and final-source
      CI qualification remain separate; the job is not a general pre-MVP bypass.
    - `public demo + lighthouse` — **required since P02d-7, 2026-10-11.** The
      first complete [real PR run](https://github.com/HodeTech/LearnStack/actions/runs/38106505383)
      passes before activation. Downloaded artifacts confirm all nine pages,
      27 audits and owned cleanup. Full API read-back confirms seven GitHub
      Actions contexts, strict up-to-date checking, all six previous contexts
      retained and every unrelated protection setting unchanged. The
      [CI and exit closeout](../docs/roadmap/phase-02d-delivery-log.md#p02d-7-ci-and-phase-exit-closeout-2026-10-11)
      records execution, artifact validation and activation proof.
      The separate [reviewed-head verification](../docs/roadmap/phase-02d-delivery-log.md#reviewed-implementation-head-verification-2026-10-11)
      identifies the exact implementation head inspected after activation;
      subsequent heads still require all seven passing checks.
  - P02d-5 keeps the existing check names. The frontend job uses the guarded
    workspace test runner and native production/cleanup controls.
    Package/proof windows and the discovered-file/reported-case evidence scope
    follow [Testing 06](../docs/standards/06-testing.md#frontend-guarded-execution),
    [ADR-0092](../docs/decisions/0092-sdk-completion-and-frontend-job-windows.md)
    and [ADR-0114](../docs/decisions/0114-web-test-and-ownership-matrix-deadlines.md).
    A package stop is not complete detached-family retirement. Backend
    integration also builds a disposable Next app against the real API/PostgreSQL;
    Node 22.23.1/pnpm, frozen frontend dependencies and OpenSSL are required by
    both that job and the frontend native-ingress proof.
    P5 keeps its synthetic transport probe; P6 adds unchanged product-page modes
    for HTML/RSC isolation, pagination, presentation, freshness and recovery.
    These socket/DOM proofs do not claim a browser or manual accessibility audit.
    ADR-0055 adds a separate narrow stock-Next navigation probe and development
    HMR admission controls. Docker integration requires an installed stock
    Chromium browser; CI explicitly checks `/usr/bin/google-chrome` and its
    version before the suite. Local supported binaries are Chrome/Brave on macOS
    and Chrome/Chromium on Linux; a missing browser fails rather than skips.
    The fixture uses an isolated disposable profile and certificate-specific
    public-key trust. Its Flight-to-document navigation and fresh HMR admission
    scope does not deliver P7's browser demo, full Playwright/axe or Lighthouse.
    The [Step 3 record](../docs/roadmap/phase-02d-delivery-log.md#adr-0055-step-3--production-admission-proof-and-closeout)
    owns completed implementation, reviews and execution evidence.
  - P02d-7 replaces the disabled Lighthouse placeholder with the always-running
    `public demo + lighthouse` job under ADR-0056. It installs the locked browser
    tools and Playwright-managed Chromium, then runs `make demo DEMO_MODE=ci` over
    the same lifecycle as local use. Nine actual pages, 27 JSON/HTML audits,
    normalized gzip/CLS/automated-accessibility checks, real quota observation
    and confirmed cleanup are mandatory. Only public reports/screenshots and
    sanitized receipts are uploaded; raw logs, profiles and private TLS/env files
    are excluded. The authorized seventh-context activation followed the complete
    successful real PR run on 2026-10-11. The
    [Step 4 record](../docs/roadmap/phase-02d-delivery-log.md#p02d-7-step-4--ci-enforcement-and-phase-exit-2026-10-11)
    owns the actual run and verified activation/read-back.

    GitHub matches required checks **by name**. The
    [current CI and exit record](../docs/roadmap/phase-02d-delivery-log.md#p02d-7-ci-and-phase-exit-closeout-2026-10-11)
    owns execution and dated API read-back; a workflow edit alone is not a
    protection-setting change.
- **Require conversation resolution before merging**: on.
- **Require signed commits**: optional (off until the team rolls out signing keys).
- **Require linear history**: on (we use squash-merge or rebase-merge, never bubble).
- **Do not allow bypassing the above settings**: on (admins included).
- **Restrict who can push to matching branches**: off (PRs only — no direct push).
- **Allow force pushes**: off.
- **Allow deletions**: off.

The ordinary fast checks retain their approximately three-minute target.
The full-stack job deliberately includes real limiter-window waits. Its
[ADR-0085 window](../docs/decisions/0085-public-demo-ci-execution-window.md) is
22 job minutes with a 19-minute first-step work deadline and a 180-second nominal
reserve. The internal 12-minute serial proof and separate 30-second cleanup stay
fixed. Timing ceilings are not performance targets or a hosted-fit guarantee.
A failing or slow check is investigated rather than skipped on `main`.

## Commit messages

Per CLAUDE.md § Commit conventions:

- **Conventional Commits**: `type(scope): subject` with subject in
  imperative mood, ≤ 72 chars.
- `docs(scope)` for doc-only commits; scope ∈ `architecture | decisions |
  standards | roadmap` or omitted for cross-cutting changes.

## Pull requests

- Title mirrors the primary commit's subject.
- Follow [Git Workflow § Description](../docs/standards/14-git-workflow.md#description)
  for the canonical structure, including migration/rollback details for schema or
  configuration changes and links to the related ADR / phase documents.

## SonarQube Cloud

The [LearnStack project](https://sonarcloud.io/project/overview?id=HodeTech_LearnStack)
uses automatic analysis through the HodeTech GitHub App. Review the default
branch and the pull request analysis separately. Sonar runs independently
of the required Actions checks. Keep only one analysis method active and
do not add a scanner token for automatic analysis.

## Local checks before pushing

```bash
make install        # one-time per clone: deps + git hooks
make lint           # dotnet format --verify + ESLint
make typecheck      # tsc --noEmit
make test           # backend, frontend and local scripts
make lint-docs      # links, roadmap, ADR and test catalogue references
python3 scripts/test-ci-supply-chain.py
python3 scripts/run-realm-node-tests.py
python3 scripts/check-compose.py --relay  # isolated Docker TURN transfer
```

`make test` depends on `install` since Phase 02a Packet 10, so it restores what it is
about to run rather than reporting a failure that is really a missing package. The cost
is that a workspace whose `frontend/pnpm-lock.yaml` disagrees with its `package.json` —
or an offline clone missing a package from the local store — now stops at that
prerequisite. For a backend-only change, `make test-backend` runs the .NET suites without
it. Both commands use Release to match the compiled instruction checks in CI.

`make test` starts Testcontainers since Phase 02a Packet 6, so it needs a Docker
socket and takes noticeably longer than it did. The Docker-bound cases are split
out by `[Trait("Requires","Docker")]`; to skip them, run
`dotnet test backend/LearnStack.slnx --configuration Release --filter "Requires!=Docker"` locally.
CI partitions that population into base and architecture producers, with exact
coverage checked by the required backend aggregate under
[ADR-0063](../docs/decisions/0063-complete-bounded-ci-test-shards.md).

The pre-commit hook (activated by `make install`) runs, on staged files only:
`dotnet format` on `*.cs`; prettier on JS / TS / JSON / Markdown **under
`frontend/`**; shared-subject `next lint --fix` on web JS/TS (including `.mts` and
`.cts`); SDK/UI workspace lint when their JS/TS changes; and, when the binary is
on PATH, Leakwatch. The hook projects the two files with approved examples
through [scan-examples.py](../scripts/scan-examples.py). CI projects the
complete index, rejects symlinks and keeps the rest of each file in scope.
Web source, scripts and root configs
share one subject census with CI; generated `next-env.d.ts`, `.next` and `.server`
are excluded deliberately. CI verifies backend formatting, frontend lint,
Compose configuration and the repository secret scan. The staged Prettier
pass runs locally. There is no separate `make secret-scan` target.

The **commit-msg** hook (same activation) checks the subject against
[Git Workflow § Commits](../docs/standards/14-git-workflow.md#commits): Conventional
Commits shape and 72 characters, judged on the subject git will store. CI's `meta` job
runs the **same hook** on pull requests and pushes to main. The push check also
covers the final squash subject. Run `make test-scripts` for the demo and
seed tooling controls before pushing. A merge is skipped, and git's
autosquash markers (`fixup!`, `squash!`, `amend!`) pass locally so a fixup workflow works
— CI refuses them, so squash before review. Git's own `Revert "…"` subject is refused
everywhere; § Reverts says what a revert's subject is. The `ADR:` and `Module:` trailers
are deliberately not checked: whether a commit owes one depends on judgement a hook does
not have, and a hook that guessed is a hook people disable.

Prettier stops at the `frontend/` boundary, and the root `.prettierignore`
is what enforces it in your editor — `.vscode/settings.json` maps `[markdown]`
to the Prettier extension, which honours that file, so neither format-on-save
nor an explicit Format Document reaches `docs/`. Keep it that way: prettier's
Markdown printer rewrites hard-wrapped prose — it joins blockquote lines and
reads `*` inside a code span as emphasis — and it corrupted a roadmap record
doing exactly that. Nothing verifies its output outside the frontend workspace
anyway, since no CI job runs prettier and `make format` invokes it from
`frontend/`.

Leakwatch builds before v1.6.0 only accept a directory target. CI pins v1.8.0,
which accepts files; the hook detects an older *local* build and skips the scan
with an upgrade hint rather than failing your commit. CI scans the whole tree
either way.

The secret scanner is [Leakwatch](https://github.com/HodeTech/leakwatch)
— MIT licensed, verifier-equipped, hybrid Aho-Corasick + regex + entropy
detection engine. Config lives at `.leakwatch.yaml` + `.leakwatchignore`
at the repo root. Install once for the local pre-commit scan (CI runs it
regardless, this is just earlier feedback):

```bash
brew install HodeTech/tap/leakwatch        # macOS (Homebrew)
# or:
go install github.com/HodeTech/leakwatch@v1.8.0
```

The version is pinned, and to the same one CI installs. `@latest` on the old
`cemililik/` path resolves to v1.5.0 — the module renamed its path at v1.6.0, so
nothing newer is installable there — and v1.5.0 does not understand
`leakwatch:ignore`, so a developer following an unpinned instruction would get a
scanner that disagrees with the one gating their pull request.

If Leakwatch flags an intentional dev credential, prefer:

1. **Inline ignore** at the literal — `# leakwatch:ignore` (or
   `# leakwatch:ignore:<detector-id>` for a targeted skip) at the end
   of the line carrying the dev credential. Lowest blast radius.
2. For immutable examples, review the exact projection in
   `scripts/scan-examples.py`. The hook and CI check the remaining content of
   both files. No development template or service configuration is exempt.
   Run `python3 scripts/scan-examples.py` on the staged tree for CI parity.
3. **`.leakwatch.yaml` config tweak** — last resort; document the why.

## Never

- `git push --force` to `main`. Branch protection blocks it; do not work
  around it.
- Bypass the pre-commit hook (`--no-verify`) for anything but a documented
  emergency. Local formatting checks have their own coverage.
- Edit an Accepted ADR's body outside the two bounded mechanisms in
  [Documentation Standards § Correcting and Amending ADRs](../docs/standards/13-documentation.md)
  ([ADR-0041](../docs/decisions/0041-correcting-false-statements-in-accepted-adrs.md)):
  an inline erratum by default, in-place replacement only for a canonical
  artifact for reuse, both only for a statement false when it entered the record,
  and both owing a dated Amendment in every Accepted ADR the diff changes. A
  changed decision needs a new number. Preserve the original record under
  [ADR-0112](../docs/decisions/0112-decision-record-lifecycle.md).
