# Identity — Permission Matrix

**Status: Foundation definitions, finite seed admission and live enforcement implemented.** Derived from jointly Accepted [ADR-0072](../../decisions/0072-application-owned-identity-bootstrap.md)
and [ADR-0073](../../decisions/0073-scoped-membership-and-identity-data-foundation.md).
The live contract is jointly Accepted in
[ADR-0076](../../decisions/0076-live-scoped-authorization.md) /
[ADR-0077](../../decisions/0077-trusted-authorization-evidence.md).
The directory, finite Role/Membership administration, own navigation and exact
policy source use independent canonical HTTP/application admission. The generated
OpenAPI/SDK contract owns their closed transport shapes.
The [module spec](README.md)
owns storage/lifecycle; [Standard 19's accepted foundation contract](../../standards/19-permissions.md#proposed-identity-foundation-contract)
owns the exact registry, grant manifests and kernel without a second copy here.

## Foundation operation bindings

These **production** commands compile in P03-1 Step 4 and are called
only through the closed seed composition, not test placeholder types. Permission
metadata supplies actual registry subjects. P03-1 separately checks finite seed
authority before dispatch; normal API composition denies it. P03-2 owns live
permission admission. An attribute, realm role or SystemActor value grants no route.

| Command | Capability metadata | Independent P03-1 admission |
|---|---|---|
| `CreateFirstSeedAdminMembership` | Tenant `identity.membership.admin` | Exact declared admin, existing v1 Tenant Admin template, trusted adopted actor; User/tenant guards |
| `CreateSeedMembership` | Tenant or Organization `identity.membership.admin` | Exact declared learner tuple/target scope; no arbitrary actor/tenant/org/Role |
| `SetSeedMembershipProfile` | Tenant or Organization `identity.membership_profile.write` | Declared Membership and bounded contextual fields, through the Membership root |
| `InitializeSeedRole` | Tenant `identity.role.admin` | Exact tenant/template/v1 manifest, including Organization-capability templates; one Role root |
| `OperatorInitializeRoleCommand` | Platform `platform.tenant_bootstrap.write`, `PlatformOperator` source | One finite template of the target tenant, before any Membership exists; idempotent on the operator's Role id ([ADR-0102](../../decisions/0102-production-tenant-onboarding.md)) |
| `OperatorCreateFirstAdminCommand` | Platform `platform.tenant_bootstrap.write`, `PlatformOperator` source | The first tenant-wide administrator of a tenant with no Membership history; the person is named by provider subject and must be an Active, bootstrapped User |
| `OperatorRecoverAdminCommand` | Platform `platform.tenant_bootstrap.write`, `PlatformOperator` source | A replacement administrator while no Active tenant-wide administrator Membership exists; the last-administrator guard is the database's and is unchanged |
| `IdentityIssuerRebind` (an offline tool, not a command or a route) | Platform `platform.identity_authority.admin`, `PlatformOperator` token | The operator's per-act grant for the rebind operation only, checked by the operator gate in the tool; the write itself runs on the confined `learnstack_identity_rebind` role, with no tenant context ([ADR-0104](../../decisions/0104-controlled-issuer-rebind.md)) |
| `DataRequestOperatorOperations.InspectAsync` (an operator route in the platform scope, not a command) | Platform `platform.data_request.read`, `PlatformOperator` token | The operator's per-act grant for `platform.data_request.inspect`, checked by the operator gate before the scope is entered; a closed-column read of the request and artifact tables across tenants that names no person ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 8) |
| `AccountClosureOperatorOperations.ReadBlockersAsync` | Platform `platform.data_request.read`, `PlatformOperator` token | The gate binds the exact closure ID to `GET /api/platform/v1/data-requests/{requestId}/closure-blockers`. The scope records its MUST sensitive read before inspecting the begun closure. Only served group metadata and current blocker IDs are returned. [ADR-0109](../../decisions/0109-subject-data-request-scope-and-recovery.md) |
| `DataRequestOperatorOperations.CompleteErasureAsync` (an operator route in the platform scope, not a command) | Platform `platform.data_request.write`, `PlatformOperator` token | The per-act grant for `audit.redaction.apply`; one erasure awaiting its privileged step, whose subject, group and Memberships are read from its own row; the audit redaction, the completion through the request guard's platform arm and the result row in one platform transaction ([ADR-0108](../../decisions/0108-privileged-audit-redaction.md)) |
| `AccountClosureOperatorOperations.BeginAsync` (an operator route in the platform scope, not a command) | Platform `platform.data_request.write`, `PlatformOperator` token | The per-act grant for `platform.closure.begin`; one closure, whose person and group are read from its own row; the person's fences, the judgment, the User's move to Closing and the request's to `fulfilling` and the result row in one platform transaction, then the fan-out, whose per-group acts the gate admits for the same operator and key ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7) |
| `AccountClosureOperatorOperations.FinalizeAsync` (an operator route in the platform scope, not a command) | Platform `platform.data_request.write`, `PlatformOperator` token | The per-act grant for `platform.closure.finalize`; one begun closure, whose person and group are read from its own row; under the person's User fence alone, the readiness of every served group, the audit redaction of every participant tenant and the sentinel tenant and the intent row in one platform transaction, then the identity provider's deletion of the account, then the User's move to Closed, the completion of every participant erasure and open closure of the person and the result row in a second ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7, [ADR-0108](../../decisions/0108-privileged-audit-redaction.md) § 8) |
| `FanOutClosureCommand` (a closure's per-group act, run by `ClosureFanOut` after Begin commits, never routed) | Platform `platform.data_request.write`, `PlatformOperator` source | The per-act grant for `identity.data_request.fan_out_closure`, asked of the gate once per participant group; the one operator act whose context names the group's organization ([ADR-0102](../../decisions/0102-production-tenant-onboarding.md) Amendment 2); creates or adopts the closing person's erasure of that group on the application role under the person's User fence ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7) |

Scope selection derives from immutable target Membership/validated declaration,
never a claimed scope string. Finite metadata alternatives count the exact five
scoped pairs, not merely three different strings. Canonical actor/provider
adoption supplies identity facts; it does not independently grant seed authority.

## Resource matrix

| Resource | read | write | delete | admin | Foundation defaults |
|---|:---:|:---:|:---:|:---:|---|
| `Membership` | – | – | – | Tenant + Organization | Exact Standard 19 v1 manifest; includes contained assignments |
| `Role` | – | – | – | Tenant | Tenant Admin alone; authoring stays tenant-wide |
| `MembershipProfile` | – | Tenant + Organization | – | – | Exact v1 manifest, bounded contextual fields |
| `Invitation` | – | – | – | Existing Tenant + Organization membership-admin | ADR-0093's exact invitation operations; no new assignable key |
| `FederationConnection` | – | – | – | Tenant `identity.federation.admin` | Registry v4; granted to no Role by registration; explicit Tenant Admin adoption only |
| `DataSubjectRequest` | – | – | – | Existing Tenant + Organization membership-admin | ADR-0106 § 4: the administrator's operations reuse the existing pairs; the subject's own operations carry no key. No assignable key is added; the operator's inspection and erasure completion take the non-assignable Platform keys above |

Empty cells mean no foundation key exists. Bootstrap/seed verification reads
do not invent directory/read keys; their exact owner/audit classification is
separate. P03-2 reuses the existing Tenant admin pairs for the directory and operations below;
new assignable definitions require their own approved finite manifest.

## Delegation and scope boundary

- Tenant-capability templates require NULL-org Membership. Organization-capability
  templates require non-NULL-org Membership, which supplies the exact branch.
- Eligible Tenant grants compose with that organization's grants. Another branch
  or a no-org Tenant check cannot consume an Organization grant. Tenant association
  for discovery is not administrative authority.
- Branch-scoped sessions use eligible Tenant grants for branch operations and
  explicitly declared tenant-wide reads, including the accepted directory.
  Tenant-wide writes require the explicit orgless native admission transition owned by
  P03-3; `app.scope` widens reads only. The [seed handoff](README.md#first-admin-and-seed-sequence)
  preserves Yoga admin's branch claim while using its declared NULL-org target.
- Org Admin cannot edit templates. Editing requires an eligible Tenant Admin
  binding and Tenant `identity.role.admin`; that capability is reserved to Tenant
  Admin and cannot be delegated to another built-in/Organization binding.
- Live writes cannot exceed the current delegation ceiling, self-escalate or
  remove the immutable kernel. The accepted authoring relation permits an eligible
  Tenant Admin with Tenant `identity.role.admin` to add an exact registered
  Organization pair only while holding that same key's Tenant pair. This is not
  evaluation equivalence; other-key, Organization-to-Tenant and unregistered-pair
  implications refuse.
- The two-pair admin kernel is deliberately smaller than the three-pair initial
  Tenant Admin bundle. P03-2 owns explicit audited grant adoption/removal outside
  that kernel. P03-3's exact v2 adoption adds only the approved new-key delta;
  ordinary warm seed preserves a valid adopted graph without restoring removed
  grants or acting as an upgrade writer.
- A per-act committed snapshot defines revocation: later admissions see the change;
  already admitted work is not retroactively cancelled. JWT/session/UI caching
  cannot establish that boundary. Native UI freshness and target transitions follow
  the [frontend contract](../../standards/07-frontend-architecture.md#native-entry-and-administration);
  [Phase 03](../../roadmap/phase-03-identity-admin.md) owns qualification and packet status.

## Live operation bindings

| Operation | Existing capability | Boundary |
|---|---|---|
| `ListMembershipsQuery` | Tenant `identity.membership.admin` | Exact protected policy with invocation-bound tenant-wide reads, six approved contextual fields and MembershipId continuation. Fresh committed authority is required for every act. Ordinary ReadWrite; MUST sensitive-read audit. |
| `GET /api/v1/identity/memberships` | Tenant `identity.membership.admin` | Declared tenant-wide administrative read; an eligible NULL-org Tenant Admin Membership can authorize it from a branch session. Organization grants cannot. The closed native `listMemberships` caller retains the same live page authority and MUST sensitive-read audit; native transport adds no authority. |
| `ChangeRoleGrantsCommand` | Eligible Tenant Admin and Tenant `identity.role.admin` | Orgless write, current delegation ceiling/kernel, expected Role row version; recheck actor/target authority after invariant-lock wait. Exact protected HTTP writer. |
| `AdoptRoleGrantManifestCommand` | Same admin gate | Exact first v2 delta, current concurrency/audit guards and monotonic adoption marker; historical v1, repeated and unknown adoption refuse. Adoption is never automatic; exact protected HTTP writer. |
| `GetMembershipDetailQuery` | Tenant or exact-current-Organization membership-admin | Only the matched Tenant clause may mint tenant-wide read authority. The Organization clause stays scoped; ordinary ReadWrite owner commits MUST audit before the bounded detail DTO. |
| `ReadRevokedMembershipForErasureQuery` | Tenant or exact-current-Organization `identity.membership.admin` | Both alternatives stay in the exact group. An ordinary ReadWrite owner commits the MUST audit before returning the revoked Membership's ID, status and revocation time. |
| `GetOwnMembershipProfileQuery` | Exact own Membership coverage | Separate `OwnMembershipRead` policy, Off and module-declared physically ReadOnly. Exact actor/current organization/Active Membership, no target selector and no NULL-org fallback; no administration or profile-write grant required. |
| `ReadMembershipReceiptQuery` | Tenant or exact-current-Organization membership-admin | Scoped ordinary ReadWrite; exact original retained Membership, fresh live disclosure checks and MUST read audit; no mutation replay or successor substitution. |
| `ReadMemberProfileReceiptQuery` | Same current membership-admin disclosure | Exact original Membership receipt; former profile-write eligibility is not required. Scoped ordinary ReadWrite and MUST read audit. |
| `ReadOwnMembershipProfileReceiptQuery` | Exact current actor-owned Membership coverage | `OwnMembershipRead`, Scoped ordinary ReadWrite and MUST read audit; original actor and exact nullable organization, no profile-write requirement or NULL-org fallback. |
| `ReadRoleReceiptQuery` | Tenant `identity.role.admin` | Exact original retained Role; Scoped ordinary ReadWrite and MUST read audit. Reads require neither orgless scope nor grant-change/adoption eligibility. |
| `SetMembershipProfileCommand` | Applicable membership-admin AND profile-write | Four exact Tenant/Organization conjunctions; Active target in the current write scope, expected Membership version, fresh post-lock checks and enabled PreferredLocale. MUST update; no read hatch. |
| `SetOwnMembershipProfileCommand` | Applicable profile-write and exact ownership | Tenant or exact-current-Organization profile pair plus the actor's exact Active current Membership. No supplied member/User selector or NULL-org fallback; same version/lifecycle/locale/MUST boundary. |
| `ChangeMembershipStatusCommand` | Applicable membership-admin | Exact write scope, expected version and current graph; reactivate checks User admission, status/administrator effects determine fences, and last-admin protection remains. MUST security event; Revoked is terminal. |
| `ReplaceMembershipRoleAssignmentsCommand` | Applicable membership-admin and whole-Role delegation | At most eight distinct compatible Role IDs; Active/Suspended target in exact write scope. Added Roles' whole current grants must fit the live ceiling under retained Role-root locks, with actual User/administrator fences, fresh graph/version/plan checks and MUST audit. |
| `ListOrganizationMembershipsQuery` | Tenant or exact-current-Organization membership-admin | Non-NULL current organization; both alternatives remain Scoped, with MUST sensitive-read audit before the bounded page. |
| `ListRolesQuery`, `GetRoleDetailQuery`, `GetPermissionRegistryQuery` | Tenant `identity.role.admin` | Scoped current configuration reads; no orgless mutation/adoption predicate. MUST sensitive-read audit before disclosure. |
| `GetOwnMembershipContextsQuery` | Current own Membership coverage | Off, physical ReadOnly; exact current Tenant navigation derives active branches only from fresh tenant-wide own coverage. Opaque continuation is actor/scope-bound. |
| `GetOwnCapabilitiesQuery` | Current own Membership coverage | Off, physical ReadOnly; exactly eleven advisory flags from current facts (the tenth, `canManageCustomFields`, is registry v3; the eleventh, `canManageFederation`, v4). False flags create no denial event and never authorize a later act. |

The historical v1 five-pair registry, eight templates and fixed initial seed
remain; the finite v2 registry adds three Tenancy pairs with separately admitted
first adoption. It changes no Identity template count or admin kernel.
Virtual Portal Public definitions are nonassignable and describe existing public
reads only; [Standard 19](../../standards/19-permissions.md) owns their exact set.
Default-deny HTTP and independent application checks consume fresh committed
policy facts. P03-9 retains Platform admission; a SystemActor UUID is no bypass.
`IdentityOperationPolicySource` classifies the six existing seed requests as
finite Seed operations, native session admission, the internal directory, two
orgless Role grant commands, the six Membership administration requests and
four Identity receipt reads above. Own-profile, own contexts, own-capability and
own-profile receipt reading have the separate coverage-only kind; the other
reads/writes are Protected. The fresh evaluator distinguishes coverage from capability and returns
bounded Membership/Role references only. All four Membership writers retain
Scoped read metadata and exact target write scope; a detail read witness never
authorizes their mutation. Protected HTTP replay independently admits current
original-target disclosure and never reuses the former mutation permission.
The [Standard 05 read authority contract](../../standards/05-database.md#operation-bound-read-authority)
owns immutable invocation/transaction scope and EF/RLS agreement.

## Verified Invitation Contract

**Accepted under [ADR-0093](../../decisions/0093-verified-invitation-acceptance-and-handoff.md);
runtime delivery and proof remain P03-4.** The
[API contract](../../standards/04-api-design.md#verified-invitation-transport)
owns exact method/path/body/response shapes. These bindings extend the closed
policy census; acceptance does not claim production subjects already exist.

| Application consumer | Capability / exact authority | Audit and boundary |
|---|---|---|
| `ListInvitationsQuery`, `GetInvitationQuery` | Applicable membership-admin, exact current tenant/nullable organization | MUST sensitive read; no verifier or raw link; no tenant-wide read widening |
| `ListInvitableRolesQuery` | Same current capability/scope and whole-Role ceiling | MUST sensitive read; delegable ID/key/scope/version summaries only, no role-admin or grant graph |
| `CreateInvitationCommand` | Applicable membership-admin and fresh whole pinned-Role delegation | MUST create; offer, generation 1, encrypted mail custody and identifier-only typed job staged atomically |
| `RevokeInvitationCommand` | Current exact-scope membership-admin withdrawal authority and exact Pending target/version; no offered-Role pin or grant-ceiling requirement | MUST update; Accepted/Revoked states remain terminal |
| `ReissueInvitationCommand` | Same capability, exact target/version, current delegation and unchanged Role pin | MUST update; protected keyed new generation/expiry invalidates old verifier; no raw-code response |
| `ReadInvitationReceiptQuery` | Fresh applicable membership-admin and original exact Invitation scope | MUST read; no mutation rerun, secret or successor substitution |
| `InspectInvitationQuery` | Exact native source, host/offer witness, Active bound actor and fresh current verified recipient | Off, physical ReadOnly; only the own matching Pending offer |
| `AcceptInvitationCommand` | Same exact entry, repeated fresh recipient evidence and current stored-inviter delegation | Two central MUST resource intents, Invitation plus designated Membership; one atomic ordinary ReadWrite owner |
| `GetOwnInvitationResultQuery` | Consumed digest, same Active actor and original current Active Membership | Off, physical ReadOnly; no email/inviter/Role/expiry revalidation, new grant or replacement Membership |

Applicable capability means eligible Tenant `identity.membership.admin` or the
exact current Organization pair. Tenant authority does not widen the selected
invitation write scope; orgless offers require explicit orgless context. One
compatible Role is pinned by version: Tenant Role iff organization is NULL,
Organization Role iff non-NULL. Its complete current grants must fit the current
inviter's ceiling, including only the established same-key Tenant-to-Organization
bridge. That bridge never permits a cross-scope Role assignment. Acceptance
reads the stored inviter from the locked offer on the same owner; it cannot
mint another actor's HTTP candidate or use a supplied arbitrary UserId.

Acceptance retains sorted exclusive invitee/inviter User fences before the
strongest actual Tenant mode, Role, Invitation and Membership locks. Shared
Tenant mode remains for nonadministrator effects; actual eligible Tenant Admin
effects require exclusive. Changed post-wait mode refuses 409 without upgrade.
The fresh global invitee check also covers unchanged Active `already_member`.
Suspended refuses without consumption; Revoked history receives a new successor.
The disposition is captured Invitation state. The unchanged Membership's row is
subject-only security evidence with no fabricated creation diff or new audit
metadata channel. Failed MUST durability rolls both roots back. A preflight
Accepted offer dispatches result read before mutation intents; a Pending race
loser records truthful failure and reconciles through a fresh result read.

Invitation entry is separate from the three global-self descriptors and ordinary
native scope. It grants no directory, AccountSite, general protected read/write,
Platform authority or session. Global bootstrap commits/disposes before tenant
work and remains opt-in. Membership success still requires ordinary explicit
session admission. Private SMTP source custody/job execution is finite trusted
infrastructure admission, not a human permission or SystemActor bypass; Standard
05 and the module specification own its exact source/lease consumers.

## Subject data request bindings

**Accepted under
[ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) § 3–§ 4
and [ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) §
4, § 5, § 7.** No assignable key is added and the grant union's bytes do not change. The
subject's live-session operations use the key-less `OwnDataRequest` kind (an Active
Membership in exactly the announced group; operation ids under
`identity.data_request.`); the administrator's are Protected on the existing
`[identity.membership.admin at Tenant, at Organization]` alternatives. Every operation
is confined to the announced group, and a request of another group, person or tenant is
absent (`not_found`). The [audit matrix](audit.md#data-request-bindings) owns the
classifications.

| Application consumer | Capability / exact authority | Boundary |
|---|---|---|
| `CreateOwnDataExportCommand` | `OwnDataRequest` | The subject files for themselves under their exclusive User fence and the shared tenant fence; one active export per subject and group |
| `CreateOwnDataErasureCommand` | `OwnDataRequest` | As the export, one active erasure per subject and group; `scheduled`, its job due when the 24-hour window ends; refused while the subject is the tenant's only eligible tenant-wide administrator (tenant-wide group) or a hold applies |
| `CreateOwnAccountClosureCommand` | `OwnDataRequest` | The person alone files the global account closure from the session's group, its originating group; one active closure per subject and group; `scheduled` with its execution time 24 hours later and no job; refused while a hold applies, never for the last administrator (its Begin judges that). No administrator operation files, lists, reads or cancels a closure, and no Platform permission is involved |
| `ListOwnDataRequestsQuery`, `GetOwnDataRequestQuery`, `ReadOwnDataRequestReceiptQuery` | `OwnDataRequest` | Only requests about the actor, in the group; Off |
| `CancelOwnDataRequestCommand` | `OwnDataRequest` | The subject cancels a request about them, whoever filed it, with `If-Match`: an export while requested, an erasure before its execution time, a closure until its Begin commits |
| `RevokeOwnDataExportCommand` | `OwnDataRequest` | The subject revokes an unexpired artifact of a request about them, including one an administrator filed |
| `MintOwnDataExportTicketCommand`, `ReadOwnDataExportChunkCommand`, `ReadOwnDataExportChunkBatchCommand` | `OwnDataRequest` and the session binding | Subject only; the ticket binds the credential of the session that minted it. An administrator never gets a ticket or content |
| `CreateDataExportForSubjectCommand` | Applicable membership-admin covering the group | For the person who holds or held the named Membership of any status in the group; never for oneself; a Tenant holder files in the announced group, an Organization holder only in their organization's |
| `CreateDataErasureForSubjectCommand` | Same | Only for a person whose named Membership in the group is Revoked and who holds no Active or Suspended one there (`subject_membership_current` otherwise): its own target authorization, since membership administration refuses a Revoked target; never for oneself |
| `ListDataRequestsQuery`, `GetDataRequestQuery`, `ReadDataRequestReceiptQuery` | Same | The group's exports and erasures, status and counts only, never a closure; MUST sensitive read |
| `CancelDataRequestCommand`, `RevokeDataExportCommand` | Same, and the actor filed the request | Another administrator reads the request but cannot cancel it or revoke its artifact |

**Retained own-scope entry
([ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) § 4, §
9).** Eleven further key-less operations use the `OwnDataRequestEntry` kind, plus the
receipt read of its five keyed ones. No Membership admits them: each is admitted only by
a live `OwnDataRequestScopeWitness` that the one HTTP source,
`OwnDataRequestSubjectSource`, minted for its exact invocation after
`fn_identity_own_data_request_scopes` proved the group for the verified subject on the
real host, under the `HostAndOwnDataRequestScope` origin, which reaches no other kind.
So a Suspended person, a person whose Membership is Revoked and a group where only a
request survives are served, and a Closing, Closed or unknown binding, the system actor
and a person with no retained group are not. The selector-free native session source is
required; a tenant or organization selector header is refused. On an organization host
the group is that organization's or none. No operation of any other kind is reachable
under this origin, and no retained operation under any other.

| Application consumer | Capability / exact authority | Boundary |
|---|---|---|
| `ListRetainedDataRequestScopesQuery` | `OwnDataRequestEntry` (List) | The subject's retained groups on the real host, at most twenty per page; physically read-only; Off |
| `ReadRetainedDataRequestScopeLabelQuery` | `OwnDataRequestEntry` (ScopeLabel) | Only the group the definer proved, under the active witness on its ReadWrite owner. Tenancy projects its display name alone. MUST sensitive read |
| `ListRetainedDataRequestsQuery` | `OwnDataRequestEntry` (Read) | Only requests about the actor, in the one selected group; physically read-only; Off |
| `CreateRetainedDataExportCommand` | `OwnDataRequestEntry` (Create) | As `CreateOwnDataExportCommand`, in the selected group; a Revoked tombstone counts as a Membership; keyed, 202 without `Location` |
| `CreateRetainedDataErasureCommand` | `OwnDataRequestEntry` (Create) | As `CreateOwnDataErasureCommand`, in the selected group; the path of a Suspended person and of one whose Membership is Revoked; keyed, 202 without `Location` |
| `CreateRetainedAccountClosureCommand` | `OwnDataRequestEntry` (Create) | As `CreateOwnAccountClosureCommand`, from the selected group as the originating group; the path of a Suspended person and of one whose Membership is Revoked; keyed, 202 without `Location` |
| `CancelRetainedDataRequestCommand` | `OwnDataRequestEntry` (Cancel) | As `CancelOwnDataRequestCommand`, in the selected group, with `If-Match`; keyed |
| `RevokeRetainedDataExportCommand` | `OwnDataRequestEntry` (Revoke) | As `RevokeOwnDataExportCommand`, in the selected group, with the artifact version in `If-Match`; keyed |
| `MintRetainedDataExportTicketCommand`, `ReadRetainedDataExportChunkCommand`, `ReadRetainedDataExportChunkBatchCommand` | `OwnDataRequestEntry` (Ticket, Chunk) and the retained session binding | Subject only; the ticket binds the retained-entry credential under its own domain and is never honoured on the live path, nor a live ticket here |
| `ReadRetainedDataRequestReceiptQuery` | `OwnDataRequestEntry` (the keyed purpose's witness) | Disclosure of the original request a keyed replay names; Off |

## Proof ownership

P03-1 Step 4 proves actual command metadata, the nonempty five-pair registry,
finite grants, assignment guards, disabled new-key additions, fixed drift refusal
and complete no-write rerun. Missing production subjects fail rather than leaving
an empty population. Organization Learner has own-studio positive and other-studio
denied controls. P03-2 adds live HTTP/application default-deny, freshness,
delegation and pre-disclosure audit controls. The phase Status block owns
source-bound qualification; this matrix is not a test receipt.

## Bounded administration contract

**Accepted under [ADR-0078](../../decisions/0078-native-session-scope-and-self-entry.md)
and [ADR-0079](../../decisions/0079-bounded-identity-administration.md).**
The live table above names the application bindings. Closed administration
HTTP/SDK carriers share these policies; the six Identity/Tenancy receipt reads
support current-authority protected replay. The
[phase Status block](../../roadmap/phase-03-identity-admin.md) owns remaining
transport qualification and review.
[Standard 19](../../standards/19-permissions.md#bounded-administration-and-version-2-adoption)
owns exact scoped pairs, release adoption and finite compiled policy combinations.
An applicable pair means the declared eligible Tenant alternative or exact-current-
Organization alternative; another branch contributes nothing. Every actual act
rechecks current capability and target facts. The table adds no blanket role-name
grant or SQL/EF write widening.

| Operation family | Capability and target boundary |
|---|---|
| Own binding/bootstrap/global contexts | Exact native source and verified provider subject; no Tenant capability. Only opt-in bounded creation; no Membership or tenant-session grant. |
| Context selection/admission | Own current coverage/lifecycle and real host ceiling; no administration key. Initial selection/explicit switch commits MUST admission. Refresh preserves original scope and separately checks the new token/association and AccountSite; it does not repeat the admission event. |
| Tenant member directory | Tenant membership-admin; declared tenant-wide read witness, no write hatch. |
| Organization member directory | Applicable membership-admin and non-NULL current organization; exact branch SQL/EF even for the Tenant alternative. |
| Member detail | Applicable membership-admin; only its explicitly declared Tenant read alternative may widen reads. |
| Other member profile | Applicable profile-write AND membership-admin; exact target write scope. |
| Membership status/assignments | Applicable membership-admin; actual User/lifecycle/last-admin and whole-Role delegation/fence checks remain mandatory. |
| Own profile | Read exact actor-owned current Membership Off; write needs applicable profile-write, exact actor and write scope. |
| Role/permission registry reads | Tenant role-admin with no orgless condition on reads. Registry v2 returned eight assignable scoped pairs. Custom-field administration (v3) and [federation administration](#tenant-federation-key-registry-v4) bring the v4 total to ten. |
| Role grant edit | Current eligible Tenant Admin with both kernel pairs, Tenant role-admin and orgless context; current delegation ceiling and protected kernel. |
| First v2 adoption | Same eligible actor/scope and exact approved release/target/version; only the three-new-key exception and monotonic marker in Standard 19. |
| Protected receipt read | Fresh original-target disclosure policy, exact actor/scope/self predicate and MUST read audit; no original mutation replay or successor substitution. |

The no-store, Off own-capability response contains exactly these advisory flags;
it has no ETag or grants. Each flag presupposes current User/coverage/lifecycle.
False previews create no denial event, and true previews authorize no mutation.

| Flag | Prerequisite from the operation table |
|---|---|
| `canReadTenantMembers` | Tenant member-directory capability |
| `canReadOrganizationMembers` | Current-branch directory capability, including its non-NULL-org condition |
| `canWriteMemberProfiles` | Applicable profile-write AND membership-admin; target scope checked separately |
| `canManageMemberships` | Applicable membership-admin; transition/delegation checked for each actual target |
| `canReadRoles` | Role-read capability |
| `canChangeRoleGrants` | Eligible Tenant Admin/role-admin and orgless write prerequisites |
| `canAdoptRoleRelease` | Same prerequisites; selected built-in key/release marker independently controls the action |
| `canWriteOwnProfile` | Applicable profile-write and exact actor-owned current Membership |
| `canManageOrganizations` | Tenant `tenancy.organization.admin` and orgless context |
| `canManageCustomFields` | Tenant `customization.custom_field.admin` and orgless context |
| `canManageFederation` | Tenant `identity.federation.admin` and orgless context |

Per-pair `canGrant` previews describe additions within the current ceiling and
explicit same-key Tenant-to-Organization bridge. False does not prevent removing
an existing nonkernel grant. Protected resource DTO ETags do not validate these
separate current previews. Native transport admits only the joint package's exact
operations; neither capability flags nor the permission registry creates a generic
proxy, Server Action or browser credential.

## Membership custom values

[ADR-0095](../../decisions/0095-revision-pinned-membership-custom-fields.md)
uses distinct own and administrator PATCH requests. Existing scoped
`identity.membership_profile.write` grants and their exact self/admin target
predicates govern writes; own-Membership read alone grants no mutation. Current
consent and exact definition eligibility are independently checked. No global
profile or cross-organization authority follows. The own/admin API/native
consumers are implemented; Phase 03 owns source-bound qualification.

## Tenant federation key (registry v4)

[ADR-0099](../../decisions/0099-confined-tenant-federation.md) adds exactly one
Tenant-scope assignable key, `identity.federation.admin`, as registry release v4.
[Standard 19](../../standards/19-permissions.md#federation-and-version-4-adoption)
owns the release, fingerprint and adoption rules; this matrix adds no second copy.

| Key | Scope | Registered by | Delta | Adoption |
|---|---|---|---|---|
| `identity.federation.admin` | Tenant only | `IdentityOperationPolicySource`, Assignable, from SharedKernel `FederationPermissions` | v3 → v4: this one pair | Built-in orgless Tenant Admin at exact v3, explicitly; seed admins walk v1→v2→v3→v4 in order |

No Organization counterpart, template change or automatic grant exists, and warm
seed and startup never restore or expand it.

### Federation operation bindings (P03-8 Step 2)

Every federation operation is Protected on Tenant `identity.federation.admin` with
orgless writes, so a branch context contributes nothing and an Organization Admin is
refused. The exact policy ids and request types are listed once in
[Standard 19](../../standards/19-permissions.md#federation-operation-authority).

| Resource | Operations | Permission | HTTP |
|---|---|---|---|
| `FederationConnection` | read; configure, rotate secret, rename, test start, disable, delete (Begin); resume; apply (Complete, no route); reconcile (no route); enable; activate; test record | Tenant `identity.federation.admin`, orgless | `/api/v1/identity/federation` and its action resources; `If-Match`, no `Idempotency-Key` |
| Public sign-in option | read | virtual Tenant `identity.public_sign_in.read` (not assignable) | anonymous `GET`/`HEAD /api/v1/public/sign-in` |

The [phase Status](../../roadmap/phase-03-identity-admin.md) owns delivery and
qualification state.

