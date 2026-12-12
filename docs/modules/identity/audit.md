# Identity — Audit Coverage Matrix

**Status: Global/contextual seed writers, internal directory and finite Role grant acts implemented.** Current qualification
and review state lives in the [phase Status block](../../roadmap/phase-03-identity-admin.md).
The User off-path catalogue, contextual requests and persistence exist.
Derived from jointly Accepted [ADR-0072](../../decisions/0072-application-owned-identity-bootstrap.md),
[ADR-0073](../../decisions/0073-scoped-membership-and-identity-data-foundation.md)
and jointly Accepted [ADR-0076](../../decisions/0076-live-scoped-authorization.md) /
[ADR-0077](../../decisions/0077-trusted-authorization-evidence.md), with
[Standard 18](../../standards/18-audit-coverage.md). Part of the [module spec](README.md).
The internal fixed-seed prerequisite boundary derives from
[ADR-0080](../../decisions/0080-fixed-seed-prerequisite-read-scope.md); new
qualification remains in the phase Status block.
The distinct internal fixed-origin completion purpose derives from Accepted
[ADR-0081](../../decisions/0081-fixed-seed-completion-before-origin-adoption.md).

The baseline MUST floor applies. `IdentityAuditCatalogSource` declares
actual operations: catalogue-to-matrix coverage is total. Audit slugs are not
additional permission keys. The internal `ListMembershipsQuery` has a real MUST
catalogue entry, ordinary ReadWrite adapter and declared HTTP admission.
The two grant commands have real MUST catalogue entries and contained Role diffs.
Membership detail, both profile writers, status and assignment replacement have
actual typed MUST bindings; exact own-profile reading is separately registered Off.
`(off-path)` marks a central event without a MediatR request.
Catalogue → matrix remains total; the reverse request join applies only when
the request exists, and off-path events register by slug when their writer lands.

| Resource | Operation | Class | Why |
|---|---|---|---|
| User/global immutable subject | `identity.user.create` `(off-path)` | **MUST** (`security-event`) | ADR-0072's confined creation/adoption owner and central non-success reconciliation; success shares the User transaction. Exact global witness, source and retention contract stays there. |
| Role including grants | `identity.role.initialize` | **MUST** (`security-event`) | `InitializeSeedRole` and the operator's `OperatorInitializeRoleCommand` share this slug; one Role transaction, with contained grants. |
| Membership including Profile/Assignments | `identity.membership.create_first_seed_admin` | **MUST** (`security-event`) | `CreateFirstSeedAdminMembership`; one Membership transaction. |
| Membership including Profile/Assignments | `identity.membership.create_seed` | **MUST** (`security-event`) | `CreateSeedMembership`; one Membership transaction. |
| Membership including Profile/Assignments | `identity.membership.create_first_admin` | **MUST** (`security-event`) | `OperatorCreateFirstAdminCommand`, the operator's production first administrator ([ADR-0102](../../decisions/0102-production-tenant-onboarding.md)); one Membership transaction on the operator source, `metadata.operator` and the reason slug on the row, refused once the tenant has had any member. |
| Membership including Profile/Assignments | `identity.membership.recover_admin` | **MUST** (`security-event`) | `OperatorRecoverAdminCommand`, the operator's replacement administrator for a tenant with none active; one Membership transaction on the operator source, refused while any administrator is active. |
| MembershipProfile, captured under Membership | `identity.membership_profile.set_seed_profile` | **MUST** (`update`) | `SetSeedMembershipProfile`; same Membership transaction. The slug matches the gated sub-resource while the row's subject remains its owning aggregate. |
| Identity authority | `identity.authority.rebind_attempt` `(off-path)` | **MUST** (`security-event`) | The controlled issuer rebind's intent row ([ADR-0104](../../decisions/0104-controlled-issuer-rebind.md)): committed on the offline tool's own short transaction, by the confined `learnstack_identity_rebind` role, before the main transaction begins, so an aborted attempt is on record. Platform sentinel tenant, outcome `indeterminate`, no actor, `metadata.operator` with the ticket. Written through the witness-bound `WriteIdentityRebindIntentAsync`, never the pipeline. |
| Identity authority | `identity.authority.rebind` `(off-path)` | **MUST** (`security-event`) | The rebind's result row: written on the same transaction as the one-column issuer change, so it commits with the change or not at all, and a forced audit failure rolls the change back. Outcome `success`; the old and new issuer are in `before_state` and `after_state`, and `metadata` holds the operator attribution and the continuity counts, with no subject. Written through the witness-bound `WriteIdentityRebindResultAsync`. |
| Authorization decision | `identity.authorization.deny` `(off-path)` | **MUST** (`security-event`) | Central HTTP/application/resource denial owner; one decided invocation event, separate from ordinary plural resource intents. No tenant override or host suppression budget. |
| Membership directory | `identity.membership.list` | **MUST** (`read-sensitive`) | Internal `ListMembershipsQuery` under existing Tenant `identity.membership.admin`; ordinary ReadWrite owner commits its row before disclosure. No HTTP activation follows from its catalogue entry. |
| Role including grants | `identity.role.change_grants` | **MUST** (`security-event`) | `ChangeRoleGrantsCommand`; one Role root and contained grant diff, expected row version and fresh post-lock authority recheck; success/audit share the transaction. |
| Role including grants | `identity.role.adopt_manifest` | **MUST** (`security-event`) | `AdoptRoleGrantManifestCommand`; exact first v2 delta, one Role root and contained marker/grant capture; historical v1/repeated adoption refuses, with no automatic registry/seed upgrade. |
| Current-branch Membership directory | `identity.membership.list_organization` | **MUST** (`read-sensitive`) | Exact branch-scoped member list under an admitted Tenant-or-Organization alternative; no Tenant read hatch on this endpoint. |
| Membership detail | `identity.membership.read` | **MUST** (`read-sensitive`) | `GetMembershipDetailQuery`; ordinary ReadWrite owner commits before contextual profile/assignment disclosure. Only the matched Tenant clause may widen reads; Organization admission stays scoped. |
| Revoked Membership erasure target | `identity.membership.read_erasure_target` | **MUST** (`read-sensitive`) | `ReadRevokedMembershipForErasureQuery` rechecks live Membership administration in the exact group. It designates the revoked Membership and commits audit before returning its ID, status and revocation time. |
| MembershipProfile, captured under Membership | `identity.membership_profile.write` | **MUST** (`update`) | Separate `SetMembershipProfileCommand` and `SetOwnMembershipProfileCommand` bindings share this slug. Exact Active target, contextual fields and expected version; one Membership root, with contained profile capture on the business transaction. |
| Membership including assignments | `identity.membership.replace_role_assignments` | **MUST** (`security-event`) | `ReplaceMembershipRoleAssignmentsCommand`; current Role graph/whole-grant delegation, expected version and ordered fences; retained children and actual contained diffs share the transaction. |
| Membership lifecycle | `identity.membership.change_status` | **MUST** (`security-event`) | `ChangeMembershipStatusCommand`; suspend/reactivate/revoke with fresh authority, actual User admission, exact scope and last-admin guards; Revoked is terminal. |
| Membership context admission | `identity.membership.admit_session_scope` | **MUST** (`security-event`) | `AdmitNativeSessionScopeCommand`; initial context selection/explicit switch under the native source. The ordinary ReadWrite owner commits before its association witness. Prefer the exact branch Membership when present, otherwise the covering tenant-wide Membership; designate that actual resource. This event proves API admission, not browser cookie delivery. |
| Role summaries | `identity.role.list` | **MUST** (`read-sensitive`) | Current Role-read admission before finite template disclosure. |
| Role detail | `identity.role.read` | **MUST** (`read-sensitive`) | Current Role-read admission before grants/release-marker disclosure. |
| Permission registry and release choices | `identity.role.list_permissions` | **MUST** (`read-sensitive`) | Tenant role-admin admits the exact finite registry/release configuration, separately from own-capability hints. |
| Original Membership outcome | `identity.membership.read_receipt` | **MUST** (`read-sensitive`) | Current original-target disclosure authority before stored successful bytes; terminal target facts only for this receipt. |
| Original MembershipProfile outcome | `identity.membership_profile.read_receipt` | **MUST** (`read-sensitive`) | Exact stored original Membership and self/admin predicate; no later successor substitution. |
| Original Role outcome | `identity.role.read_receipt` | **MUST** (`read-sensitive`) | Fresh Role receipt disclosure admission; does not reexecute grant/adoption mutation. |

## Invitation bindings

The P03-4 contract derives from
[ADR-0093](../../decisions/0093-verified-invitation-acceptance-and-handoff.md).
Invitation consumers and the four email job roots have actual policy and
catalogue registrations; inspection and own-result navigation are explicit Off.
The [phase Status](../../roadmap/phase-03-identity-admin.md) owns delivery.

| Resource | Operation | Class | Why |
|---|---|---|---|
| Invitation | `identity.invitation.create` | **MUST** (`security-event`) | `CreateInvitationCommand`; offer, generation-1 verifier, encrypted envelope and identifier-only job share the ordinary business transaction and required audit. |
| Invitation | `identity.invitation.reissue` | **MUST** (`security-event`) | `ReissueInvitationCommand`; new generation/token/envelope/job with current TTL; former verifier invalidates atomically, without raw secret replay. |
| Invitation | `identity.invitation.revoke` | **MUST** (`security-event`) | `RevokeInvitationCommand`; terminal withdrawal; later Prepare refuses obsolete work, while already-prepared email may still arrive with an invalid link. The erasure job's roots (`RunTenantDataErasureCommand` / `RunOrganizationDataErasureCommand`) share the slug for the pending offers the erased person issued, with that person as the Invitation's actor and the job as the row's; the first offer is the designated subject and the others travel in `changes`, which the 256 KiB payload cap elides above a few hundred offers (about 700 measured); the offers' own rows, `Revoked` with their revoker and time, are then the record of which were withdrawn. The erasure's roots write this row on every run, a recorded no-op, a blocked run and a run with nothing of this type to change included; such a row has no subject (`entity_id` NULL), and what happened is read from the run's `identity.data_request.fulfill_erasure` row. |
| Invitation | `identity.invitation.accept` | **MUST** (`security-event`) | `AcceptInvitationCommand`; central capture includes accepted actor, original Membership and `acceptanceDisposition`. The row shares the grant transaction. |
| Original Membership outcome | `identity.membership.admit_invitation` | **MUST** (`security-event`) | Second central intent on acceptance. New Membership includes tracked children; `already_member` identifies the unchanged original Membership with a subject-only row, no fabricated change or arbitrary handler metadata. |
| Invitation preparation | `identity.invitation.prepare_email` | **MUST** (`security-event`) | `PrepareTenantInvitationEmailCommand` / `PrepareOrganizationInvitationEmailCommand`; ordinary module-owned preparation records the exact current-generation submission intent before the external stage. The current inviter must be Active. An obsolete plan is a terminal business refusal. An unavailable eligibility read is retryable. No SMTP socket is opened inside its business transaction. |
| Data export fulfilment | `identity.data_request.fulfill_export` | **MUST** (`security-event`) | `RunTenantDataExportCommand` and `RunOrganizationDataExportCommand` write one row about the `DataSubjectRequest` on the job's transaction. The request moves through `fulfilling` to `completed`, `failed` for `export_too_large`, or `blocked` for `blocked_hold`. [ADR-0111](../../decisions/0111-closure-job-eligibility-and-erasure-receipts.md) cancels a still-requested export of a confirmed Closing or Closed subject directly. This successful cancellation records the request, job and system actor. The storage intent below records no change. A missing or already terminal request, including one previously cancelled, writes a recorded no-op. [ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) · [ADR-0109](../../decisions/0109-subject-data-request-scope-and-recovery.md) |
| Data export storage | `identity.data_export.store` | **MUST** (`security-event`) | Both roots also write this row. On publication the artifact store designates the new `DataExportArtifact`. An earlier artifact revoked in the same run travels in its `changes`. On cancellation the successful storage row has the same job ID and null `entity_id`, `before_state`, `after_state` and `changes`. Success alone does not show publication. No chunk enters the audit record. |
| Data erasure fulfilment | `identity.data_request.fulfill_erasure` | **MUST** (`security-event`) | `RunTenantDataErasureCommand` / `RunOrganizationDataErasureCommand` ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 5); one row about the erasure request, written on the job's transaction with `scheduled → fulfilling → awaiting_privileged_step` (or `blocked` with its refusal). An export request the erasure cancelled travels in its `changes`. A missing, cancelled or ended request writes the row as a recorded no-op with no subject. |
| Membership including Profile/Assignments | `identity.membership.erase` | **MUST** (`security-event`) | Same two roots, second intent: the Memberships of the request's frozen snapshot lose their role assignments and profile values and become the Revoked tombstone, by the system actor under the erasure witness. The first Membership changed is the designated subject; the others travel in `changes`. An earlier-revoked tombstone's own row is not stamped (the contextual guard admits no UPDATE of it), so its cleared profile and removed assignments are on this row only. The erasure's roots write this row on every run, a recorded no-op, a blocked run and a run with nothing of this type to change included; such a row has no subject (`entity_id` NULL), and what happened is read from the run's `identity.data_request.fulfill_erasure` row. |
| Data export purge | `identity.data_export.purge` | **MUST** (`delete`) | `PurgeTenantDataExportCommand` / `PurgeOrganizationDataExportCommand`, scheduled at the artifact's expiry; deletes the chunks and records the artifact `purged`. An already revoked or purged artifact is a recorded no-op. |
| Invitation submission outcome | `identity.invitation.email_submission` | **MUST** (`security-event`) | `FinalizeTenantInvitationEmailCommand` / `FinalizeOrganizationInvitationEmailCommand`; ordinary owner applies validated durable provider evidence to the exact Invitation. SMTP acceptance is submission only; ambiguous outcomes remain uncertain and retain occupancy. No private audit INSERT or provider receipt substitutes for this row. |
| Invitation directory | `identity.invitation.list` | **MUST** (`read-sensitive`) | Administrative bounded offer list under current exact-scope authority before other-person disclosure. |
| Invitation detail/status | `identity.invitation.read` | **MUST** (`read-sensitive`) | Administrative detail and bounded normalized current-generation submission evidence, through the owning port; no encrypted body, raw link or another envelope is disclosed. |
| Delegable Role summaries | `identity.invitation.list_invitable_roles` | **MUST** (`read-sensitive`) | Exact delegation-limited ID/key/scope/version choices; no general Role/registry authority is inferred. |
| Original Invitation outcome | `identity.invitation.read_receipt` | **MUST** (`read-sensitive`) | Fresh current original-target disclosure admission before protected replay; retained bytes contain no recipient credential/link. |

`InspectInvitationQuery` and `GetOwnInvitationResultQuery` are explicit
Off registrations, not `OperationClass` values or mutation rows. Pending
inspection performs fresh verified UserInfo; accepted-result recovery checks the
same Active actor, consumed verifier and original Active Membership, without
Pending-only email/expiry/Role/inviter checks. Already Accepted is routed to Off
before declaring mutation intents. A Pending mutation that sees Accepted after a
race returns conflict with truthful failed-attempt evidence, never another
successful acceptance row. No provider attempt receipt or UI poll declares a
successful Membership mutation.

## Data request bindings

The live-session request API of
[ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) § 13 and
[ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 4.
Every creation, cancellation and revocation is a MUST row about its aggregate on the
business transaction. An administrator's read of the group's requests and every ticket
mint and chunk read are MUST `read-sensitive` rows written before the disclosure
commits, so an audit row that cannot be written refuses the disclosure
(`audit_unavailable`). The subject's own list, receipt and replay-receipt reads
(`ListOwnDataRequestsQuery`, `GetOwnDataRequestQuery`, `ReadOwnDataRequestReceiptQuery`)
are explicit Off registrations, as the other own reads are.

| Resource | Operation | Class | Why |
|---|---|---|---|
| DataSubjectRequest | `identity.data_request.create_export` | **MUST** (`create`) | `CreateOwnDataExportCommand` (the subject) and `CreateDataExportForSubjectCommand` (an administrator) share this slug; one row about the new request with its frozen Membership snapshot, on the transaction that also submits its export job. A refused creation (`request_already_active`, `blocked_hold`, `subject_not_admitted`, and for an administrator `subject_export_available`) writes the row with its refusal and stores nothing. |
| DataSubjectRequest | `identity.data_request.create_erasure` | **MUST** (`create`) | `CreateOwnDataErasureCommand` (the subject) and `CreateDataErasureForSubjectCommand` (an administrator, only for a Membership already Revoked) share this slug; one row about the new `scheduled` request with its frozen Membership snapshot and execution time, on the transaction that also schedules its erasure job for that time. A refused creation (`request_already_active`, `blocked_last_administrator`, `blocked_hold`, `subject_not_admitted`, and for an administrator `subject_membership_current`) writes the row with its refusal and stores nothing. |
| DataSubjectRequest | `identity.data_request.create_closure` | **MUST** (`create`) | `CreateOwnAccountClosureCommand`: the person alone files the closure of their account from the session's group, its originating group ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7); no administrator operation names the slug. One row about the new `scheduled` closure with its frozen Membership snapshot and execution time, under the subject's User fence and the shared tenant fence; no job is submitted, because the closure is executed by the operator's Begin. A refused creation (`request_already_active`, `blocked_hold`, `subject_not_admitted`) writes the row with its refusal and stores nothing; it is never refused for the last administrator, which is the Begin's check. The Begin and Finalize acts write their own off-path rows under the platform sentinel tenant, not under this slug. |
| DataSubjectRequest | `identity.data_request.fan_out_closure` | **MUST** (`security-event`) | `FanOutClosureCommand`, a closure's per-group operator act ([ADR-0107](../../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7, [ADR-0102](../../decisions/0102-production-tenant-onboarding.md) Amendment 2): one row in the participant tenant, under the group's own announcement, with the operator in `metadata.operator` and reason `closure_fan_out`, about the group's fan-out erasure it created (born `fulfilling`, the system actor's, its job enqueued on the same transaction) or the erasure it adopted or waits for. A person's or an administrator's erasure still in its window that the fan-out cancelled and replaced travels in that row's `changes`. A refused group (`not_found` for a group that no longer allows ordinary work, `subject_not_admitted`, `request_already_active`, `dependency_unavailable`) writes the row with its refusal and no subject. A group whose fan-out erasure its closure's Finalize already completed (a Begin repeated across that commit) is adopted with nothing designated, so its row names no request and no person. These per-tenant rows are the closure's "recorded against every affected tenant" evidence; Begin and Finalize write theirs under the platform sentinel tenant. |
| DataSubjectRequest | `identity.data_request.cancel` | **MUST** (`update`) | `CancelOwnDataRequestCommand` and `CancelDataRequestCommand`; `requested → cancelled` for an export, `scheduled → cancelled` for an erasure before its execution time and for the subject's closure until its Begin commits, under the shared tenant fence with the expected version. |
| DataExportArtifact | `identity.data_export.revoke` | **MUST** (`delete`) | `RevokeOwnDataExportCommand` and `RevokeDataExportCommand`; the unexpired artifact becomes `revoked` and its chunks are deleted in the same transaction. Ciphertext is never tracked. Erasure jobs and `FanOutClosureCommand` use the same operation when withdrawing an artifact. An expired artifact is recorded as `purged`. The erasure and fan-out operations record an audit attempt on each invocation. An attempt without an artifact change has no artifact identifier. |
| DataExportTicket | `identity.data_export.mint_ticket` | **MUST** (`read-sensitive`) | `MintOwnDataExportTicketCommand`; one row about the new ticket. Its digest and session-binding digest are `[PiiSensitive]` and redacted in the capture; the ticket itself exists only in the response. |
| DataExportTicket | `identity.data_export.read_chunk` | **MUST** (`read-sensitive`) | `ReadOwnDataExportChunkCommand` and `ReadOwnDataExportChunkBatchCommand`. One row per read about its ticket. A final read records consumption on the same transaction. No plaintext, ciphertext or ticket enters the row. |
| Data request directory | `identity.data_request.list` | **MUST** (`read-sensitive`) | `ListDataRequestsQuery`: the group's export and erasure requests, status and counts only, never a closure. |
| DataSubjectRequest | `identity.data_request.read_scope_label` | **MUST** (`read-sensitive`) | `ReadRetainedDataRequestScopeLabelQuery` records the admitted group read before disclosing a display name or null. Neither name nor label content enters the audit. |
| DataSubjectRequest | `identity.data_request.read` | **MUST** (`read-sensitive`) | `GetDataRequestQuery`: an administrator's read of another person's request (ADR-0106 § 13), status and counts only. |
| Original DataSubjectRequest outcome | `identity.data_request.read_receipt` | **MUST** (`read-sensitive`) | `ReadDataRequestReceiptQuery`: fresh disclosure admission of the original request before an administrator's keyed replay; never reruns the mutation. |

### Retained own-scope entry

The retained own-scope native entry of
[ADR-0106](../../decisions/0106-subject-data-requests-authority-and-status.md) § 9
shares the live path's operation names for creations, cancellation,
revocation, ticket mint and chunk reads
(`CreateRetainedDataExportCommand` → `identity.data_request.create_export`,
`CreateRetainedDataErasureCommand` → `identity.data_request.create_erasure`,
`CreateRetainedAccountClosureCommand` → `identity.data_request.create_closure`,
`CancelRetainedDataRequestCommand` → `identity.data_request.cancel`,
`RevokeRetainedDataExportCommand` → `identity.data_export.revoke`,
`MintRetainedDataExportTicketCommand` → `identity.data_export.mint_ticket`,
`ReadRetainedDataExportChunkCommand` and `ReadRetainedDataExportChunkBatchCommand` → `identity.data_export.read_chunk`), each MUST
with the same class, on the transaction of the group the witness proved. Its group
discovery, its group's request list and its replay-receipt read
(`ListRetainedDataRequestScopesQuery`, `ListRetainedDataRequestsQuery`,
`ReadRetainedDataRequestReceiptQuery`) are explicit Off registrations, as the subject's
own live reads are. The transport provenance of each row is the retained entry's own:
`HttpAuthorizationTransportSource` captures it only while the request's
`OwnDataRequestSubjectSource` is current for the invocation's actor and group.

`AcceptInvitationCommandHandler` is the only added two-root exception: central
plural MUST intents for Invitation and the actual Membership share one ordinary
unit of work. No User/provider transaction joins it. A missing required row or
failed audit rolls back the whole grant/consumption outcome. Raw email, token,
verifier, ciphertext and SMTP response/exception text never enter audit values;
redacted properties remain present to preserve that a change occurred. Typed
closed provider outcomes and subject references are evidence, not free metadata.
Provider claim/complete functions retain immutable operational receipts; the
common audit composer remains the only audit owner.

**Explicit Off reads.** Contextual seed verification request types are registered
Off before use; they inspect only the exact bounded declared seed facts, with no
directory/provider profile. Ordinary existing-binding lookups create no mutation
intent under ADR-0072. Off request registration is separate from MUST operation
rows; no Off value is presented as an `OperationClass` or a MUST audit slug.
`GetOwnMembershipProfileQuery` is registered Off and declared physically ReadOnly
by Identity. It reads only the actor's exact current Active Membership profile,
with no supplied target or NULL-org fallback. Its separate writer remains MUST
and ReadWrite. `GetOwnMembershipContextsQuery` and `GetOwnCapabilitiesQuery` are
also explicitly Off and physically ReadOnly; their bounded own-navigation
responses have no ETag. Administration reads and receipts are no-store.

The separate closed prerequisite operation is internal to an already classified
seed act, rather than a new Off request or externally disclosed sensitive read.
It returns no raw editor IDs, relationship metadata or profile values. Existing
seed mutation classifications, MUST floors, failed/denied outcomes and genuine
unknown-COMMIT reconciliation remain unchanged; no separate successful read event
or private receipt is added. [Standard 18](../../standards/18-audit-coverage.md#native-entry-and-protected-administration)
owns the audit boundary; [Standard 05](../../standards/05-database.md#fixed-seed-prerequisite-read-authority)
owns the metadata-only projection and restoration before results.

The distinct [fixed-origin completion operation](../../standards/05-database.md#fixed-seed-completion-read-authority)
has one consumer, `AdoptSeedAdministrationOriginCommand`, without joining the
eight pristine consumers. Identity's retained metadata/relationship checks
remain internal on that adoption owner, with no profile/global/provider value
projection or raw editor result. They add no Identity mutation, separate Off
request, successful sensitive-read event or durable receipt. The adoption act
retains its plural MUST evidence, refusal and genuine unknown-COMMIT contract;
marker-2/exact-mapping repeats stop before mutation dispatch or new intents.
Standard 05 owns source, lifetime and retained-local completion semantics;
acceptance supplies no runtime qualification.

No seed command mutates a second root. Role grants travel in Role diffs;
assignments/Profile travel in Membership diffs. Instance-qualified paths
include `/Membership/{id}/Profile`, `/Membership/{id}/RoleAssignments/{roleId}`
and `/Role/{id}/Grants/{scope}~1{key}`. The grant's composite local key uses the
canonical RFC 6901 escape for its slash separator. Collection snapshots appear only when
actually complete; partial loads cannot claim a complete collection. Stable
resource/subject keys are references, not safe diagnostic labels. Global paths
and non-success reconciliation follow ADR-0072's canonical owner.

## Personal-data declarations

Step 2's actual mapped-property census declares a typed category or explicit
None/purpose for **every** mapped property, including inherited actor references
and owned children. This table assigns semantic review; it is not a completed
census or a reflection/name heuristic.

| Subject | Personal/reference paths to classify | Snapshot/diagnostic rule |
|---|---|---|
| User | AuthorityId, raw `provider_subject`, subject key, actor and immutable audit linkage; no email/verification mirror | Raw subject explicitly `[PiiSensitive]`; keys/actor are classified retained linkage, not diagnostic labels; canonical grants/encoding in Standard 05 |
| Membership | `UserId`, lifecycle/audit actor references and person-to-tenant/org relationship | Explicit reference classifications; no diagnostic value capture |
| MembershipProfile | Display name and locale preference | Both personal scalars marked for snapshot redaction; fixed diagnostics |
| Assignment | Membership/person linkage and assignment history | Exact paths under Membership row; never log raw DTOs |
| Role/Grant | Built-in key, capability scope, scoped keys, tenant and inherited actor references | None only for reviewed nonpersonal metadata; actor/linkage paths stay classified |
| Invitation | Recipient email; current/consumed verifier; inviter, acceptor, result Membership, Role/version and generation/job references | Email/verifiers are redacted in snapshots; actor/relationship links remain classified; closed disposition is centrally captured, with no value-bearing diagnostics |

No provider credentials, raw invitation token, browser binding, global active
scope or dormant custom-field blob belongs in the existing foundation models. Invitation verifiers
remain the explicitly sensitive one-way credential fields described above.
Publication does not make arbitrary tenant text diagnostically safe. SQL-only/control/vendor inventory remains in canonical
[Data Protection](../../architecture/23-data-protection.md), not another durable-store list.

Translate expected conflicts/upstream failures to fixed bounded descriptors
before L1/error-tracking sinks; retain no value-bearing original inner exception.
Unexpected paths retain a fixed operational signal. Snapshot markers, name-based
logging guards and LS0002 remain distinct; no global exception scrubbing is claimed.

## Qualification and later owners

P03-1 Steps 2/4 prove actual root/child capture, MUST rollback, inherited
references and sensitive/neutral-key nested canaries at each real sink:
validation/response, logs, local archive, Sentry envelope and audit snapshot.
Every sink receives a positive event. Preserve existing TenantSetting whole-value
redaction. Steps 3/4 also extend the existing audit-interface/matrix controls
for the central global seams, exact classifications and planted wrong-column,
missing-global-row and child-capture controls; canonical signatures/SQL stay in
[Standard 05](../../standards/05-database.md#proposed-global-central-audit-branch).
No runtime test is claimed here.

P03-2's Accepted [trusted evidence contract](../../standards/18-audit-coverage.md#trusted-authorization-evidence)
owns immutable provenance, fixed denial occurrence/time and exact full-row
verification, pre-success barriers and refusal preservation. It keeps normal
resource classification unchanged and AccountSite success Off. The central denial
event and the internal directory/grant commands have actual catalogue entries;
the phase record owns their qualification. P03-5 extends revision-aware
dynamic values; P03-10 delivers applicable user-reference locators and export/
erasure/closure under separate authority. A stub or retained hash is not completion
or anonymisation. The module table records current versus planned proof status.

Authorization Membership/Role IDs in `metadata.authorization` are retained
personal linkage, outside the six-column redaction grant. Each row follows its
own [retention target](../../standards/18-audit-coverage.md#retention): SecurityEvent
seven years, ReadSensitive two years. Purge remains Phase 11 work; P03-10's Audit
participant locates/reports surviving actor/subject linkage without metadata
UPDATE authority. No email mirror or Platform/operator flag population is added.

## Bounded entry and administration classifications

**Accepted under ADR-0078/0079.** Membership administration, current-branch
directory, Role/registry and receipt consumers have actual catalogue bindings.
The closed HTTP surface commits each required read event before response bytes;
replay emits a fresh receipt read rather than another mutation event. The
[phase Status block](../../roadmap/phase-03-identity-admin.md) owns qualification
and review state. Existing User creation, Role grant/adoption and denial
slugs keep their implemented classifications; their new consumers do not invent
private audit writers. V2 adoption extends the existing Role adoption operation
with the exact approved delta and same-transaction contained marker/grant capture.

Global-self lookup/context choices, current-tenant own contexts, exact own-profile
reads and own-capability previews are explicitly Off, no-store self navigation.
Their request types require Off catalogue registration before dispatch. An
ordinary refresh's positive new-token association/AccountSite check preserves the
original scope and remains Off; it does not call the audited admission operation.
Initial selection/explicit switch alone produces the new admission security event.
Bootstrap retains the existing central `identity.user.create` owner: actual
creation/audit commit together, matching existing bindings declare no new creation
intent, and failed/indeterminate creation follows central reconciliation. No User
or session is inferred from a failed audit/unknown COMMIT.

Protected completed response replay performs a separately classified current
receipt read. It checks the stored original target and commits a new MUST read
event before disclosure; it never repeats the original mutation event or exchange
headers. Failed read/audit retains the stored completion. The
[storage contract](../../standards/05-database.md#p03-3-storage-and-replay-contract)
owns typed target persistence, reclamation and owner/fence lifetime.

Own context choices, association witnesses, stored receipt targets and copied
page/response bodies remain personal/reference data where linkable. Off means no
operation event, not anonymous data or diagnostic permission. SecurityEvent and
ReadSensitive retention remain policy targets; Phase 11 owns automatic purge,
while P03-10 owns applicable export/closure/linkage location. Acceptance does not
qualify the new provider, database, browser, race or failure proofs.

## Membership custom values

[ADR-0095](../../decisions/0095-revision-pinned-membership-custom-fields.md)
classifies own and administrator custom-value writes MUST on Membership; an
other-person value read is MUST ReadSensitive before disclosure and own read is
explicit Off. The entire Profile custom-fields property is Sensitive and redacted
in snapshots and diffs, including values classified None. The catalogue binds the
exact application requests below; HTTP/native activation
and qualification are recorded in the Phase 03 Status block.

| Resource | Operation | Class | Request |
|---|---|---|---|
| MembershipProfile under Membership | `identity.membership.custom_fields_write` | **MUST** (`update`) | `SetMembershipCustomFieldsCommand`, `SetOwnMembershipCustomFieldsCommand`; their safe original-Membership receipts use the existing exact admin/own profile receipt-read bindings. |
| Membership custom values | `identity.membership.custom_fields_read` | **MUST** (`read-sensitive`) | `GetMembershipCustomFieldsQuery` |

`GetOwnMembershipCustomFieldsQuery` is an explicit Off binding.

## Tenant federation

[ADR-0099](../../decisions/0099-confined-tenant-federation.md) classifies eleven
`identity.federation.*` operations MUST (`security-event`) on `FederationConnection`.
Each Begin, Resume and Complete is its own request type and its own catalogue entry;
the Begin row commits with the pending operation and the Complete (`apply`) row
commits with its settled outcome, both carrying the operation identifier in the
captured row. Rows hold nonsecret fields and digests only: no client secret,
assertion or token reaches a request type, a row or a snapshot. Standard 18's
baseline provider-credential-rotation row covers `rotate_secret`.

| Resource | Operation | Class | Why |
|---|---|---|---|
| FederationConnection | `identity.federation.configure` | **MUST** (`security-event`) | `BeginConfigureFederationCommand`; creates or reconfigures the realm broker's desired state and clears any test. |
| FederationConnection | `identity.federation.rotate_secret` | **MUST** (`security-event`) | `BeginRotateFederationSecretCommand`; a credential change returns the connection to Draft. |
| FederationConnection | `identity.federation.rename` | **MUST** (`security-event`) | `BeginRenameFederationCommand`; the name a tenant's users see on sign-in. |
| FederationConnection | `identity.federation.test_start` | **MUST** (`security-event`) | `BeginFederationTestStartCommand`; enables the broker at the provider for a 10-minute window. |
| FederationConnection | `identity.federation.disable` | **MUST** (`security-event`) | `BeginDisableFederationCommand`; stops brokered admission before the provider write. |
| FederationConnection | `identity.federation.delete` | **MUST** (`security-event`) | `BeginDeleteFederationCommand`; removes the broker and records the tombstone after confirmed absence. |
| FederationConnection | `identity.federation.resume` | **MUST** (`security-event`) | `ResumeFederationOperationCommand`; another administrator may settle a pending write after its quiet window. |
| FederationConnection | `identity.federation.apply` | **MUST** (`security-event`) | `CompleteFederationOperationCommand` (the Complete outcome: applied, failed or uncertain) and `ReconcileFederationConnectionCommand` (a detail load's drift or expired window). |
| FederationConnection | `identity.federation.enable` | **MUST** (`security-event`) | `EnableFederationCommand`; Disabled to Draft with no provider write. |
| FederationConnection | `identity.federation.activate` | **MUST** (`security-event`) | `ActivateFederationCommand`; the connection becomes advertised and admits brokered sessions. |
| FederationConnection | `identity.federation.test_record` | **MUST** (`security-event`) | `RecordFederationTestResultCommand`; the BFF's server-side test result, never browser-invocable: the route requires the `federation.test_record` token scope ([ADR-0099 Amendment 6](../../decisions/0099-confined-tenant-federation.md#amendment-6--host-alias-carrier-and-test-record-carrier-2026-11-14)). |

`GetFederationConnectionQuery` is an explicit Off binding: the connection detail holds
no personal data. `GetPublicSignInQuery` is an explicit Off public read: it is
anonymous and returns only the host tenant's Active alias and display name
([Standard 18](../../standards/18-audit-coverage.md)).

The platform operator's report, remove and disable of orphaned or broken brokers
([ADR-0099 Amendment 10](../../decisions/0099-confined-tenant-federation.md)) are not
Identity operations and are not in this table. They run at the platform scope, outside
the request pipeline, and write the off-path slugs `platform.federation.report`,
`platform.federation.remove_attempt`, `platform.federation.remove`,
`platform.federation.disable_attempt` and `platform.federation.disable`, which
[Tenancy's audit matrix](../tenancy/audit.md) classifies and Tenancy's catalogue source
registers. Their rows name the tenant the owner marker names and entity
`FederationConnection`.
