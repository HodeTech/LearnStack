# Identity — Module Specification

**Global/contextual storage, common audit, seed handoff and existing-binding API
admission are implemented.** Derived from
jointly Accepted [ADR-0072](../../decisions/0072-application-owned-identity-bootstrap.md)
and [ADR-0073](../../decisions/0073-scoped-membership-and-identity-data-foundation.md),
2026-10-25. The global User/authority model, internal binding/adoption consumers
and central creation owner exist. Contextual tables/commands/manifests below
are implemented; the [Phase 03 Status block](../../roadmap/phase-03-identity-admin.md)
owns current qualification and review state. Jointly Accepted
[ADR-0076](../../decisions/0076-live-scoped-authorization.md) /
[ADR-0077](../../decisions/0077-trusted-authorization-evidence.md) define P03-2 live
authorization and one administrative directory GET. Its confined reader,
canonical policy/evaluator, central denial evidence and HTTP directory are wired
in the API composition.
The additional [ADR-0078](../../decisions/0078-native-session-scope-and-self-entry.md)
and [ADR-0079](../../decisions/0079-bounded-identity-administration.md) contracts are
Accepted. Self-entry storage/HTTP, deliberate native account creation and context
selection, bounded administration routes and native forms are implemented.
Selected protected views consume immutable snapshots prepared by the native
response owner; RSC rendering holds no credential or API-operation capability.
The [phase Status block](../../roadmap/phase-03-identity-admin.md) alone owns current
packet, qualification and review state. The
[bounded contract](#bounded-entry-and-administration-contract) separates these
obligations without treating acceptance as runtime proof.
The ordered admission timing/observation contract additionally derives from
[ADR-0074](../../decisions/0074-membership-admission-under-ordered-locks.md),
Accepted 2026-10-26. The phase Status block owns qualification and review state.
The fixed-seed prerequisite source derives from
[ADR-0080](../../decisions/0080-fixed-seed-prerequisite-read-scope.md); its
acceptance does not qualify the new owner transition or seed race proofs.
The separate fixed-origin completion contract derives from Accepted
[ADR-0081](../../decisions/0081-fixed-seed-completion-before-origin-adoption.md);
its implementation and proofs remain governed by the phase Status block.

## Overview

Identity owns global application bindings, contextual Membership/Profile/
assignments and tenant-wide Role templates. Keycloak owns credentials/provider
authentication; Tenancy owns Tenant/Organization lifecycle; Audit owns audit rows.
Invitations add the scoped offer and its verified acceptance contract under
[ADR-0093](../../decisions/0093-verified-invitation-acceptance-and-handoff.md);
its first writers remain subject to the phase Status block.
Cross-module facts use application contracts, without an Organization FK,
navigation or database join. Branch-specific Role configuration is not selected.

### Global implementation and deployment

P03-1 Step 3 implements one global User/authority model and migration chain,
the common prepared creation owner and eight central audit seams. API composition
denies seed adoption; the ordinary seed/demo handoff is implemented in Step 4.
Existing-binding API admission uses the same read-only contract. The separately
classified global-self bootstrap route uses the bounded entry contract below;
ordinary API admission never creates a User.

For full deployment, supply `ConnectionStrings__Migration`, `Identity__AuthorityId`,
`Authentication__Tenant__Issuer` and the
[Audit witness key](../../runbooks/data-export.md#provision-the-audit-witness-key)
together in the process environment or selected private file.
`make migrate` refuses partial input before migration writes. A complete process
selection takes precedence over file defaults. For schema-only migration supply
only the connection and omit all three registration settings from both sources.
The ID is deployment-pinned and never derived from an issuer URL.
The dedicated deployment child receives the migration credential only in its
environment; restore/build and API processes receive no migration credential.
An exact existing registration is a no-write verification. A conflicting pair
refuses without repair/rebind. Missing authority cannot admit a binding.
See [the environment example](../../../.env.example)
and the [canonical authority contract](../../standards/05-database.md#global-class-and-authority-anchor).

Schema-only migration does not satisfy API startup. Every API host, including one
serving only anonymous reads, requires both runtime configuration keys and the
matching installed authority. Startup qualification rejects missing, unavailable
or mismatched registration before accepting HTTP requests. Direct `dotnet run`
reads process/.NET configuration, not the root `.env`. Restore the intended
configuration when it differs from the selected database; an issuer change is never an
automatic repair. It is the controlled rebind of
[ADR-0104](../../decisions/0104-controlled-issuer-rebind.md), an offline tool on a
confined sixth database role ([runbook](../../runbooks/identity-issuer-rebind.md)):
it proves each Active person's subject is still reported by the new realm and no
closed person's key reappears, preserves `AuthorityId`, keys and actors, and writes an
intent row and a result row with the change. Authority qualification and the
User-creation admission wait for it behind a shared advisory lock and then read the
value it left.

The internal binding service uses explicit startup qualification and fresh,
physically read-only existing-binding transactions; it never creates a missing
binding. Fixed seed adoption separately requires its confined admission port.
Real provider/app-role, schema/body/ACL/caller and physical outcome controls are
implemented. The directory contract appears below; closure retains its named later
owner. Production first-admin, Role-template initialization
and recovery are the operator acts of
[ADR-0102](../../decisions/0102-production-tenant-onboarding.md)
([runbook](../../runbooks/tenant-onboarding.md)).

### Retained provider-event storage

[ADR-0097](../../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md)
selects a private machine intake and tenant Audit mirror. The
[canonical storage contract](../../standards/05-database.md#provider-event-intake-storage)
owns minimized global receipts/problems/progress, frozen tenant targets, three
confined functions and the fifth database login. Targets are framework delivery
metadata, not a Membership mutation or human action. Source event time does not
establish a tenant login; recipient tenants are selected at durable acceptance.
The API's bounded `ProviderEventMirrorService` drives the fixed
`IIdentityEventProvider` port, scanner and target publisher. Shutdown requests
cancellation and waits for the active read, publisher scope and cleanup to finish
even if the host's grace period expires. The required Audit consumer uses the
ordinary inbox and central typed-evidence writer. The
[provider specification](providers.md#retained-user-event-reader) owns adapter and
deployment configuration; the phase Status owns final qualification.

A delivery of the tenant mirror refuses a person whose User is no longer Active, as
intake does
([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) §§ 7
and 9): the fact reader asks the confined definer
`fn_identity_provider_event_subject_status` for the affected person's status under that
person's User fence held shared, so the read orders against a closure's Begin and
Finalize, and the Audit subscriber then withholds its observation. The delivery
completes as a recorded no-op with its inbox row and no audit row, and a replayed
delivery runs the same rule.

The identity-provider ports are four: `IIdentityEventProvider` (read-only history),
`IFederationProvider` with `IFederationEgressFetcher` and `IFederationOperator`
(tenant federation), and `IIdentityProviderAccountRemoval`
([ADR-0107 § 7](../../decisions/0107-data-request-fulfillment-and-account-closure.md)),
whose one deleting method deletes one account for the closure's Finalize alone, beside
a local preflight (`CanRemove`) the closure's Begin asks before the person leaves
Active. Each has a fail-closed default (the account-removal one is
`RefusingIdentityProviderAccountRemoval`, whose preflight answers no) and a confined
Keycloak adapter selected at the composition root only when its own client secret is
configured; the [provider specification](providers.md#account-removal-adapter) owns the
account-removal adapter.

### Aggregate and storage contract

User's authority is [ADR-0072](../../decisions/0072-application-owned-identity-bootstrap.md);
the [canonical accepted database annex](../../standards/05-database.md#proposed-p03-1-identity-storage-annex)
owns its exact global SQL, grants and guards.

| Table | Class / owner | Keys, scope and lifecycle |
|---|---|---|
| `memberships` | Tenant-owned, org-scoped; Membership root | UUIDv7 `MembershipId`; referenceable `(tenant_id,id)`; current unique `(tenant_id,user_id,organization_id) NULLS NOT DISTINCT WHERE deleted_at IS NULL` |
| `membership_profiles` | Tenant-owned, org-scoped; contained Membership child | PK `(tenant_id,membership_id)`; one profile created with Membership; exact parent organization mirror/lifecycle |
| `membership_role_assignments` | Tenant-owned, org-scoped; contained Membership child | PK `(tenant_id,membership_id,role_id)`; exact Membership organization mirror; Role capability compatibility guard |
| `roles` | Tenant-owned, tenant-wide; Role root | UUIDv7 `RoleId`; referenceable `(tenant_id,id)`; current unique `(tenant_id,permission_scope,built_in_key) WHERE deleted_at IS NULL`; no `organization_id` |
| `role_permission_grants` | Tenant-owned, tenant-wide; contained Role child | PK `(tenant_id,role_id,permission_scope,permission_key)`; exact Role capability-scope mirror; no `organization_id` |
| `federation_connections` | Tenant-owned, tenant-wide; FederationConnection root ([ADR-0099](../../decisions/0099-confined-tenant-federation.md)) | UUIDv7 `FederationConnectionId`; referenceable `(tenant_id,id)`; one live per tenant `(tenant_id) WHERE deleted_at IS NULL`; terminal `Deleted` tombstone; no `organization_id` |

Use each [Standard 05 table class](../../standards/05-database.md#table-classes),
its EF filter and ENABLE/FORCE RLS. Org-scoped tables receive canonical
restrictive write guards and immutable organization triggers. Parent references
use `(tenant_id,parent_id)` with ON DELETE RESTRICT; index every FK. Independent
INSERT/UPDATE mirror triggers compare nullable organizations with
`IS DISTINCT FROM`. Never rely on a nullable organization column in a FK to
check tenant integrity under MATCH SIMPLE.

Assignments reference Membership and Role through two tenant-composite FKs.
Membership's `user_id` references same-module `users.id` with ON DELETE RESTRICT
and its own supporting UserId index. The permanent User tombstone retains the
key; audit actor columns still have no User FK. The BEFORE admission guard maps
unknown and nonadmitting targets to the same refusal before FK diagnostics can
be exposed, and its fixed diagnostic translation discloses no constraint values.
Their trigger checks the exact Membership organization mirror, then requires
Tenant capability iff that organization is NULL and Organization capability iff
it is non-NULL. Role has no organization to match. Grant children reference Role
through its tenant-composite FK and mirror capability scope. Tenant, User/parent
references, Role built-in key and capability scope are immutable.
Role built-in/scope CHECKs admit only the finite manifest pairs; no free-form Role
key or Platform variant enters these tables. Soft-deleted Roles/Revoked or
Suspended Memberships do not contribute live grants. Tenant natural-key indexes
remain partial while referenceable primary-key-containing indexes remain full.

`learnstack_app` receives SELECT/INSERT/UPDATE on Membership/Role/Profile and
SELECT/INSERT/DELETE on assignment/grant children, subject to all guards. Root
revocation is soft; no app root/Profile DELETE exists. Child changes go through
the owning root and tracked audit capture. No PUBLIC/Platform/dispatcher Identity
privileges or new login are introduced. Global grants/functions follow ADR-0072.
Each migration declares exact grants: a privilege never identifies a code path.

Permission definitions remain compiled code, without a new global Permission
table. Persisted grants select `(scope,key)` from the registry; unknown/inactive
entries never authorize. [Standard 19's accepted foundation contract](../../standards/19-permissions.md#proposed-identity-foundation-contract)
owns the exact registry, version-1 grants and generated kernel artifact.

### Invitation contract

[ADR-0093](../../decisions/0093-verified-invitation-acceptance-and-handoff.md)
owns the decision. The following defines the P03-4 boundary. The
[phase Status block](../../roadmap/phase-03-identity-admin.md) owns delivery.

| Subject | Contract |
|---|---|
| Invitation root | Tenant-owned, org-scoped typed `InvitationId`; immutable normalized recipient email, inviter `UserId`, nullable OrganizationId, one compatible RoleId and offered Role version; no invitee UserId selector |
| Pending uniqueness | One Pending offer per tenant/org/normalized email, null-safe, including an expired Pending offer awaiting explicit reissue |
| Lifecycle | Pending → Accepted or Revoked. Creation, reissue, revocation (including erasure), email finalization, expiry display and acceptance use PostgreSQL `clock_timestamp()`. Prepare and acceptance recheck expiry after waits. Accepted/Revoked are terminal. |
| Accepted disposition | Immutable accepted actor, original MembershipId and `created`/`already_member`; retained consumed verifier permits only own-result recovery |
| Generation | Create stages generation 1; explicit reissue advances generation, token and job, using the current TTL; old codes are invalid immediately |
| Email and verifier | Email is personal data; current/consumed domain-separated SHA-256 token verifiers are sensitive credential material; all raw values are excluded from audit/diagnostic sinks |

The email and confirmation screen use the same single-line tenant label.
They retain U+200C and U+200D for scripts and joined emoji, and replace
controls, line separators and other formatting marks with word breaks.
If a stored nonblank name contains only such marks or join controls, the
recipient sees the complete approved entry host. Creation and reissue
check both the tenant and any branch label before staging. If either
needs a fallback and the host exceeds the 200-character label budget,
the command returns a business rule error. Inspection rechecks both
labels and withholds an offer whose labels cannot be displayed.

`CreateInvitationCommand` automatically uses `IInvitationEmailStager` to enroll
its encrypted envelope and identifier-only typed external job on the Invitation's
ordinary unit of work. Invitation, envelope, job and MUST audit commit together.
Reissue creates a new generation, envelope and job. It retains the original
inviter and Role version. Prepare uses database time after observing that
inviter. If the inviter is Closing or Closed, reissue cannot restore delivery.
After repeated failures Studio advises an authorized administrator to review
the scope and role, revoke the offer and create a new one if still needed.
This advice discloses no account state. A lost response is resolved through the ordinary bounded receipt,
without a recoverable link in replay storage. No prepare/handoff or raw-link-read
API is part of this contract. The private SQL-only delivery tables are common
Infrastructure custody, not Identity aggregates or a new notification module.

Administrative create/reissue use existing live Membership-admin admission,
exact resource scope and current whole-Role delegation. Revocation is withdrawal:
current exact-scope membership-admin, Pending target and strong root version are
required; a changed/deleted Role or uncovered offered grant does not prevent
withdrawal. No Role assignment or reissue authority follows. All admin readers,
mutations and original receipts additionally compare tenant and exact nullable
organization; an Organization context must not disclose a tenant-wide offer
merely because the base EF/RLS filters admit that row. Invitable-Role
summaries disclose only delegable ID/key/scope/version, without a general
Role/registry reader. Own inspection and own accepted-result reading are Off;
other-person offer lists/detail, invitable Roles and protected receipt reads are
MUST sensitive reads. Mutations remain MUST. [The matrix](audit.md#invitation-bindings)
owns each consumer binding; the phase Status owns source-bound qualification.

`ICurrentInvitationRecipientReader` performs a new configured-issuer UserInfo
observation for each Pending inspection/acceptance: exact `sub`, one valid email,
Boolean verified=true, 16 KiB/five-second bound and no business locks during I/O.
Email is matched under ADR-0093's explicit bounded mailbox policy; it does not
identify or merge Users. A provider edit can race database commit. Keycloak owns
registration and verification through the fixed same-subject `VERIFY_EMAIL`
continuation; actual provider verification is required. No global email mirror
is added to User.

The confined `fn_identity_invitation_entry` accepts the application-derived
32-byte verifier digest, independent host tenant and verified authority/subject
key. It returns only exact offer/actor facts and the stored inviter's global
admission Boolean; it does not prove delegation or expose arbitrary User state.
Its disposed read owner precedes `InvitationEntryScope`, the eleventh logical
tenant setter, whose single-use witness admits only exact inspection/acceptance/
own-result consumers. This ordinary owner is operation-bound ReadOnly or
ReadWrite according to the admitted consumer, not a general scope hatch. New User
bootstrap commits and disposes first. Neither owner joins or retargets the other.
The [database contract](../../standards/05-database.md) owns the exact closed
function/setter/source ledger; [Security](../../standards/11-security.md) owns
host/source and native authority.

`AcceptInvitationCommandHandler` is the sole added two-root exception alongside
provisioning: one Invitation and at most one Membership with contained Profile
and assignment, one ordinary transaction, central plural MUST intents. It writes
no Role, User or Tenancy root. The complete sorted invitee/stored-inviter User
plan precedes the Tenant fence. Preserve the canonical strongest mode derived
from actual effects: shared for nonadmin effects, exclusive for actual Tenant
Admin eligibility/assignment effects, without upgrades or caller exemptions.
Fresh reads after waits recheck actor, generation, database expiry, lifecycle,
pinned Role and the stored inviter's complete current delegation. Standard 05
alone owns lock ordering and retained-reader details.

| Exact target Membership | Outcome |
|---|---|
| None | Create one Active Membership with Profile and the offered assignment |
| Active | Consume as `already_member`; retain that exact Membership and all Roles/profile |
| Suspended | Conflict without consumption/reactivation |
| Only Revoked history | Create a fresh successor ID and children; never resurrect history |

The Invitation's accepted disposition is centrally captured. The unchanged
Membership outcome emits its separately declared subject-only security event,
without fabricated before/after or arbitrary handler metadata. A required audit
failure rolls back both roots, envelope/job staging and their state changes.

The dispatcher routes an already Accepted offer to `GetOwnInvitationResultQuery`
before declaring mutation intents. That Off read requires the same fresh Active
actor, consumed verifier and original current Active Membership. It precedes
Pending-only expiry/version/Role/inviter checks and does not require current
email. A Pending mutation that discovers a raced acceptance returns 409 with
truthful failed-attempt evidence; it cannot report a duplicate successful grant.
Unknown COMMIT stays indeterminate until authoritative result recovery.

Native capture and provider sending follow the
[architecture journey](../../architecture/13-identity-and-auth.md#invitations).
Revoke/reissue/accept invalidates old codes. Prepare refuses an obsolete
generation before its plan commits; already-prepared mail may still arrive.
Business withdrawal adds no ordinary provider-table cancellation writer.
`250` is accepted submission, not inbox delivery. Queued, submission accepted,
failed, uncertain, expired and revoked remain distinct product states.

### Invitation storage foundation

The Invitation aggregate and its Identity migration map `invitations` with the
canonical tenant/org filters, FORCE RLS, same-module reference keys, explicit
credential redaction and guarded finite transitions. Email is normalized through
`InvitationMailbox`; invitation authoring and recipient matching reuse that
parser. SMTP receives the validated staged address and independently enforces
transport/header safety. The local
dot-atom is 1–64 ASCII bytes, the full mailbox at most 254, and each ASCII DNS
label at most 63. No provider identity is selected by email.

The exact preliminary SQL function returns bounded offer/actor facts without
email or grants. Its operation-bound HTTP/pipeline activation belongs with the
three actual recipient operations; schema availability grants no public entry.
The [phase Status](../../roadmap/phase-03-identity-admin.md) owns implementation
and qualification.

### Lifecycle, profile and admission

The database requires Active/Suspended Memberships to have NULL deletion fields
and Revoked to carry both deletion timestamp/actor. Its INSERT/UPDATE lifecycle
guard rejects direct resurrection, inconsistent status/deletion markers and
transitions outside the diagram. Active/Suspended share current uniqueness;
Revoked is terminal. Rejoin creates a new ID and fresh assignments after retiring
the predecessor. Profile has no independent delete/status lifecycle; historical
child facts cannot restore a revoked Membership's authority. The one write a Revoked
Membership admits is the erasure's clearing of its profile
([Tenant erasure](#tenant-erasure-p03-10-step-2)).

Profile carries optional contextual `DisplayName` (128 characters) and
`PreferredLocale` (35-character well-formed locale tag), both marked sensitive.
No unused contact field is collected. Missing values use explicit safe UI fallback, without copying
global fields on reads. NULL-org profiles contain no branch-private notes;
organization profiles are independent. Self/admin changes allow those fields
only, never canonical email/verification, global identity, Role bindings,
arbitrary settings or consent evidence in the existing profile. The implemented Membership contracts
below carry these exact fields; P03-5/G9 owns dynamic fields/revisions. No dormant
custom-fields column lands in the foundation.

Creation, Suspended→Active and **all** assignment additions recheck the target
User fence, including additions of currently empty/inactive templates.
[Standard 05's accepted lock contract](../../standards/05-database.md#proposed-lock-snapshot-and-adoption-conditions)
alone owns the algorithm, ordering, fresh reads, deadlines and database guards.
Profile/nonadmin/organization mutations use its shared tenant invariant mode;
first-admin and tenant-admin eligibility/assignment/kernel transitions use its
exclusive mode. Actual affected rows bind the mode before acquisition; no
shared-to-exclusive upgrade or caller-declared nonadmin exemption is admitted.
Only the admission operations above, including invitation acceptance, automatically require the User fence;
profile-only changes and assignment removals retain their existing tenant-lock
requirements. Standard 05 also owns backend-heldness limits, fixed internal plan
fault versus target refusal, and the identical outward refusal. No algorithm or
new User reader is defined here.

Every Membership mutation, in either lock mode, leaves an Active, globally
eligible, tenant-wide Tenant Admin with both kernel pairs. The first mutation
therefore establishes that administrator. Role roots may exist first; completed
foundation is actual eligible administration plus semantically valid required
templates, without a
bootstrap Boolean, receipt or table. Trial, Active and Suspended retain their
admin. No Archived/termination exemption exists until separately admitted by
G13/G16. Final-admin removal/suspension/revocation or kernel stripping refuses.
A global closure's Begin refuses `blocked_last_administrator` for the only eligible
tenant-wide administrator of a tenant that allows ordinary work; a tenant that does not
is the named exception of
[ADR-0107 § 7](../../decisions/0107-data-request-fulfillment-and-account-closure.md)
and is not judged.

P03-1 supplies the bounded Tenancy Application.Contracts port
`IIdentityScopeLifecycleReader.ReadAsync(TenantId, OrganizationId?, CancellationToken)`;
a closure's Begin reads the same facts for every participant group at once with
`ReadOnPlatformScopeAsync`, on the platform scope's handle and in one statement over
Tenancy's own tables. Its immutable `IdentityScopeLifecycle` result has four Booleans:
`TenantExistsAndNotDeleted`, `TenantAllowsOrdinaryWork`,
`OrganizationBelongsToTenant` and `OrganizationAllowsOrdinaryWork`. Organization
facts are false when no organization is requested; it returns no row or list.
Trial/Active admit ordinary work; Suspended retains an
admin without ordinary-work eligibility. Organization work requires Active and
nondeleted, not just belonging. Missing targets return closed false facts.

The target must match an already trusted, announced owner scope. The Tenancy
implementation reads its own tables in one fresh READ COMMITTED statement on
that app-role transaction; no cached lifecycle result, additional setter,
cross-module SQL join or Organization FK is admitted. P03-1 Step 4 supplies the
port/implementation and seed controls; live admission executes it at the declared
per-act snapshot. Implemented Membership transitions and Organization lifecycle
commands enforce last-admin/default-organization invariants under fresh ordered
locks and are exposed through protected HTTP routes. The
[Phase 03 Status block](../../roadmap/phase-03-identity-admin.md) owns qualification;
the foundation port alone does not establish those concurrency proofs.

### First-admin and seed sequence

P03-1 admits only the fixed development-seed capability.
`ISeedIdentityFoundationAdmission` is `DenyAllSeedIdentityFoundationAdmission`
in API composition. The external seed/demo owner supplies bounded canonical
manifest facts and actual provider-adoption witnesses to the confined Seeder
implementation. Email, a realm role or SystemActor alone supplies no admission.
The seed capability has no HTTP entry, operator population or general bootstrap
bypass.

Production first-admin, Role-template initialization and recovery are the operator
acts of [ADR-0102](../../decisions/0102-production-tenant-onboarding.md) (P03-9 Step
2): `OperatorInitializeRoleCommand`, `OperatorCreateFirstAdminCommand` and
`OperatorRecoverAdminCommand`. They are admitted per act by the platform operator
gate, run under the `PlatformOperator` authorization source on the application role
and the ordered locks of ADR-0074, and name the person by provider subject through
the confined resolver definer. They cannot inherit the seed capability: neither source
is sufficient for the other's request. Tenancy's ProvisionTenant remains the ADR-0042
Tenant/default Organization pair; the operator's provisioning is the same handler
class, and no cross-module transaction or further exception is admitted.

1. The external seed owner completes Tenancy acts and ADR-0072 trusted binding
   adoption, preserving all four actor/provider IDs, credentials and MFA.
2. `InitializeSeedRole` writes one Role and grants per transaction from version 1.
   Eight templates per tenant include three Organization-capability variants;
   there are no per-organization Role rows or organization-initialization step.
3. `CreateFirstSeedAdminMembership` atomically writes the declared admin,
   contained Profile/Assignment and central MUST audit, referencing an existing
   Tenant Admin template. Its complete root/child plan precedes mutation;
   User/tenant/last-admin guards apply.
4. `CreateSeedMembership` writes each learner and contained state separately.
   `SetSeedMembershipProfile` changes bounded fields through Membership. No
   command writes another root merely because its transaction is available.
5. Fresh acts use deterministic version-1 declarations and exact postconditions.
   Warm completion verifies named immutable roots and a valid installed graph;
   matching completion performs no writes. Valid suspension, historical revocation,
   profile/assignment changes and adopted grants are preserved without reset,
   reactivation or successor creation. Only a recognized pristine incomplete
   prefix can resume; a missing contained grant or assignment is not evidence
   that it was never installed. Recheck each possible write's current evidence
   under its fence/version. Edited partial, ID-conflicting or invalid/foreign
   state refuses before remaining writes, preserving earlier commits.

The expected fingerprint is not a new receipt table. Existing Role/Membership
facts and canonical pristine-prefix evidence establish completion/resume; keep
historical manifests for earlier completed acts. Registry additions do not change
grants. Legitimate later adoption or removal of nonkernel profile writing is
preserved, without turning seed into an upgrade reconciler. The exact evidence,
per-write recheck and held-seed/admin race controls belong to
[Standard 05](../../standards/05-database.md#p03-3-storage-and-replay-contract).
Tenancy's separate [seed-origin adoption](../tenancy/README.md#warm-seed-and-administration-origins)
does not grant Role authority or repair Identity children.

The four Identity seed writers use Standard 05's
[closed temporary prerequisite operation](../../standards/05-database.md#fixed-seed-prerequisite-read-authority)
only after their complete ordered plan and target preparation. A separate
Identity projection checks the fixed declaration's retained history across the
target Tenant's branches using metadata only; ordinary seed readers keep their
current-organization predicates. Tenancy prerequisites run narrow first, and
the common owner restores narrow scope before returning any usable result. The
Identity metadata reader does not depend on the Tenancy guard; a closed
composition service joins owning contracts without a runtime dependency cycle
or module request types in the common coordinator. It returns no profile values,
raw editor evidence or Membership directory. Standard 05 owns source binding,
state/write barriers, cleanup and the admitted-writer threat boundary.

Origin adoption has a distinct [completion witness and reader](../../standards/05-database.md#fixed-seed-completion-read-authority),
without joining the eight pristine consumers. Identity's closed owning contract
checks declared Role/Membership identities, immutable scope/User associations,
retained lifecycle/stamps, required children and a valid current finite grant/
assignment graph on the prepared adoption owner. The temporary hatch reveals
branch facts only inside this operation and clears before admission returns.
Required contained profiles exist and their owning Membership aggregate version
is positive; version zero refuses. This is current retained disposition, not
proof that the original profile initializer ran. Lawful empty/edited profiles,
nonkernel grant removals and retained terminal nonadmin Memberships are preserved.
A revoked former admin requires a qualifying local replacement; the current
predicate still requires an Active undeleted NULL-org Membership assigned a live
Tenant-scoped Tenant Admin Role with both kernel pairs. It neither reads global
User/provider state nor freshly attests the original writers' globally eligible
administrator invariant. Those writers retain their existing invariant and
guards. Completion adds no login, assignment, reactivation or repair authority,
and returns no profile values or raw relationship/editor evidence. Standard 05
owns the exact local predicate, marker-2 historical repeat and confinement rules.

Identity also supplies the separate closed ordinary-scope prerequisite for the
[twelve content seed writers](../../standards/05-database.md#every-tenant-bound-seed-write):
absence of **all retained Tenant-wide Role history**, including tombstones and
undeclared IDs. Role DELETE is denied, so any retained Role proves the later v1
Identity stage began even when branch Membership facts are invisible. This
contract neither borrows the temporary hatch nor exposes a Role directory.

| Existing actor | Membership scope | Assignment |
|---|---|---|
| English admin (`a001` suffix) | English / NULL organization | Tenant Admin, Tenant capability |
| English learner (`a002`) | English / NULL organization | Learner, Tenant capability |
| Yoga admin (`b001`) | Yoga / NULL organization | Tenant Admin, Tenant capability |
| Yoga learner (`b002`) | Yoga / default studio | Learner, Organization capability |

[SeedData](../../../backend/src/LearnStack.Tools.Seeder/SeedData.cs) owns the full
legacy actor/tenant/organization IDs. Exact assignment declarations extend that
manifest; suffixes above identify existing actors, not newly allocated IDs.
The four authentication personas remain fixed. Additional cross-tenant/two-branch
and same-tenant-second-person proof populations are fixture-local, outside
`IdentityUsers` and its exact four-user realm manifest. Email never merges them.

Yoga admin `b001` keeps its existing provider claim for default studio `b1`.
Its seed Membership declaration independently selects NULL organization, and
the seed transaction derives NULL SQL organization scope from that trusted
target; the authentication manifest does not choose the Membership write scope.
A branch session may consume eligible Tenant grants for branch operations and
explicitly declared tenant-wide reads. Tenant-wide Membership/Profile/template
writes require an explicitly selected orgless context through P03-3's validated
native admission transition. Neither the existing branch claim nor `app.scope` promotes
writes; no extra branch-admin Membership or provider-claim rewrite is required.

### Accepted live authorization and directory contract

**Live policy, central evidence and the administrative directory are implemented.**
The policy/evaluator consumes the confined reader/source through the shared
decision port; common Application gains no Identity module dependency. The
directory uses the real EF read adapter and common MUST write path. API and
application checks each read fresh committed authority before dispatch.
`CommittedIdentityAuthorizationReader` coordinates the module statements from
Application; its Infrastructure session factory retains the exact Identity SQL
and physical child owner. The reader consumes an
exact verified actor/tenant/optional-organization candidate in an isolated child
owner. It returns bounded current Membership/Role/grant facts and consumes
Tenancy's lifecycle contract, without a profile/global directory, synthetic
TenantContext or parent transaction reuse. The grant and lifecycle statements
have separate committed snapshots; revocation committed before the grant query
affects that admission, while already-admitted work can finish. Binding remains
the earlier global User eligibility check.

HTTP and direct application dispatch independently classify and authorize each
protected act. Explicit public, AccountSite, protected and finite seed/system
policies default deny unknown/missing declarations. Resolver membership confirms
scope but does not authorize a later protected act. Public requests remain free
of identity/grant lookups; AccountSite keeps its separate real HostScope ceiling
and Off/physical ReadOnly mode while gaining live membership/lifecycle admission.

The implemented administrative directory uses existing Tenant
`identity.membership.admin`, without requiring the new v2 grant delta. It admits
HostAndClaim, confirmed ClaimAndMembership or independently verified
HostAndNativeSessionScope, never HostOnly. Native evidence retains the real-host
ceiling. Its declared
tenant-wide read can use an eligible NULL-org Tenant Admin Membership from a
branch session. It returns current undeleted Active/Suspended Memberships and
only MembershipId, UserId, OrganizationId, status, contextual DisplayName and
PreferredLocale. Provider subject, email, global profile and grant graph are
excluded. The [API contract](../../standards/04-api-design.md) owns exact route,
DTO/cursor/no-store rules. The native BFF's closed operation union selects the
generated directory operation using its held credential and admitted context;
it exposes no arbitrary method, path, headers or browser scope selector.

Its MUST `identity.membership.list` row commits on the ordinary ReadWrite owner
before disclosure; it is not a physical ReadOnly-catalogue query. The implemented
`ChangeRoleGrantsCommand` and `AdoptRoleGrantManifestCommand` each mutate one Role
with contained grants, expected version, current post-lock authority and same-
transaction MUST audit. [Permissions](permissions.md) owns their exact bindings
and delegation ceiling; unknown manifest, self-escalation or kernel removal
refuses. The accepted warm contract preserves valid differing adopted state.
Protected HTTP grant-editing/adoption routes and their native forms are
implemented. They retain current authorization, expected-version and protected
idempotent-receipt checks; the
[Phase 03 Status block](../../roadmap/phase-03-identity-admin.md) owns qualification.

[Standard 05](../../standards/05-database.md#authorization-and-evidence-source-ledger)
owns the dedicated four/two authorization/evidence lanes, tracked job ownership,
retained cleanup and required direct/PgBouncer progress proofs. Its
[read authority contract](../../standards/05-database.md#operation-bound-read-authority)
owns invocation/transaction lifetime and EF/RLS agreement. [Standard 18](../../standards/18-audit-coverage.md#trusted-authorization-evidence)
owns denial occurrences, immutable provenance and all pre-success barriers.
No pool, crash, permission or disclosure proof is claimed by acceptance alone.

### Bounded entry and administration contract

**Accepted under ADR-0078/0079.** The
[phase Status block](../../roadmap/phase-03-identity-admin.md) records current
delivery, qualification and review state for the implemented entry,
administration and native presentation mechanisms.
Keycloak authenticates the provider subject. Native scope evidence remains a
separate immutable source; it never rewrites provider claims. The API binds the
User, validates actual host and live Membership/lifecycle, then applies each
ordinary operation's current capability and target rules. Global-self lookup,
deliberate opt-in bootstrap and own-context discovery have only their three exact
early-branch descriptors; no ordinary request allocates a User. Creating identity
provides neither Membership nor a tenant session. Discovery exposes only the
verified person's own eligible context choices, not another person's data.

Six application requests read existing Memberships and edit their contained
profile, assignments or lifecycle. `GetMembershipDetailQuery` returns the target's
MembershipId, UserId, OrganizationId, status, DisplayName, PreferredLocale, RoleIds
and version. Its ordinary ReadWrite owner commits MUST sensitive-read audit before
disclosure. Only the matched Tenant membership-admin clause may widen detail
reads; the Organization clause remains in the exact current branch.
`GetOwnMembershipProfileQuery` is Off and module-declared physically ReadOnly.
It selects the actor's exact Active current Membership, without a target selector
or NULL-org fallback, and returns only DisplayName, PreferredLocale and version.

`SetMembershipProfileCommand` requires applicable membership-admin and
profile-write; `SetOwnMembershipProfileCommand` requires applicable profile-write
and the exact actor-owned current Membership. Both replace only nullable
DisplayName and an enabled PreferredLocale on an Active target.
`ChangeMembershipStatusCommand` suspends, reactivates or revokes;
`ReplaceMembershipRoleAssignmentsCommand` replaces at most eight distinct,
same-tenant, capability-compatible Roles on an Active or Suspended target.
Empty assignments remain subject to the database's total-admin invariant.
Unchanged assignments retain their child instances; no-op mutations do not
advance the Membership version. Suspension and prepared assignments confer no
live authority; Revoked remains terminal. There is no guessed-UserId create/rejoin
path; P03-4 owns invitations/successors.

All four writers retain exact context scope and expected Membership version.
They recheck current authority, lifecycle, target graph and complete lock plan
after waiting. Assignment additions check each Role's whole current grant set
against the actor's live ceiling under retained Role-root locks; profile-only
changes need no Role lock. Actual User/administrator effects select the canonical
fences, with no shared-to-exclusive upgrade. The owning transaction validates
the graph/last-admin invariant and commits MUST audit with the change. Module
mutation results retain the exact MembershipId and version for later transport.

The closed HTTP/OpenAPI surface uses these application consumers and the
current-branch directory, Role list/detail/registry, own-context and capability
reads. The SDK supplies injected, bounded operation wrappers; native/browser
activation and qualification remain governed by the
[phase Status block](../../roadmap/phase-03-identity-admin.md). Receipt disclosure
uses the six closed Identity/Tenancy application reads described below.

Own-current-Tenant context navigation uses Tenancy's named
`IOwnTenantNavigationReader` contract on the existing ordinary ReadOnly owner.
Its separate `IOwnTenantNavigationCoverage` provider reads fresh own Membership
facts before and after label selection, bound to the exact active own-context
invocation. A tenant-wide own Membership permits active branch choices; otherwise
only the current branch participates. This adds no general organization reader,
tenant-wide scope hatch, setter or owner function. Cursors bind the actor, Tenant,
organization and coverage mode. Own-capability preview projects nine finite flags
without running denied operations or caching authorization.
The [API wire boundary](../../standards/04-api-design.md#accepted-p03-3-self-entry-and-administration)
owns byte-bounded page selection before continuation; ordinary short records keep
the requested count and large escaped labels retain complete subsequent pages.

The existing Role grant/adoption writers use the eight finite templates.
[Standard 19](../../standards/19-permissions.md#bounded-administration-and-version-2-adoption)
owns the five-plus-three registry, explicit v2 exception, monotonic marker and
unchanged kernel. [Standard 05](../../standards/05-database.md#p03-3-storage-and-replay-contract)
owns exact Role/Membership lock plans, adoption guards, warm witnesses and durable
protected receipt metadata. Member-detail Tenant read alternatives may mint the
existing read witness; exact-branch alternatives stay scoped, and writes never
inherit that hatch. Receipt reads reauthorize the stored original target and
commit a fresh MUST read event before retained bytes can be returned. Membership,
profile, own-profile and Role reads use exact original IDs, including retained
terminal targets; own-profile disclosure also requires the original current actor
and scope. They neither rerun the mutation nor substitute a successor Membership.
The Tenancy receipt reads cover the original Organization or Tenant default
resource with their current disclosure capability. Ordinary readers keep their
current-only filters; receipt reads add no general history or directory surface.

[Permissions](permissions.md#bounded-administration-contract) owns capability and
advisory-preview bindings; [audit](audit.md#bounded-entry-and-administration-classifications)
owns actual and planned classifications. Exact HTTP/native routes and DTOs derive
from the joint decision package. UI hints are not grants; actual API/application/target
checks remain authoritative. Acceptance closes no runtime, race, provider,
browser or accessibility proof by itself.

### Revision-pinned custom fields (accepted contract)

[ADR-0095](../../decisions/0095-revision-pinned-membership-custom-fields.md)
places custom slots in MembershipProfile, never global User. Each slot retains
concept, exact definition ID/version, value and original consent evidence ID.
Identity's response contract projects immutable metadata into its own read model;
it does not reference another module's contract assembly. Definitions and current
consent are resolved in bounded owning-contract batches;
no cross-module join, navigation or FK is introduced. A shared Tenant fence and
Membership lock protect final admission through commit. Historical values keep their
classification; withdrawal withholds sensitive values from ordinary DTOs without
erasing them. `None` does not automatically exclude subject-linked values from
P03-10 fulfillment. The phase Status owns implementation and qualification.

### Tenant federation storage (P03-8 Step 1)

[ADR-0099](../../decisions/0099-confined-tenant-federation.md) and its Amendment 1
define `FederationConnection`, one per tenant. Its lifecycle is `Draft`,
`TestOpen` (10-minute test window), `TestPassed` (10 minutes to Activate), `Active`,
`Disabled` and the terminal `Deleted` tombstone, which keeps the row and its alias
reserved instead of removing it. The alias is `lsf-` plus the identifier's 32
lowercase hex characters, derived once. The display name is 1–80 normalized code
points with no control, format, bidirectional or blank-rendering character and no
leading combining mark. The issuer or SAML entity identifier is fixed from the first
configuration; a change is a domain and storage refusal and needs a new connection.
An OIDC issuer carries no userinfo, query or fragment. At most one provider write is pending; an
uncertain one is resumable after a 90-second quiet window. A drifted readback returns
every live state, `Disabled` included, to `Draft`. Expected refusals are
`Result` failures. The row stores no secret, token, assertion or certificate.
[Standard 05](../../standards/05-database.md#federation-connection-storage) owns the
exact columns, CHECKs, grants and guard; the application operations, provider adapter
and Studio page belong to Steps 2–4 and the
[phase Status](../../roadmap/phase-03-identity-admin.md) owns their state.

`FederationConnection` lifecycle (Delete is available from every live state):

```mermaid
stateDiagram-v2
    [*] --> Draft: first Configure applied
    Draft --> TestOpen: test start applied
    TestOpen --> TestPassed: passed result recorded
    TestOpen --> Draft: failed result, expiry or drift
    TestPassed --> Active: Activate
    TestPassed --> Draft: expiry or drift
    Active --> Disabled: Disable, or an entitlement lapse at readback
    Active --> Draft: drift
    Disabled --> Draft: Enable (a new test is required) or drift
    Draft --> Deleted: Delete
    TestOpen --> Deleted: Delete
    TestPassed --> Deleted: Delete
    Active --> Deleted: Delete
    Disabled --> Deleted: Delete
    Deleted --> [*]
```

- A first configuration ends in `Draft`; only `Draft` starts a test.
- `TestOpen` and `TestPassed` last 10 minutes and return to `Draft` when they expire.
- The provider broker is enabled in `TestOpen`, `TestPassed` and `Active` only. `Active`
  alone advertises the option and admits brokered sessions; `TestOpen` admits only the
  test callback.
- A drifted readback returns every live state, `Disabled` included, to `Draft`.
- `Deleted` is the terminal tombstone; its alias stays reserved.

### Tenant federation operations (P03-8 Step 2)

`FederationOperationRunner` is the one Identity application service around provider
I/O ([ADR-0099 § Intent-first operations](../../decisions/0099-confined-tenant-federation.md#intent-first-operations)).
It is not a MediatR handler: it sends a Begin (one request type per operation), calls
`IFederationProvider` and the guarded `IFederationEgressFetcher` with no database
transaction open, then sends the shared `CompleteFederationOperationCommand` on a
token detached from the request. Each request is its own transaction and saves each
domain step before the next, because the storage guard admits one row version per
UPDATE. Budgets are 3 s egress, 1 s per database step, 2.5 s for all provider calls and
1.5 s for Complete; an overrun is `uncertain` and stays pending for Resume after the
90-second quiet window. Configure completes on Resume only when the nonsecret readback
equals the stored desired digest; an interrupted rotation asks for a resubmit. A
Configure of an existing OIDC connection without a fresh client secret is admitted only
when its configuration digest equals the stored one and the last readback confirmed
that the provider holds it; otherwise the Begin refuses `validation_failed` before any
provider call, so the stored secret never reaches a changed token endpoint
([ADR-0099 Amendment 3](../../decisions/0099-confined-tenant-federation.md#amendment-3--a-changed-oidc-configuration-needs-a-fresh-secret-2026-11-14)).
Every readback compares a digest computed by `FederationDigest`; any mapper,
nonconforming profile key or other state is drift and returns the connection to Draft.
Activate and the test result read the provider before their state transaction, and
their state transitions make no provider write. Activate or the test result on an
expired window, a failed test result, and a detail load that finds an expired window,
new drift or an enabled broker the state does not admit begin a corrective disabling
write, which the runner applies and completes before returning. That write keeps the
configuration the provider holds and changes only the enabled flag
([ADR-0099 Amendment 4](../../decisions/0099-confined-tenant-federation.md#amendment-4--corrective-disable-writes-and-gated-rotate-and-activate-2026-11-14)).
The detail response compares the latest definitive provider read with the
tenant's saved configuration, display name and expected enabled state.
When a load records new drift, the owner sees `Drift` even if that load also
corrects it. The next load reports `Matches` if the provider agrees. Disabling
a broker that still holds a different configuration leaves `Drift` visible
until the configurations agree. A refused correction preserves the last
observed mismatch. An unknown outcome or a superseding version reports
`Unavailable`. This comparison uses the existing readbacks within the
operation budget.
Every read selects the live connection through `FederationConnectionReads.Live`, so a
`Deleted` tombstone is never returned. Configure, Rotate secret, test start and
Activate require the protocol's entitlement (`identity.sso.oidc` or
`identity.sso.saml`) through `IFeatureFlags`.

Both ports keep fail-closed Identity defaults that report every call unavailable; the
composition root replaces them with the Step 3 adapter and fetcher only when the
federation admin client is configured (below). Without it, Configure refuses
`dependency_unavailable` and nothing reaches a provider. The
anonymous `GetPublicSignInQuery` exposes the host tenant's Active, entitled alias and
display name, from LearnStack's database only. The HTTP census is in
[Standard 04](../../standards/04-api-design.md#tenant-federation-operations); the
audit matrix in [audit.md](audit.md#tenant-federation).

### Tenant federation provider and realm (P03-8 Step 3)

The confined Keycloak adapter and the guarded egress fetcher live in
`LearnStack.Infrastructure.Identity.Federation`; their admitted calls, owner marker,
readback rule, resilience and egress rules are specified in
[providers.md](providers.md#tenant-federation-adapter). The API composition selects
them only when `Federation:ClientSecret` is configured; modules never read
`DeploymentMode`, and the Development loopback-HTTP admission is decided in the
composition root.

Realm reconciliation owns ADR-0099's realm invariants
([Keycloak README](../../../infra/keycloak/README.md#federation-realm-invariants)):
the `learnstack-federation-admin` client, the link-only `learnstack-first-broker-login`
flow, the disabled `idp_link` action, the retired account clients and the `idp`
ID-token mapper on `learnstack-web`. Two effects reach every realm user:

- **Account console retired.** The `account` and `account-console` clients are
  disabled and `manage-account` and `manage-account-links` leave the default role and
  the development personas. Password change, profile editing, linked-account
  self-service and the Account REST API are no longer available to any user;
  credential recovery uses the provider's reset-credentials flow, and Studio holds no
  self-service substitute. A linked person cannot unlink their own account
  ([ADR-0099 Q1](../../decisions/0099-confined-tenant-federation.md#implementation-notes)).
- **Warm upgrade.** An existing realm converges on the next reconciliation: both
  clients are disabled, the default-role composites and each persona's direct grant are
  detached, and nothing else on the account client or console is repaired. A retired
  grant carried by a group or another composite refuses before any write. The
  development personas therefore lose console access on upgrade; registered users lose
  it through the default role.

The seed manifest declares no account capability. Brokered sign-in creates no account:
an asserted address with no existing account ends in the provider's closed error, and
a matching account links only after its own password (and OTP when configured) is
entered on the re-authentication form.

### Tenant federation in Studio and the BFF (P03-8 Step 4)

- **Studio.** `/studio/federation` lets a holder of `identity.federation.admin` (advisory
  `canManageFederation`) configure, test and activate the tenant's one connection,
  rename it, replace its secret, Resume an unsettled write, re-enable a Disabled
  connection (back to Draft, so a new test is required), and Disable or Delete it
  behind a confirmation. Every operation goes through the closed native
  administration dispatcher and the generated-SDK wrappers
  ([Frontend Standards § Tenant federation](../../standards/07-frontend-architecture.md#tenant-federation));
  the API authorizes each one.
- **Test.** The BFF alone starts the test window and holds the attempt identifier. Its
  `federation_test` callback records the result with a token carrying the
  `federation.test_record` scope, which `POST test-results` requires, every other API
  endpoint refuses, and the BFF refuses on every other redemption and on refresh. The
  test starts in a new provider session and passes only in it; it publishes no session,
  ends the provider session server-side and signs the administrator out.
- **Host alias.** The native self read carries `federationAlias`, the host tenant's
  Active, entitled alias, through `FederationHostAliasReader`, the fourteenth logical
  tenant setter ([Standard 05](../../standards/05-database.md#federation-host-alias-read)).
- **Host binding.** The BFF admits a brokered credential only on its tenant's host and
  with unchanged provenance
  ([Security § Federation host binding](../../standards/11-security.md#federation-host-binding)).

### Operator federation steps (P03-9 Step 5)

[ADR-0099 Amendment 10](../../decisions/0099-confined-tenant-federation.md) and
[Amendment 11](../../decisions/0099-confined-tenant-federation.md) give the platform
operator a report, a remove and a disable of the identity-provider brokers a tenant's
federation left orphaned, unreadable or nonconforming. The operator's procedure is the
[federation operator runbook](../../runbooks/federation-operator.md); this section is
the module's side of it.

- **Two ports, one adapter.** `IFederationOperator` (SharedKernel) sits beside
  `IFederationProvider` and is held only by `FederationBrokerOperations` (Identity
  Infrastructure) and the operator half of the Keycloak adapter, never by the tenant
  runner. The operator adapter is a second instance with its own resilience pipeline,
  on the same confined client, so a sweep cannot starve a tenant's calls. Its
  fail-closed default reports every call unavailable until the federation admin client
  is configured.
- **One service, three acts.** `FederationBrokerOperations` implements
  `IFederationBrokerOperations` (SharedKernel). It consumes the operator's
  `PlatformAdmission` in the platform scope, reads the realm page first and the
  connection rows second, and classifies each marked broker as `orphan`,
  `unreadable_owned` or `nonconforming`. A broker whose marker does not parse strictly
  to a tenant and connection whose derived alias it is, or whose marker disagrees with
  its row about the tenant, is counted and never named.
- **Rows read.** `learnstack_platform` holds `SELECT` of `id`, `tenant_id`, `state` and
  `deleted_at` on `federation_connections` and nothing more
  ([Standard 05](../../standards/05-database.md#federation-operator-projection)); the
  Identity migration `20261120160000_grant_platform_federation_projection` carries it.
  The one statement that reads the table as the platform role reads by primary key and
  sees tombstones, which `FederationConnectionReads.Live` hides from the tenant paths.
- **Two rows around the provider call.** A remove or a disable writes an intent row on
  `platform.federation.remove_attempt` or `platform.federation.disable_attempt` at the
  platform scope handle's checkpoint
  ([ADR-0044 Amendment 18](../../decisions/0044-audit-write-path.md)), commits it, calls
  the provider, and writes the completion row on `platform.federation.remove` or
  `platform.federation.disable`. Both name the tenant the owner marker names and carry
  closed tokens only. The audit matrix is in
  [Tenancy's audit.md](../tenancy/audit.md), whose catalogue holds these slugs.
- **No realm user is read or removed.** A remove deletes the broker and the provider
  deletes its federated links; the account review is the realm administrator's, by
  runbook.

### Subject data request API (P03-10 Step 1)

The live-session API of
[ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) and
[ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 4.
The [permission matrix](permissions.md#subject-data-request-bindings) owns who may call
each operation and the [audit matrix](audit.md#data-request-bindings) its
classification; the OpenAPI document owns the exact wire shapes.

| Route (under `/api/v1`) | Operation | Request |
|---|---|---|
| `POST identity/me/data-requests/exports` | `identity.data_request.create_own_export` | `CreateOwnDataExportCommand` |
| `POST identity/me/data-requests/erasures` | `identity.data_request.create_own_erasure` | `CreateOwnDataErasureCommand` |
| `POST identity/me/data-requests/closures` | `identity.data_request.create_own_closure` | `CreateOwnAccountClosureCommand` |
| `GET identity/me/data-requests` | `identity.data_request.list_own` | `ListOwnDataRequestsQuery` |
| `GET identity/me/data-requests/{id}` | `identity.data_request.read_own` | `GetOwnDataRequestQuery` |
| `POST identity/me/data-requests/{id}/cancellations` | `identity.data_request.cancel_own` | `CancelOwnDataRequestCommand` |
| `POST identity/me/data-requests/{id}/artifact/revocations` | `identity.data_request.revoke_own_export` | `RevokeOwnDataExportCommand` |
| `POST identity/me/data-requests/{id}/artifact/tickets` | `identity.data_request.mint_export_ticket` | `MintOwnDataExportTicketCommand` |
| `POST identity/me/data-requests/{id}/artifact/chunks` | `identity.data_request.read_export_chunk` | `ReadOwnDataExportChunkCommand` |
| `POST identity/me/data-requests/{id}/artifact/chunk-batches` | `identity.data_request.read_export_chunk_batch` | `ReadOwnDataExportChunkBatchCommand` |
| (keyed replay only) | `identity.data_request.read_own_receipt` | `ReadOwnDataRequestReceiptQuery` |
| `POST identity/data-requests/exports` | `identity.data_request.create_export` | `CreateDataExportForSubjectCommand` |
| `POST identity/data-requests/erasures` | `identity.data_request.create_erasure` | `CreateDataErasureForSubjectCommand` |
| `GET identity/data-requests` | `identity.data_request.list` | `ListDataRequestsQuery` |
| `GET identity/data-requests/{id}` | `identity.data_request.read` | `GetDataRequestQuery` |
| `POST identity/data-requests/{id}/cancellations` | `identity.data_request.cancel` | `CancelDataRequestCommand` |
| `POST identity/data-requests/{id}/artifact/revocations` | `identity.data_request.revoke_export` | `RevokeDataExportCommand` |
| (keyed replay only) | `identity.data_request.read_receipt` | `ReadDataRequestReceiptQuery` |
| `GET identity/memberships/{id}/erasure-target` | `identity.membership.read_erasure_target` | `ReadRevokedMembershipForErasureQuery` |

- **The group is the context's.** Every read and write names the announced tenant and
  `organization_id IS NOT DISTINCT FROM` the announced organization: the canonical row
  policy also shows an organization context the tenant-wide group's rows, so the
  predicate keeps each group's requests out of the other's pages. One handler core
  serves each operation; the request types are thin admissions over it, so the retained
  own-scope path of ADR-0106 § 9 adds its own request types over the same cores.
- **Creation.** `IdentityMutationLockPlan([subject], tenant, Shared)` takes the
  subject's exclusive User fence and the shared tenant fence the creation guard demands,
  then the authority is rechecked. A request whose export or erasure job is dead (an
  erasure's only after its window ended) is stored `failed`
  through `DataRequestFailureReconciler` under the held plan before
  `DataRequestEligibility` (the default `IDataRequestEligibility`) judges the one-active
  rule; the partial unique index is the backstop and maps to the same
  `409 business_rule_violation` with `errors.$ = lockey_request_already_active`. The
  frozen snapshot is every Membership of the subject in the group, of any status, and
  the export job is submitted on the creating transaction. The answer is `202` with
  `{id, kind, status, version}`, the `Location` of the receipt and its `ETag`. An
  administrator names the subject by a Membership of the group, of any status, and never
  themselves.
- **One readable artifact, the subject's.** A completed export revokes the subject's
  previous available artifact in the group before it stores its own (ADR-0107 § 4). The
  subject's own export may do so; an administrator's may not: while the subject holds a
  readable artifact in the group, of any origin, an administrator's creation is refused
  with `409 business_rule_violation` and `errors.$ = lockey_subject_export_available`,
  judged by the database clock under the creation fences. It can be filed once that
  artifact is revoked or has expired. One active export per subject and group means no
  export can store an artifact between that read and the insert.
- **Receipts.** Identity, kind, origin, status, timestamps, the recorded refusal or
  failure code, the closed retained-reference kinds and counts, and the artifact's
  status, expiry, byte and chunk counts and truncation statement. The subject sees every
  stored truncation count. For a self-filed export the administrator's list and detail
  views omit `audit.entries` because it can count activity outside the group. Other
  collection counts and every count on administrator-filed exports remain visible.
  This projection applies regardless of file version and leaves stored receipts and
  encrypted files unchanged. A request whose job is
  dead is displayed `failed` (`execution_failed`) without a write, and an artifact past
  its expiry is displayed `expired`. The administrator's view adds the frozen Membership
  identifiers and `requestedByYou`; neither view holds content, a key version or the
  subject's `UserId`.
- **Cancellation and revocation.** Each needs `If-Match` (the request's version for a
  cancellation, the artifact's for a revocation) and an `Idempotency-Key`. The subject
  cancels or revokes any request about them; an administrator only one they filed.
  Revocation goes through `IDataExportArtifactStore.PurgeAsync(Revoked)`, which deletes
  the chunks at once, and is refused for an artifact already past its expiry.
- **Download.** A ticket is 32 random bytes returned once as 43 base64url characters and
  stored only as a domain-separated SHA-256 digest beside a session-binding digest:
  `HttpDataExportSessionBinding` hashes the group, the actor, the verified issuer and
  subject and the digest of the exact bearer credential the request presented. The
  ticket travels only in a request body. No ticket operation is keyed or
  conditional. While the ticket is unconsumed, unexpired (fifteen minutes) and presented
  in its own session, it authorizes reads of any index below the chunk count; serving
  the final chunk (`count - 1`) consumes it on the same transaction, and a resumed or
  repeated download mints a new ticket. Every refusal of a chunk read is the same
  `404 not_found`; a chunk the store cannot open (its key left the ring, or it fails
  authentication) is answered the same way and logged with identifiers only: critical
  the first time an artifact is refused under a key label in the process, a warning for
  each repeat (`DataExportCustodyRefusals`, a bounded per-process memory). The chunk is
  written as `{index, count, bytes}` straight from its plaintext buffer, which is then
  zeroed, and the ticket and chunk request bodies are read into a buffer that is zeroed
  once parsed (best effort: managed strings are beyond reach); responses are
  `no-store`.
- **Batch reads.** [ADR-0110](../../decisions/0110-bounded-export-download-and-retained-continuation.md)
  adds the two `chunk-batches` operations. The body carries `ticket`, `startIndex`
  and `count` (1–8). Retained entry also requires `requestId`. Both paths return
  the actual `count`, `startIndex`, artifact `chunkCount` and one Base64 `bytes`
  value for the contiguous range. Only the final batch may be shorter. One
  transaction locks the artifact and ticket, authenticates every requested chunk
  and commits the final ticket consumption together with the MUST audit. Only then does
  the writer encode the response. A failed batch discloses no bytes.
- **Ticket bounds.** Mints count permanent receipts under the artifact lock.
  An exhausted `MaximumOpenTicketsPerBinding` returns `409` with
  `errors.artifact = lockey_data_export_ticket_limit`. Retry after consumption
  or expiry. An exhausted `MaximumTicketsPerArtifact` takes precedence and
  returns `409` with `errors.artifact = lockey_data_export_unavailable`, as
  does a missing, unreadable or unopenable artifact. File a new export.
- **One root per executor.** `DataRequestService` writes only `DataSubjectRequest`,
  through `IDataRequestStore`; `DataExportDownloadService` writes only
  `DataExportTicket`, through `IDataExportTicketStore`. Both derive the typed aggregate
  write store, the readers (`IDataRequestReader`, `IDataRequestJobPhaseReader`) take
  typed keys through enumerated read methods only, and the fulfilment scheduler takes
  plain values, so the cross-aggregate census of
  [ADR-0042](../../decisions/0042-tenant-provisioning-cross-aggregate-transaction.md)
  counts every data-request handler as a single-root writer.

#### Retained own-scope native entry (P03-10 Step 1)

The retained own scope of
[ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) § 9,
modelled on the consent subject's entry: a person reads and files data requests after
their Membership is gone, and a Suspended person does so at all. The
[permission matrix](permissions.md#subject-data-request-bindings) owns who may call each
operation, the [audit matrix](audit.md#data-request-bindings) its classification, and
[Database Standards § Retained own data-request scope](../../standards/05-database.md#retained-own-data-request-scope)
the definer and the setter.

| Route (under `/api/v1/identity/data-request-entry`) | Operation | Request |
|---|---|---|
| `GET scopes` | `identity.data_request.list_retained_scopes` | `ListRetainedDataRequestScopesQuery` |
| `GET scope-label?group=` | `identity.data_request.read_retained_scope_label` | `ReadRetainedDataRequestScopeLabelQuery` |
| `GET requests?group=` | `identity.data_request.list_retained` | `ListRetainedDataRequestsQuery` |
| `POST exports?group=` | `identity.data_request.create_retained_export` | `CreateRetainedDataExportCommand` |
| `POST erasures?group=` | `identity.data_request.create_retained_erasure` | `CreateRetainedDataErasureCommand` |
| `POST closures?group=` | `identity.data_request.create_retained_closure` | `CreateRetainedAccountClosureCommand` |
| `POST revocations?group=` | `identity.data_request.revoke_retained_export` | `RevokeRetainedDataExportCommand` |
| `POST cancellations?group=` | `identity.data_request.cancel_retained` | `CancelRetainedDataRequestCommand` |
| `POST tickets?group=` | `identity.data_request.mint_retained_export_ticket` | `MintRetainedDataExportTicketCommand` |
| `POST chunks?group=` | `identity.data_request.read_retained_export_chunk` | `ReadRetainedDataExportChunkCommand` |
| `POST chunk-batches?group=` | `identity.data_request.read_retained_export_chunk_batch` | `ReadRetainedDataExportChunkBatchCommand` |
| (keyed replay only) | `identity.data_request.read_retained_receipt` | `ReadRetainedDataRequestReceiptQuery` |

- **Entry.** `OwnDataRequestOperation.ForPath` admits exactly eleven paths.
  Each requires an exact method, action and request type. `NativeSessionSourceMiddleware` admits them
  selector-free (a tenant or organization header is `400`) with the separate native
  session credential, `ValidatedOwnDataRequestCredential` captures the stock-validated
  bearer credential of exactly these requests, and binding normalization must find an
  existing Active global binding, so a Closing, Closed or unknown binding is `401`.
- **Group.** Every purpose but discovery names one group in the single `group` query
  value: `tenant` for the real host's tenant-wide group or an organization's canonical
  UUIDv7. Before any context exists, `OwnDataRequestSubjectSource.PrepareAsync` reads
  the strict input (`OwnDataRequestHttpInput`), and the confined lookup proves the group
  for the normalized actor under the host ceiling (on an organization host only that
  organization's group). `TenantResolverMiddleware` then builds the context with
  `TenantContextFactory.CreateForOwnDataRequestScope`. A group the person does not
  retain is `404`; discovery pages at most twenty groups with the last group's key as
  `nextCursor`.
- **Scope label.** Discovery still returns only the tenant and organization IDs.
  A separate `ScopeLabel` witness lets the handler read the exact organization's
  display name through [Tenancy](../tenancy/README.md). A tenant-wide group
  or unavailable name yields `null`. The read requires a MUST audit on the owner.
- **Captured request.** Each action sends exactly the request the source captured, read
  from its `OwnDataRequestEntryRequest` feature; the source mints the witness only for
  that request object on that endpoint, and the thin handlers
  (`RetainedDataRequestAdmission`) consume only that witness on its physical owner,
  build the subject's caller and hand over to the same cores as the live path.
- **Keyed operations.** Export creation, cancellation, erasure creation, artifact
  revocation and closure filing are `ProtectedAdministrationOperation`s 30, 31, 34, 35
  and 37. Creation answers `202` with `{id, kind, status, version}` and its `ETag` and
  no `Location` (there is no per-request route); an erasure's answer is `scheduled` and
  its receipt shows `executeAt`, the end of the cancellable window; cancellation needs
  `If-Match`, and a revocation's `If-Match` is the artifact's version. A replay rereads
  the captured input, selects the witness's own receipt read and discloses the stored
  receipt only through it; a completed key found only at claim time answers
  `request_in_progress`, as the consent withdrawal does.
- **Download binding.** `HttpDataExportSessionBinding` binds a retained-entry ticket
  under its own domain (`learnstack.data_export.retained_session.v1`) to the group, the
  actor, the verified issuer and subject and the digest of the exact `Authorization`
  header the retained credential capture recorded, and only while the source is current
  on a ticket or chunk purpose. A ticket minted here is never honoured on the live path,
  nor the reverse. A changed credential requires a new ticket. A transfer cannot
  move between owners. After reauthentication the subject restarts explicitly.

#### Web surface (P03-10 Step 4)

The person's own page is the native `/account/data` document of
[Frontend Architecture § Subject data requests](../../standards/07-frontend-architecture.md#subject-data-requests):
the live session's group through the own routes above, the retained groups through the
retained entry, the erasure and closure confirmations, and the export download relayed
in bounded batches as one attachment. Its copy names every refusal reason these routes emit,
and the retained classes no count reaches.

The administrator's surface is Studio's `/studio/data-requests` list and request page,
the erasure page `/studio/data-requests/erasure` and a section of the member page, for a
holder of `identity.membership.admin` in the context's group through the administrator
routes above. It shows each request's status, dates, filer, retained counts and file
size, never a closure and never the bundle: the page says the file reaches only the
person. A receipt names its subject by the frozen Membership, so the list names it with
the same audited member read the member page makes, and never reads a subject known to
be Revoked, whose detail the API refuses. The member section files an export for that
Membership. A Revoked Membership has no member page, so a successful revocation leads to
the erasure page. The same page accepts a prior revocation's exact Membership ID.
The scoped `ReadRevokedMembershipForErasure` read returns only the matched ID,
status and revocation time. Filing requires explicit confirmation of what is erased
and kept and the 24-hour window. Only the
administrator who filed a request sees its cancel and revoke forms. Each refusal reason
of these routes has its own sentence; the copy shares the person's catalogue where the
wording is the same.

#### Account closure filing (P03-10 Step 3)

The person files the global account closure of
[ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7
from one group, its originating group: through a live session
(`POST identity/me/data-requests/closures`, `ProtectedAdministrationOperation` 36) or
the retained entry (`POST closures?group=`, 37). The closure itself is global; its row
lives in the originating tenant. Begin, the per-group fan-out and Finalize are operator
acts, and the operator documentation owns them.

- **The person alone.** Both routes are the subject's own (`OwnDataRequest`,
  `OwnDataRequestEntry`); `DataRequestService.CreateClosureAsync` refuses an
  administrator caller before it takes a fence, and the administrator surface has no
  closure route, list row, read or cancellation (`DataRequestRules.Reaches` and
  `Mutates` exclude the kind, and the reader's administrator page filters it out).
- **What a group's administrator learns.** They never read the closure, but they see
  the group's erasure the closure's fan-out created (`origin` `closure_fanout`, with its
  frozen Memberships) on their page and its receipt, and a filing of theirs for a member
  whose account is closing answers `lockey_subject_not_admitted`. Both tell a
  participant group that one of its members is closing their account, which is
  intended: the group's own data of that member is being erased.
- **Creation.** The erasure's creation path with the kind `closure`: the subject's
  exclusive User fence and the shared tenant fence, the authority recheck, the frozen
  snapshot of the subject's Memberships of any status in the group, `audit.Designate`
  and the one-active insert. `DataRequestEligibility` judges a closure only at its
  creation: a Membership of any status in the group (`404 not_found` otherwise), no
  other active closure of the subject in the group
  (`lockey_request_already_active`) and the hold port (`lockey_blocked_hold`). It is
  never refused for the last administrator: Begin judges that across every participant
  tenant. Asked about a closure's execution, the port refuses to answer.
- **A closing person files nothing.** The request guard admits every person's and
  administrator's request only for a subject whose User is Active, read under the User
  fence the creation holds, so a filing of any kind that reaches its insertion after a
  Begin committed, or an administrator's filing for a person whose account is closing,
  stores nothing and answers `409` with `lockey_subject_not_admitted` in `errors.$`.
- **No job.** The request is `scheduled` with `executeAt` 24 hours after its creation.
  `DataRequestFulfillmentScheduler` accepts a scheduled closure explicitly and submits
  nothing; the receipt never reads a job phase for it and
  `DataRequestFailureReconciler` never fails it, so a closure is never shown or stored
  `failed`.
- **Cancellation.** The subject cancels a scheduled closure through the ordinary
  cancellation routes until its Begin commits, also after `executeAt`, which is the
  earliest Begin and not a cancellation deadline. Begin holds the fence of every tenant
  where the person holds a Membership, the originating tenant included, so a
  cancellation either commits first or finds the closure `fulfilling` and is refused
  with `lockey_data_request_not_cancellable`.
- **Receipt.** The ordinary receipt: `status`, `executeAt`, and `lastRefusal` when a
  Begin was refused (`blocked_window`, `blocked_hold`, `blocked_last_administrator`).
  Once begun the account no longer admits a session, so no in-product status remains;
  the receipt descriptions of the OpenAPI document say so.

#### Export bundle sections

What each participant writes into the bundle of
[ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 3, in
the order the bundle carries them. `DataExportBundleBuilder` writes schema version
2 for new exports. Existing encrypted bundles keep their original format.

**Identifier legend.** No identifier but the request's own leaves in a bundle. Where a
record names a person, it writes one closed word instead:

| Word | Means |
|---|---|
| `self` | The subject of the request, or one of their own Memberships |
| `third_party` | Any other person, or another person's Membership, role or invitation |
| `system` | The platform's own actor (audit `actor` only): a job or a provider event, not a person |

| Section | Collection | Contents |
|---|---|---|
| `audit` | `entries` | Subject rows, newest first, sharing an 8 MiB section with the scope record |
| `audit` | `audit_scope` | One final record with `reach`, `complete` and, when incomplete, `truncated` |
| `customization`, `education` | none | Empty: definitions and content are tenant data; both only report `attribution_reference` |
| `identity` | `invitation_scope` | Category-level notice that recipient records require a confirmed acceptor. Unaccepted email-only offers are excluded. |
| `identity` | `memberships` | The snapshot Memberships: status, scope, role names, timestamps, display name, locale and every custom-field value with its revision, labels and classification, a value withheld by a withdrawn consent included |
| `identity` | `invitations_accepted` | Oldest first: the person's own recipient address and `issued_by` |
| `identity` | `invitations_issued` | Newest first: the invitee's address omitted, `accepted_by` as `self`, `third_party` or null; capped at 4 MiB (`DataRequestLimits.IssuedInvitationsCollectionBytes`) |
| `tenancy` | `field_consents` | The subject's consent acts for the snapshot Memberships of the group, `recorded_by` as a closed word |

- **Personal requests.** `tenant_subject_whole` includes this person's actor,
  User entity and Membership entity rows throughout the tenant. Memberships
  include retained records. Matched global identity creation and unsuccessful
  attempted creation events contribute only time, module, operation, outcome
  and entity type. The [signed projection](../../standards/05-database.md#subject-export-projection-and-hold-ordering)
  orders them with tenant entries by descending timestamp and row ID. Only
  the person's own actor rows can supply an IP address or user agent.
  The other sections keep the frozen group scope.
- **Administrator requests.** `organization_only` admits the exact organization.
  `tenant_level_only` admits only rows without an organization. Both use
  the frozen group Memberships and exclude global identity events.
- **Completeness.** `complete` means the selector exhausted its declared reach.
  A byte cap sets it to false and records `section_bytes` with the effective
  limit in `audit_scope.truncated`. The section reserves 256 bytes for this
  final scope record. The bundle also reports included and total entry counts.
  Above 4,096 tenant Memberships a personal request omits all Audit entries,
  sets `complete` to false and reports `membership_limit` with limit 4,096.
  No total is available in that case, so neither the bundle's top-level
  `truncated` nor the receipt carries an `audit.entries` count. Each download
  points to `sections.audit.audit_scope[0]` for coverage. In version 1,
  `complete` was always false and personal exports had narrower reach.
  Verification failure rolls back the job.
- **A cap truncates, whatever the ceiling.** The builder clamps every declared section
  and collection cap to half of `DataExport:MaxBytes`, so at the 1 MiB minimum the audit
  section and `invitations_issued` still truncate, stated in `truncated` and on the
  artifact receipt; `export_too_large` remains for a bundle the uncapped sections fill.
- **Retained counts.** `attribution_reference` counts **rows**: a row of a tenant-owned
  entity whose `UserId` columns name the subject counts once, whichever and however many
  of those columns do, a non-`AuditableEntity` updater such as a feature flag's
  included. A participant names the columns that are the row's subject or party instead
  (a Membership's `UserId`, an invitation's inviter and acceptor, the federation and
  provider-event actors) and the types reported under another kind (the request
  receipts, and the consent table, whose `ck_membership_field_consents_actor` makes
  every act its own subject's). `request_receipt` counts the group's requests,
  artifacts and tickets in which **any** `UserId` column names the person, once per
  row: the subject, the requester, and whoever created, cancelled or revoked them, so
  an administrator who filed or cancelled a request about someone else is told the row
  survives. `audit_metadata_reference` is exact up to a scan window per branch of the
  reach (the group's organization, the tenant-level rows) and a lower bound past it;
  the [Audit module](../audit/README.md#performance-budget) owns both audit statements'
  bounds.
- **The retained list is partial.** The tenant side reports `request_receipt`,
  `invitation_record` (the offers the person issued or accepted: a pending offer
  addressed to their e-mail address is retained and not locatable by person, so it is
  not counted), `attribution_reference`, `consent_evidence` and, in the
  tenant-wide group, `federation_actor_reference` and `provider_event_record`; the
  operator's completion replaces the three audit kinds the Audit participant counted
  while the request waited (`audit_actor_reference`, `audit_entity_reference`,
  `audit_metadata_reference`) with final counts for that exact group.
  Wider totals and `unscoped_audit_rows` stay with the operator, including
  for administrator requests under
  [ADR-0111](../../decisions/0111-closure-job-eligibility-and-erasure-receipts.md).
  A kind not listed is retained and not counted, which
  is not zero: `invitation_envelope` (the application role holds no `SELECT` on the
  envelope table), `transport_evidence`, `execution_evidence`, `idempotency_cache` and
  `external_copy` have no subject-keyed count. The web surface's retention explanation
  names those classes in its copy ([Phase 03](../../roadmap/phase-03-identity-admin.md)
  P03-10 Step 4). `unserved_group` belongs to closure (Step 3). The
  [retention schedule](../../standards/18-audit-coverage.md#retention)
  applies by class. Phase 11 owns purge and the counting of the stores it purges.

#### Tenant erasure (P03-10 Step 2)

The erasure of [ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md)
§ 5 for one scope group; the routes are in the tables above, the
[audit matrix](audit.md#data-request-bindings) owns its rows and the
[data erasure runbook](../../runbooks/data-erasure.md) its operator step.

- **Filing.** The person files it (live session or retained entry); an administrator
  files it only for a person who holds no Active or Suspended Membership in the group
  (`lockey_subject_membership_current`, and never for themselves,
  `lockey_subject_is_requester`). The request is `scheduled` with `executeAt` 24 hours
  later and its job queued for that time. Other refusals, each writing no request, are
  `lockey_request_already_active`, `lockey_blocked_last_administrator` (the only
  eligible tenant-wide administrator), `lockey_blocked_hold` and
  `lockey_snapshot_too_large`. Cancelling until `executeAt` is the person's or the
  filing administrator's; later it answers `lockey_data_request_window_ended`, and a
  request that already ended `lockey_data_request_not_cancellable`.
- **The job.** `identity.data_erasure_{tenant,organization}.v1`, one root, one
  transaction. It takes the person's User fence and the tenant key exclusively,
  re-judges eligibility (`blocked`), runs each participant's `EraseAsync` in key order
  (a resumed run skips those its progress records), records the retained report and
  parks the request `awaiting_privileged_step`. An administrator's request reaches
  the participants only after the
  [membership re-check](../../decisions/0106-subject-data-requests-authority-and-status.md#amendment-1--recheck-membership-before-administrator-erasure-2026-12-11).
- **What the Identity participant erases** (`DataErasureService`, in this order): the
  person's available export artifact and unstarted export request; the Memberships of
  the request's frozen snapshot (role assignments removed, profile cleared, left as a
  Revoked tombstone that keeps the person's identifier); the pending invitations the
  person issued, in pages of 100. It touches no other person, group or tenant and not
  the `users` row.
- **The witness.** `DataErasureWitness` is sealed and minted only by the service from a
  `fulfilling` erasure; `Membership.RemoveAssignmentsForErasure`,
  `ClearProfileForErasure`, `RevokeForErasure` and `Invitation.RevokeForErasure` run
  only under it, and the database guard admits the profile clearing only while that
  person's erasure for the group is `fulfilling` and names the Membership
  ([Database Standards](../../standards/05-database.md)).
- **When the job dies.** Every write rolls back, so the request stays stored
  `scheduled` and its receipt reads `failed`; a new filing stores the old one `failed`.

#### Operator data-request steps (P03-10 Step 2)

The operator's two acts of
[ADR-0107 § 8](../../decisions/0107-data-request-fulfillment-and-account-closure.md) and
[ADR-0108 § 8](../../decisions/0108-privileged-audit-redaction.md), run by the
[data erasure runbook](../../runbooks/data-erasure.md); the platform
[permission matrix](permissions.md) owns the two keys and the audit matrices the slugs.

- **Port and owner.** `IDataRequestOperatorOperations` (SharedKernel) is implemented by
  `DataRequestOperatorOperations` in this module's Infrastructure, the one class that
  enters the platform scope for these two acts; a closure's acts have their own owner,
  below. Each call is one entered scope on `learnstack_platform`; no route and no other
  module touches the request tables.
- **`inspect`** (`platform.data_request.read`) lists four closed states, metadata only,
  oldest due first and keyset-paged: `awaiting_privileged_step`, `overdue_scheduled`,
  `stuck_fulfilling` and `expired_artifact`. Its audit is the scope's entry row.
- **`complete_erasure`** (`platform.data_request.write`) reads and locks one erasure
  awaiting its privileged step, builds the redaction plan from the row, has the Audit
  executor redact on the scope's transaction, moves the request to `completed` through
  the request guard's platform arm and writes the MUST result row under the request's
  tenant, all in one transaction. A closure's fan-out erasure is refused.
- **No tenant write.** The request guard admits the platform role this completion and a
  closure's arrows of
  [Account closure storage](../../standards/05-database.md#account-closure-storage),
  and stamps each itself; every other request change belongs to the tenant side.

#### Account closure Begin (P03-10 Step 3)

The operator's Begin of
[ADR-0107 § 7](../../decisions/0107-data-request-fulfillment-and-account-closure.md),
run by the [account closure runbook](../../runbooks/account-closure.md).

- **Port and owner.** `IAccountClosureOperatorOperations` (SharedKernel) is implemented
  by `AccountClosureOperatorOperations` in this module's Infrastructure, one class in
  one file per act, which enters the platform scope for a closure. It refuses before it
  enters when no single `IClosureFanOut` is registered.
- **What could never finish is refused first.** The request is read with the person's
  raw provider subject, which only `IIdentityProviderAccountRemoval.CanRemove` sees: a
  port that could never delete the account refuses the Begin (`RefusedProvider`). Then
  `PlatformIdentityFences` takes the person's User fence and reads the participant
  groups under it, with the Memberships the person holds in each, in one grouped
  statement over `ix_memberships_user_id`; a person in more than
  `ClosureLimits.MaximumParticipantGroups` (256) groups, served or not, or with more
  than `ClosureLimits.MaximumTenantMemberships` (256) Memberships of any status in one
  participant tenant, takes no tenant fence and is refused (`RefusedTooLarge`). Every
  later step is bounded by those two numbers, so both refusals change nothing and record
  no code: the scope ends by disposal with its entry row.
- **One transaction.** `PlatformIdentityFences` then takes every participant tenant's
  fence ascending, each transaction-scoped and bounded by a three-second `lock_timeout`
  in a transaction it checks is READ COMMITTED
  ([Database Standards](../../standards/05-database.md#the-closures-fences)); the
  request is locked and read again with the User's status; then `blocked_window` (the
  database clock), `blocked_hold` (`IDataRequestHoldSource`, asked for the closure
  directly, not through eligibility) and `blocked_last_administrator` (each
  participant tenant that allows ordinary work, read through Tenancy's lifecycle port)
  are judged, and the refusal is recorded or the User moves Active to Closing and the
  request to `fulfilling`. The result row names the platform sentinel. A User already
  Closing for another closure is not moved again and is not judged for the last
  administrator, which its first Begin judged.
- **Then the fan-out.** After the commit the served groups go to `IClosureFanOut`,
  each in its own pipeline act; a group that does not report a start or an adoption
  makes the answer incomplete, and the operator repeats Begin. A repeat on a
  `fulfilling` closure fences, judges and writes nothing and fans out again.

#### Pending work at Begin

Under [ADR-0111](../../decisions/0111-closure-job-eligibility-and-erasure-receipts.md),
the invitation delivery job rechecks the exact pending generation, current
job and stored inviter before returning a plan. It takes the shared Tenant
fence first. An inactive inviter gives the obsolete-plan result. A plan
that committed earlier may reach SMTP, and its outcome remains recordable.
Acceptance always checks current admission.

For both origins the export job observes the requested subject before
collection and checks eligibility again at publication. The latter follows
the exclusive User fence, shared Tenant fence and request lock. Verify the
same request version. Only confirmed inactivity cancels an otherwise
current export. Leave previous files intact and create no new file, ticket
or purge job. Loss of a signed read during collection rolls back and retries.
See [Database Standards](../../standards/05-database.md#closure-eligibility-for-delayed-work).

#### Closure fan-out (P03-10 Step 3)

The per-group half of a closure's Begin
([ADR-0107 § 7](../../decisions/0107-data-request-fulfillment-and-account-closure.md)):
after Begin's transaction commits and releases the fences, the same operator call fans
the closure out to every participant group Begin judged served. The act is
`fan_out_closure` (`PlatformOperations.ClosureFanOut`, audit slug
`identity.data_request.fan_out_closure`, reason `closure_fan_out`,
`platform.data_request.write`, the pipeline executor); it has no route.

- **One admitted act per group.** `ClosureFanOut`, this module's `IClosureFanOut`, asks
  the gate for one admission of `fan_out_closure` per group from the operator's witness
  and ticket, so the grant is evaluated per act, and runs
  `FanOutClosureCommand(SubjectUserId, OrganizationId)` through the operator act
  executor for the group's tenant and organization. Groups run one after another in a
  fixed order (tenant, the tenant-wide group first, then each organization), at most
  `ClosureLimits.MaximumParticipantGroups` (256), the bound Begin judges, so a longer
  list is the caller's programming error, thrown before any group runs; a refused
  admission, a refusal and an exception are each that group's `Failed`, and only the
  operator's cancellation stops the loop.
- **The organization is announced**
  ([ADR-0102](../../decisions/0102-production-tenant-onboarding.md) Amendment 2). The
  fan-out is the one operator act whose context names an organization: the executor
  refuses one for any other operation, the operator source opens no such frame for
  another operation, and `OperatorActGuard` admits it only for this operation, by
  reference, on a transaction that announced the same tenant and organization. Every
  onboarding act still runs with none.
- **Under the fences.** `FanOutClosureCommandHandler` checks the group's lifecycle
  (Tenancy's `IIdentityScopeLifecycleReader`), takes the person's exclusive User fence
  and the group tenant's shared fence through the guard, checks the lifecycle again,
  stores a dead job's request `failed` as every creation path does, and reads the
  person's active erasure in the group.
- **What the group holds decides.** None, and a `completed` fan-out erasure of the
  person: only the closure's Finalize completes one, in the transaction that closes the
  person, so a Begin repeated across that commit finds the group done and adopts it with
  nothing stored and nothing designated (`Adopted`), its row naming no one. None
  otherwise, or only terminal ones: a fan-out erasure is
  created `fulfilling`, with no window, the system actor's, its snapshot every
  Membership of the person in the group of any status, and its erasure job is enqueued
  on the same transaction (`Started`). A fan-out still `fulfilling`: adopted, and its
  job enqueued again unless one is still queued, running or retrying (`Adopted`), which
  is how a repeated Begin retries a dead job. Any erasure awaiting its privileged step:
  adopted as it is (`Adopted`). The person's or an administrator's erasure still in its
  window: cancelled by the system actor and replaced in the same transaction, the
  cancellation saved first so the one-active index frees the slot (`Started`). Such an
  erasure past its window: its own job runs it (`Waiting`); a repeated Begin adopts it
  once it awaits its privileged step.
- **The database is the witness.** The request guard admits a request born `fulfilling`
  only as a closure's fan-out erasure of a person whose User is Closing, read under the
  User fence; a refused insertion rolls the group back, the replaced erasure's
  cancellation included, and answers `lockey_subject_not_admitted`. A group whose tenant
  or organization stopped allowing ordinary work after Begin judged it answers
  `not_found`; both are the group's `Failed`.
- **The job.** The ordinary erasure job of the group's scope runs the fan-out from
  `fulfilling`, so it never asks eligibility again and never blocks; it erases every
  Membership of the snapshot, a Revoked tombstone's profile included, records the
  retained report and parks the request `awaiting_privileged_step`. Only the closure's
  [Finalize](#account-closure-finalize-p03-10-step-3) completes it; `complete_erasure`
  refuses it.
- **Audit.** One MUST row per group in that tenant, about the request created, adopted
  or waited for, with the operator in `metadata.operator` and the reason
  `closure_fan_out`, never the ticket; a replaced erasure travels in its `changes`.
  These rows are the closure's evidence in every affected tenant.

#### Account closure Finalize (P03-10 Step 3)

The operator's Finalize of
[ADR-0107 § 7](../../decisions/0107-data-request-fulfillment-and-account-closure.md) and
[ADR-0108 § 8](../../decisions/0108-privileged-audit-redaction.md), run by the
[account closure runbook](../../runbooks/account-closure.md#finalize):
`finalize_closure` (`PlatformOperations.ClosureFinalize`, audit slug
`platform.closure.finalize`, intent slug `platform.closure.finalize_attempt`, reason
`closure_finalize`, `platform.data_request.write`), routed at
`POST /api/platform/v1/data-requests/{requestId}/finalize-closure`.

- **Owner.** The Finalize part of `AccountClosureOperatorOperations`, whose constructor
  takes `IIdentityProviderAccountRemoval`; the class is the port's one holder. Its
  answers are `ClosureFinalizeOutcome`: `Finalized`, `AlreadyFinalized`, `NotFound`,
  `NotClosure`, `NotFinalizable` (never begun or cancelled), `GroupsPending` and the
  provider's `ProviderRefused`, `ProviderUnavailable` and `ProviderUncertain`.
- **Ready.** Every required group's newest erasure of the person, of any origin, must
  await its privileged step, or have completed at or after this closure's Begin (the
  closure's own update stamp), and its frozen Memberships must include every Membership
  the person holds in the group. Every served group is required, and so is an unserved
  group whose newest erasure is the closure's own fan-out and still open: its job began
  before the group stopped allowing ordinary work, and nothing completes a fan-out
  erasure once the person is Closed. An erasure completed before the person was admitted
  again and began closing never stands in for a fan-out that did not run. Any other
  unserved group needs none.
- **Transaction 1.** `PlatformIdentityFences.AcquireUserAsync`: the person's User fence
  alone and the participant groups read under it, because this transaction moves no
  User and no request, so no participant tenant's identity writes wait for its
  redaction; the closure locked; the account's status, raw provider subject and subject
  key read; the readiness; then the redaction through the scope's `RedactAuditAsync`:
  one `AuditRedactionPlan.ForClosureTenant` per participant tenant, served or not, with
  every Membership the person holds there, then `ForClosureSentinel` by the subject key.
  The intent row carries the summed `AuditRedactionAggregate` and commits with the
  redaction. Groups past the bound (`participants_beyond_bound`) and a tenant whose
  Memberships the plan refuses (`redaction_plan_refused`), which Begin refused while the
  person was Active, are defects logged by their closed names (error 7122).
- **The provider.** `RemoveAsync` with the raw subject, before any other statement, so
  nothing is held in the database while it runs. Removed or absent goes on; refused,
  unavailable, uncertain or a throw stops the act with a result row naming the stop,
  the closure `fulfilling` and the User Closing. The raw subject is never logged,
  audited, metered or returned.
- **Transaction 2.** `PlatformIdentityFences.AcquireAsync`: the User fence and every
  participant tenant's fence, as Begin; the closure, the account, the participant set
  and the readiness judged again; then `users` Closing to Closed with
  `provider_subject` NULL, every participant erasure awaiting its privileged step
  locked and completed with its tenant's retained audit kinds (a fan-out one through the
  closure arm, the person's or an administrator's own through Step 2's arm; one that
  `complete_erasure` finished meanwhile is left as it completed), this closure and
  every other open closure of the person completed with the summed retained kinds and
  `unserved_group` (a never-begun one through the same arm, from `scheduled`), and the
  result row with closed counts.
- **Repeat.** Every step is idempotent: a repeat after a stop or a crash redacts again,
  which changes no row, writes its own intent row, finds a deleted account absent and
  finishes; a repeat after the finish answers `AlreadyFinalized` and writes only its
  entry row. A result row the audit store refuses after the provider step is the
  retryable unavailable, not the audit refusal, because the account may already be
  deleted.

## Entity-relationship diagram

```mermaid
erDiagram
    User ||--o{ Membership : "stable identity reference"
    Membership ||--|| MembershipProfile : contains
    MembershipProfile ||--o{ CustomFieldPin : "contained revision-pinned value"
    Membership ||--o{ MembershipRoleAssignment : contains
    Role ||--o{ MembershipRoleAssignment : "tenant-composite reference"
    Role ||--o{ RolePermissionGrant : contains
    Membership {
        uuid tenant_id
        uuid organization_id "nullable; immutable"
        uuid user_id
        text status
    }
    Role {
        uuid tenant_id
        text permission_scope "capability; no organization column"
        text built_in_key
    }
```

Text fallback: User has contextual Memberships; each contains Profile and
assignments to tenant-wide Roles. Roles contain grants. Profile pins reference
Customization revisions by value only. OrganizationId is a
Membership value, without a cross-module FK/navigation.

## State diagrams

```mermaid
stateDiagram-v2
    [*] --> Active: admitted creation
    Active --> Suspended
    Suspended --> Active: User admission rechecked
    Active --> Revoked: deletion markers
    Suspended --> Revoked: deletion markers
    Revoked --> [*]
```

Text fallback: Active and Suspended exchange; either revokes. Revoked is terminal,
with a distinct successor on rejoin. Global Active/Closing/Closed admission and
permanent binding follow ADR-0072, not a Membership state transition.

## Sequence diagrams

```mermaid
sequenceDiagram
    participant Seed as External seed owner
    participant Role as InitializeSeedRole
    participant Member as CreateFirstSeedAdminMembership
    participant DB as App-role PostgreSQL
    participant Audit as Central audit path
    Seed->>Role: Exact v1 template and closed seed witness
    Role->>DB: One Role plus grants; commit
    Seed->>Member: Declared admin and existing Role
    Member->>DB: Standard 05 admission/invariant guards
    Member->>DB: Membership, Profile and Assignment
    Member->>Audit: MUST intent with captured children
    Audit->>DB: Same-transaction audit
    DB->>DB: Deferred invariant guards
    DB-->>Seed: Commit and fresh semantic verification
```

Text fallback: Roles commit separately; first admin/children commit with audit.
Failure leaves no partial Membership; earlier Role acts are verified on resume.

### Provider observation delivery

```mermaid
sequenceDiagram
    participant I as Identity
    participant DB as PostgreSQL
    participant D as Outbox and delivery workers
    participant A as Audit
    I->>DB: Verify recipient claim
    I->>DB: Commit target enqueue mark and outbox event together
    D->>DB: Accept event and claim subscription inbox
    D->>A: Deliver UserProviderEventObservedIntegrationEventV1
    A->>I: Read exact target facts
    alt Subject Active
        A->>DB: Commit inbox and MUST observation through central owner
    else Subject no longer Active
        A->>DB: Commit inbox with observation withheld
    end
```

Identity commits the enqueue mark and [event](#integration-event-catalogue)
atomically. On delivery, Audit verifies the target, tenant and event. The
delivery owner commits the inbox entry with a MUST observation for an Active
subject. For an inactive subject it completes the inbox without an observation
([Audit coverage](../audit/audit.md)).

## Component diagram

```mermaid
flowchart LR
    Seed[External seed/demo owner] --> Contracts[Identity Application.Contracts]
    API[API: seed admission denied] --> Contracts
    Contracts --> Application[Identity Application]
    Application --> Domain[Identity Domain]
    Application --> Tenancy[Tenancy lifecycle contract]
    Application --> Shared[SharedKernel transaction/audit ports]
    Infrastructure[Identity Infrastructure] --> Application
    Infrastructure --> PostgreSQL[PostgreSQL: learnstack_app]
    Shared --> Audit[Central Audit implementation]
```

Text fallback: Application uses domain, Tenancy application contracts and shared
ports. Infrastructure persists through the app role. API seed admission is denied;
global/provider adoption remains ADR-0072's confined owner.

## Integration-event catalogue

P03-1 publishes no Identity integration event. P03-4 defines the bounded invitation
writers above without an email-bearing integration event. P03-6 adds
`UserProviderEventObservedIntegrationEventV1` on `learnstack.identity.user`, with
only `TargetId` beyond the framework envelope. Its required subscription is
`audit.provider-event-mirror.v1`. Stable target/event IDs and inbox completion
deduplicate tenant observations; they do not promise gap-free provider capture.
P03-10 owns closure contracts. Framework domain-event dispatch alone does not
imply a published contract.

## Permission matrix

[Identity permissions](permissions.md) binds production seed commands to
the exact [accepted Standard 19 manifest](../../standards/19-permissions.md#proposed-identity-foundation-contract).
The seed commands are implemented in P03-1 Step 4; the separately marked P03-2
bindings are implemented. Capability metadata alone grants neither permission
nor a route; canonical admission and exact endpoint declarations enforce both.

## Audit coverage matrix

[Identity audit](audit.md) declares implemented root/child classifications and
personal/reference paths and the implemented authorization, Membership read/write
and Role grant rows.
The central writer owns durability; Identity has no
audit table/direct audit SQL. Global mutation audit follows ADR-0072 alone.

## Performance budget

The canonical [initial performance budgets](../../standards/15-performance.md#initial-budgets)
apply: API p95 below 200 ms reads / 500 ms writes, excluding separately reported
provider calls. The [Step 4 record](../../roadmap/phase-03-delivery-log.md#p03-1-step-4--contextual-foundation-and-owned-seed-2026-10-26)
owns the small local command-path measurement and its limits; it establishes
no production capacity. The distinct
[Step 5 binding-load observation](../../roadmap/phase-03-delivery-log.md#p03-1-step-5--existing-binding-api-admission-2026-10-26)
retains its own control and scope.
Standard 05 owns bounded lock waits,
cancellation and metrics. Timeout yields a fixed retryable failure without
partial grants. Candidate-reader/authorization cost measurements belong to the
[Phase 03 qualification](../../roadmap/phase-03-identity-admin.md); a global
permission cache/session grant cannot replace a fresh check.

## Risks and open questions

Branch-specific Role configuration reopens ADR-0073. Accepted ADR-0076/0077 own live
delegation, default deny/revocation, reader handoff and trusted evidence. Those
mechanisms and the bounded scope transitions/DTOs are implemented, as are the verified
invitation writers of
[ADR-0093](../../decisions/0093-verified-invitation-acceptance-and-handoff.md);
[Phase 03 Status](../../roadmap/phase-03-identity-admin.md) owns qualification. P03-5
dynamic values and P03-10 closure/locators remain named later writers, not implicit
foundation authority; P03-9's production first-admin and recovery are the operator acts
above.

| Subject/control | Current state | Owner / scope |
|---|---|---|
| Models, commands and registry | Global and contextual foundation implemented | P03-1 Steps 3/4; live authorization P03-2 |
| Canonical marker/filter/RLS/FK/unique/aggregate/audit controls | Identity extensions implemented with populated positive/dirty controls | P03-1 Step 4; [catalogue](../../standards/21-architecture-tests-catalogue.md#pending-identity-extensions-to-implemented-rules) owns the individual obligations |
| `Permission_Definitions_DeclareScope` | Implemented for the finite foundation and live operation contracts | `IdentityFoundationConventionTests`, `OperationPermissionConventionTests` and actual command metadata; [catalogue](../../standards/21-architecture-tests-catalogue.md) owns live authorization controls |
| `Mapped_Properties_Have_Explicit_Personal_Data_Classification` | Implemented for all current models, including contextual Identity | `DataProtectionConventionTests`; complete census and neutral-name omission controls |
| `Identity_Seed_Uses_Finite_Adopted_Manifests` | Implemented; no-write/interrupted/conflict actual seed controls | `IdentityFoundationConventionTests` / `IdentitySeederTests`; [Phase 03 Status](../../roadmap/phase-03-identity-admin.md) owns qualification |
| `Identity_Membership_Invariants_Use_Fresh_Ordered_Locks` | Implemented actual app-role races, live Membership transitions and Organization lifecycle/default invariants | `IdentityMembershipTests`, `IdentityMutationLockTests`, `IdentityFoundationConventionTests`, `MembershipAdministrationRaceTests` and `TenancyAdministrationRaceTests`; the closure's platform acquirer has its own leg, `IdentityPlatformFenceConventionTests`, and its races are `AccountClosureBeginTests` |
| Per-sink PII canaries/child audit/MUST rollback | Implemented actual child snapshots/redacted diffs, MUST rollback and value-bearing diagnostic controls | `IdentitySeederTests`, `IdentityDiagnosticSinkTests`, `TenantExistingBindingAdmissionTests` and canonical [data-protection proof ownership](../../architecture/23-data-protection.md#identity-foundation-and-classification-ownership); classification alone does not establish sink safety |
| `Global_Identity_Storage_Is_Subject_Confined` / `Global_Identity_Creation_Uses_The_Common_Audit_Owner` | Implemented global storage/creation, exact self-entry HTTP and deliberate native activation | `GlobalIdentitySchemaTests`, `IdentityAuditConventionTests`, `GlobalIdentityBootstrapTests`, `IdentitySelfEntryHttpTests` and native `session-store.test.ts`; [Phase 03 Status](../../roadmap/phase-03-identity-admin.md) owns qualification and reviews |

Registered means an actual catalogue entry exists. Until then a new control is
planned/unregistered; later Registered is not Implemented. No empty census,
skipped suite, type declaration or diagram supplies implementation evidence.
