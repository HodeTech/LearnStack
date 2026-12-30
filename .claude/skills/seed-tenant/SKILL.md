---
name: seed-tenant
description: >
  Provision and converge LearnStack's local demo tenants through the real request
  pipeline. USE FOR: first-run seed, reruns after migrations, request-level isolation
  fixtures and data-only showcases. P02d-2 includes enabled locales, built-in and
  tenant-specific definitions, complete branding and scoped Course/Lesson content.
  DO NOT USE FOR: production provisioning, production reseeding, Hub licensing,
  production identity provisioning or domain-specific application branches.
---

# Seeding a tenant

## Purpose and current scope

The [P02d-2 accepted package](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-2-decision-package-2026-10-02)
records the decisions. Step 4 delivers the complete inventory and contextual
verification; both implementation review rounds and final verification passed.
P02d-2 is merged, and P02d-4 supplies public API reads. The accepted
[P02b-3 package](../../../docs/roadmap/phase-02b-delivery-log.md#p02b-3-decision-package-2026-10-13)
adds shared create-only defaults and the semantic built-in handoff; its
[Step 5 record](../../../docs/roadmap/phase-02b-delivery-log.md#p02b-3-step-5--useful-defaults-and-semantic-seed-handoff-2026-10-13)
owns current validation/review status. Server ingress/transport
belongs to P02d-5; P02d-6 pages and P02d-7's shared foreground/CI demo are delivered.
Step 3 supplies the narrow browser/Lighthouse proof; its
[delivery record](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-7-step-3--browser-and-audit-proof-2026-10-11)
owns local execution and reviews. The packet's Step 4 record owns real CI receipts
and activation. Do not claim a rendered demo from seed alone.

[SeedData](../../../backend/src/LearnStack.Tools.Seeder/SeedData.cs) owns all demo
identities, schemas, labels, palettes, bodies and computed inventory. The runner
has no English/Yoga branch. Adding a pure content shape changes data, not a module;
stateful entitlement and external capabilities remain the
[genericity boundary](../../../docs/architecture/01-platform-vision.md#genericity-boundary).

## When to use

- Local development first run or safe repeat.
- Request-level isolation tests using the shipped data declaration.
- A new data-only showcase whose required aggregates already exist.

## When not to use

Follow the [operator runbook](../../../docs/runbooks/tenant-onboarding.md) for
production onboarding. Licensing belongs to the Hub.
This skill never resets or reseeds production, creates a platform administrator,
or supplies enrollment, learner identity, commerce or live-session data.

## Inputs

The data set is the input; there is no `--tenants` flag. The production entry point
uses `SeedData.All`. `SeedRunner.RunAsync` accepts alternate declarations for tests.
Connection configuration arrives in the environment, not command-line arguments.
Both the owned launcher and the direct tool refuse a role other than `learnstack_app`.
The shared application data-source guard also refuses direct or transitive access
to a BYPASSRLS/superuser role on every physical connection.

## Workflow

### 1. Check the environment and migrations

If native back-channel logout is explicitly enabled, complete the
[operator setup](../../../infra/keycloak/README.md#native-back-channel-logout)
first. Shared preflight qualifies private-source agreement, owned callback
leaf/key/public CA and the separate public root for the existing native leaf
before stack or realm mutations. Normal seed convergence verifies the actual
running Keycloak trust route and exact web callback fields, then performs an
independent readback and zero-write rerun. A foreign retained callback requires
explicit operator correction. Default-disabled seed remains usable without
callback certificates; never read private settings into a transcript.

Prepare the selected private source before `make dev` or `make seed`: it must
include `KEYCLOAK_WEB_CLIENT_SECRET`, retain an existing confidential secret,
and be a current-user-owned regular, nonsymlink, single-link file without
group/other permissions. For a verified legacy file, explicitly run
`chmod 600 .env` (or the selected path); Makefile creation does not repair it.
Follow [secret continuity and recovery](../../../infra/keycloak/README.md#secret-continuity-and-recovery)
on mismatch. Do not read secrets into an agent transcript or place them on argv.

```bash
make seed
```

This target starts the selected stack and waits for PostgreSQL before migration.
`scripts/seed.mjs` then checks full Compose health and both realm issuers before
running the fresh Release Seeder DLL and then the shared development-only realm
reconciler. Both combined entries reject an incomplete selected private realm
source before infrastructure work. Check existing files for every required
credential, including both demo passwords and the API client secret. The [realm guide](../../../infra/keycloak/README.md) owns the exact
contract and delivery status. `scripts/compose.mjs` shares project/files/env
selection with the demo lifecycle; inherited Compose profiles cannot widen its
default set.
It verifies the effective Docker context before starting the selected stack.
Seed preparation reports fixed stage progress and closed failure reasons rather
than forwarding potentially sensitive child output. On cancellation/failure,
wait for owned cleanup; follow [lock recovery](../../../infra/keycloak/README.md#lock-recovery)
if the previous realm owner left its exclusive lock.
The owned seed/demo launchers pass only the selected application connection,
identity authority and coupled auxiliary connection strings to runtime children,
with `Deployment__Mode=Development` for their owned local stack. Restore/build and
credential-free projection children receive process prerequisites without those
runtime values. Proxy and trust prerequisites remain available; migration,
platform, dispatcher and provider-admin credentials do not enter a Seeder child.

The direct tool reads its process environment; it does not load `.env`. It runs only
with `Deployment__Mode=Development` and exits 2 before reading any credential
otherwise: production tenants are onboarded through the operator surface
([runbook](../../../docs/runbooks/tenant-onboarding.md), ADR-0102 § 10). Supply
`Deployment__Mode=Development`, `ConnectionStrings__Default`,
`Identity__AuthorityId` and `Authentication__Tenant__Issuer` from the selected private
configuration. The
authority must already be installed: `make seed` passes the stable pair through
`make migrate`, whose deployment installer runs before content seeding. The
Seeder never installs, rewrites or infers that anchor. A schema-only migration
without the pair is insufficient for application seeding.

`ConnectionStrings__IdentityAuthorization` and
`ConnectionStrings__AuthorizationEvidence` form one guarded pair. Only explicit
`Deployment__Mode=Development` permits their omission for the supported direct
PostgreSQL topology; another or missing mode requires both. PgBouncer requires
the explicit pair and separately reserved backend lanes even in Development.
[The topology contract](../../../docs/standards/12-infrastructure.md#authorization-and-evidence-topology)
owns those requirements; matching connection strings or authority establish no
capacity qualification.

After exporting the required values without printing them, run from `backend/`,
where `global.json` pins the SDK:

```bash
(cd backend && dotnet run --project src/LearnStack.Tools.Seeder --configuration Release)
```

Do not put a real connection string on `argv` or print it. The owned launcher
reads its selected private source; the agent should not expose that file. There
is no `make seed-tenant`, `infra/seed/`, or seed-reset command.

### 2. Read the declaration

Fixed tenant, organization, host and authored curriculum IDs are preserved.
P02b-3 discovers built-ins by semantic key/version and verifies their complete
Active shape while retaining the stored ID; new built-ins mint owner UUIDv7 IDs.
English's host remains tenant-wide; Yoga's host maps to Studio One. The exact
[accepted inventory](../../../docs/roadmap/phase-02d-delivery-log.md#seed-inventory-and-ownership)
and `SeedData` own the choices; this skill does not keep a second literal list.

The inventory includes enabled/default locales, unchanged Active `card`/`plain`,
each tenant's own Active type/taxonomy, one tenant-wide `branding.theme`, and
courses/lessons with explicit exact pins, scope, policy, translations and state.
All body/schema/label data pass the ordinary validators. No remote media, fonts,
URLs or logo are seeded. Restricted publication grants no anonymous lesson access
([ADR-0050](../../../docs/decisions/0050-publication-and-course-content-access.md)).

### 3. Execute acts through the pipeline

[SeedRunner](../../../backend/src/LearnStack.Tools.Seeder/SeedRunner.cs) sends:

1. Provisioning, followed by default-organization verification, second organization
   and host mapping. The tenant starts Trial. Provisioning alone writes the
   sanctioned Tenant/Organization pair ([ADR-0042](../../../docs/decisions/0042-tenant-provisioning-cross-aggregate-transaction.md)).
2. Enabled locales, with the declared default first.
3. The two built-ins through separate shared initialization commands; each new
   root is Active at one save, generation bump and MUST audit. Tenant-authored
   definitions retain separate exact-ID registration and publication.
4. Complete branding, in tenant-wide scope.
5. Draft Course/Lesson creation and each translation, followed by each selected
   publication. Course and Lesson publication remain independent.

Every request gets a fresh composed trusted context. Provisioning writes unresolved;
verification reads resolved. Tenant-wide acts announce null organization. Scoped
roots, their translations and publication announce the exact root organization.
The runner never writes `ITenantContextAccessor.Current`, opens a private
transaction, calls a tenant setter, mutates EF state or executes seed SQL.

The canonical `AuthorizationBehavior` remains at step 5 of the unchanged eight-step
pipeline. Module policy sources and the finite `SeedOperationSource` classify each
act; an actor UUID alone supplies no bypass. The process owns one qualified,
two-slot evidence source shared by every per-act provider. Startup checks the
application role, installed authority and actual business/evidence database
identity before dispatch. The common evidence barrier records attributable finite
seed refusals independently of ordinary audit `Off`; no generic business-source
fallback supplies that evidence. The process disposes the source after all acts.
Startup qualification failure emits a fixed diagnostic without provider details.

### 4. Converge or fail safely

[SeedVerification](../../../backend/src/LearnStack.Tools.Seeder/SeedVerification.cs)
checks exact identity, ownership, scope, pin, state and content before a skip.
Contextual module-owned `ISender` queries return immutable value DTOs and are audit
Off; they have no endpoint or unresolved/public marker. Internal ports retain typed
IDs; contract-local IDs cross the module boundary as Guid under ADR-0023.

- Missing acts write through the ordinary command.
- Completed acts skip before invoking a writer, so the second completed run changes
  no root, timestamp, version, generation or audit row.
- Built-ins require exact Active version/shape but allow matching warm/generated
  IDs. Any Draft, deprecated, deleted or successor history is preserved; a failed
  demo postcondition refuses without overwrite. Initialization and registration
  share the transaction-owned semantic concept lock.
- Authored creation accepts only the declared Draft intermediate or intended final state
  with matching immutable data. Definition creation accepts Draft/Active, with a
  separate publication act verifying Active.
- Existing translations are checked before draft-only insertion. JSON object
  property order is immaterial; descriptor arrays and authored strings remain exact.
- Contextual Off queries check the logical key's Active identity before registration.
  Customization publication sets `RequireNoIncumbent`; a different Active revision
  is refused before mutation, while ordinary revision succession remains available.
- A typed uniqueness/concurrency/lifecycle race gets one fresh-scope completed
  postcondition check. Generic failures are never success and there is no retry loop.
- A mismatch stops nonzero; the runner does not overwrite, unpublish, rebind,
  reactivate, choose a newer revision or borrow another tenant's identity.
- If another run has not completed the exact act yet, this run fails safely. Re-run
  explicitly after the competitor finishes; a failed command is not convergence.

The process entry point exits 2 for missing connection configuration, 1 for a
refused credential or run failure, and 0 for a completed run. Completed acts remain
durable; a later explicit run resumes the remaining acts. If a different revision
becomes Active between authored registration's pre-read and post-read, the newly
committed
Draft, generation increment and audit remain durable; the run refuses and requires
explicit operator reconciliation. It does not retire either revision or undo an
already committed act.

### 5. Verify

[SeederTests](../../../backend/tests/LearnStack.Tests.Integration/Database/SeederTests.cs)
uses disposable migrated databases and writes as `learnstack_app`. It proves fresh
inventory, exact DTO/scope/state, unchanged rerun, interrupted recovery, a coordinated
provisioning race, semantic JSON equivalence and mismatches without overwrites.
`TenantIsolationHttpTests` checks both mapped host classes and filtered/raw RLS
customization reads; expected projections come from `SeedData`.

The [caller fence](../../../docs/standards/21-architecture-tests-catalogue.md#seeder_does_not_call_tenant_context_setters)
and planted companions catch calls, method groups, private transactions, accessor
assignment, announcing SQL, direct EF mutations and ad hoc database commands.
A separate guard requires the direct tool to build its pool through the shared
application-role guard. G20(a)'s literal reader observes the actual declaration
and fails on unreadable/empty data. P02d-7 Step 2 implements G20's nonempty exact
demo-literal source fence across backend/frontend/scripts, dirty/clean controls and
the backend production-project Seeder-reference ban. The bounded schema-replacement
companion checks data-driven behavior. These controls do not prove the absence of every
possible computed-identity branch; the
[Step 2 record](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-7-step-2--genericity-and-exit-foundations-2026-10-11)
owns their delivered scope and review evidence.

`SeedOperationSourceTests` checks canonical registration, finite provenance,
scope closure and explicit missing-factory evidence loss. The real-database
`SeedAuthorizationActivationTests` exercises finite refusal durability through
the shared qualified source. These focused subjects do not qualify production
capacity or complete the packet; the Phase 03 Status block owns that state.

### 6. Reach the hosts

The existing names remain under `*.learnstack.local`. P02d-5/G32 accepts manual
hosts aliases and local HTTPS; Step 1 supplies the native launcher and private
shared-source configuration. Follow [local HTTPS setup](../../../README.md#2-set-up-local-https)
for explicit CA trust/leaf creation and `make public-api` / `make public-web`.
Repository scripts never edit hosts or system trust. P02d-5 delivers live-host
bootstrap and locale entry; P02d-6 supplies pages. `make demo` now owns the
foreground production launch, while P02d-7 Step 3 supplies browser/audit proof.
For the isolated proof, install managed Chromium and use `make demo DEMO_MODE=ci`
from a fresh checkout, following
[run-tests-locally](../run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse).
Seeding alone supplies no browser render.

### 7. Reset only an explicitly disposable development environment

An exact rerun is the normal recovery. A reset destroys local volumes:

```bash
make clean
make dev
make seed
```

Never run the destructive reset without the user's authorization. Tests drop only
the database they created, preserving append-only audit controls in the shared stack.

## Phase ownership

| Data / surface | Owner |
|---|---|
| Keycloak OIDC and realm reconciliation | Phase 02b |
| Users, memberships, roles, invitations and custom fields | Phase 03 |
| CMS pages/media, locale lifecycle and customization revision editors | Phases 03–04 |
| Versions, modules, items, scoring and completion rules | Phase 05 |
| Studio editors, branding override/merge and rich renderer coverage | Phase 06 |
| Enrollment, course access evaluation and progress | Phase 07 |
| Templates | Phase 08a |
| Availability, scheduling, classroom and reservations | Phases 08b–08c |
| Billing and commerce | Phase 09; proposed Course Marketplace Phase 09a |
| Hub entitlement projection | Phase 02c, demand-gated under ADR-0035 |

## Adding a showcase

Add its explicit records to `SeedData`, keep fixed identities unique, and supply
localized schemas/bodies/pins supported by shipped contracts. Derive inventory and
test expectations from the declaration. A new locale must be enabled before its
translation is written. Domain-specific application behavior requires the owning
phase's platform-feature decision; it cannot be hidden inside seed orchestration.
P02b-6 Step 1 declares development authentication personas in `SeedData.IdentityUsers`
and exposes credential-free `--identity-manifest`; that mode opens no data source.
Fresh Keycloak accounts come from the checked realm import. The accepted
[P02b-6 package](../../../docs/roadmap/phase-02b-delivery-log.md#p02b-6-decision-package-2026-10-20)
owns the separate development reconciler, awaited by both combined seed/demo
entries after application seed convergence. Its
[Step 4 record](../../../docs/roadmap/phase-02b-delivery-log.md#p02b-6-step-4--real-identity-qualification-and-closeout-2026-10-21)
owns real account/API qualification and the completed independent reviews.
Direct .NET seeding creates no provider account or application membership.

## Validation

- Verify the declared inventory and unchanged rerun with the Step 5 tests.
- Check the command exits successfully and the expected tenant and scope match
  `SeedData`. Use Step 6 for any browser claim.

## Common pitfalls

- A successful direct Seeder run covers application data only. Use `make seed`
  for development realm reconciliation as well.
- On a mismatch, inspect the failed postcondition in Step 4. Avoid overwriting
  records or resetting volumes to make the check pass.
