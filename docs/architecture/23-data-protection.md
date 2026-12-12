# Data Protection (KVKK / GDPR)

LearnStack stores personal data about learners, instructors, guardians, tenant admins, and platform admins. The first vertical (English Learning) serves Turkish learners; KVKK is the baseline. EU-resident tenants will require GDPR. This document defines what the platform must support so a tenant can meet its obligations under either regime — and where each capability lives in the roadmap.

This document does not replace legal counsel. It is the **engineering** surface: the rights we honour, the data shapes that make them possible, and the operational practices.

## Personal Data Inventory

Every aggregate that may hold personal data must declare its PII category at design time. The categories used in LearnStack:

| Category | Examples | Treatment |
|----------|----------|-----------|
| **PII-Identity** | User email, display name, phone, address, national ID | Encrypted at rest where possible; redacted in logs; exportable; deletable on request. |
| **PII-Behaviour** | Learning progress, lesson views, assessment attempts, classroom attendance | Exportable as part of the user's data; anonymisable on deletion (replaced with a pseudonymous id). |
| **PII-Sensitive** | Recording audio / video, transcripts, medical accommodation notes (post-MVP) | Stored only when consent is captured; deletable with the recording itself; never logged. |
| **Payment** | Billing addresses, last-four card digits, invoice records | Retained 7 years for tax compliance (cannot be deleted on request); separate retention from other PII. |
| **Audit** | Audit log entries referencing the user | Retained per [18-audit-coverage.md](../standards/18-audit-coverage.md); bounded redaction preserves the action record and immutable identifiers. See [erasure prerequisites](#erasure-authority-and-first-writer-prerequisites). |

Every aggregate's domain spec must record its PII categories.
[Phase 03 G19](../roadmap/phase-03-identity-admin.md#the-decision-register) owns the
classification census and planted missing-annotation control before its first
identity PII writer; ADR-0095 extends it for custom-field revision history. The
implemented mapped-property census requires explicit semantics; it does not infer personal data from an email/phone/address name or arbitrary stored text.

<a id="proposed-identity-foundation-and-classification-ownership"></a>

### Identity foundation and classification ownership

**Classification implemented in P03-1 Step 2; global Identity storage/common
audit implemented in Step 3; contextual storage and diagnostic controls
implemented and independently reviewed in Step 4;
fulfillment remains with its named owners.** Jointly Accepted
[ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md) and
[ADR-0073](../decisions/0073-scoped-membership-and-identity-data-foundation.md)
require these controls before the first identity writer. Step 3 adds 17 reviewed
global scalars. Step 4 added 36 contextual scalars. At P03-1 the census
covered six contexts, 26 entities and 254 scalar properties. Later packets
expanded the model. The [phase evidence](../roadmap/phase-03-exit-evidence.md#source-and-execution-record)
records the integrated counts, including the empty Platform context.
The classification census and the erasure workflow have separate tests.

P03-1 Step 2 implements reviewed declarations in each module's EF mappings and
`PersonalDataModelCensus` in common Infrastructure. Each module owns declarations
for every property in its mapped models, including inherited references. The Infrastructure data-protection coordinator
and `DataProtectionConventionTests` compare those declarations with the complete,
nonempty EF property population before identity writes.
`Mapped_Properties_Have_Explicit_Personal_Data_Classification` is Implemented
in the [architecture catalogue](../standards/21-architecture-tests-catalogue.md),
with real production-model omission and positive controls. An
undeclared property fails; `None` requires an explicit nonpersonal purpose and is
never a default. Module audit specs own exact reference/payload paths and snapshot
redaction markers. The explicit common audit-column declarations live in
[AuditColumnMapping](../../backend/src/LearnStack.Infrastructure/Persistence/AuditColumnMapping.cs):
actor references are Identity, change timestamps Audit, and the technical
row-version counter explicitly None. Classification never reads row values or
replaces snapshot markers, disclosure authority or erasure/retention rules. SQL-only, control and vendor stores stay in their existing
inventories; this check creates no duplicate durable-store inventory.

The Accepted User contract retains a stable authority identifier, subject key, actor and
admission lifecycle. Raw subject is required while Active, explicitly marked
`[PiiSensitive]` for snapshot capture, and nullable for removal at Closed by the
authorized P03-10 closure writer. No raw issuer is copied onto each User. The
platform-scoped, application-read-only `identity_authority` singleton owns the
stable authority UUID and current exact issuer URI. The deployment installer
creates it once with migration credentials before bootstrap; application code
cannot insert, update or automatically replace it. Configuration issuer drift
refuses identity admission. The only change is the controlled issuer rebind of
[ADR-0104](../decisions/0104-controlled-issuer-rebind.md), an offline tool on a
confined role that proves provider continuity against the new realm and freezes starts
and User creation while it runs, preserving authority, keys, actors and closed
tombstones. Any other issuer change is unsupported; aliases and email matching supply
no continuity proof.

The subject key is SHA-256 over domain-separated, length-delimited stable
authority UUID and exact opaque subject, using the
[canonical Standard 05 encoding](../standards/05-database.md#proposed-p03-1-identity-storage-annex).
It supports
stable equality and audit linkage, not secrecy: low-entropy subjects remain
vulnerable to dictionary guessing, and no provider entropy guarantee is assumed.
HMAC is not selected; selecting it for secrecy would also require durable key
custody, rotation and restore decisions. Hash and actor linkage are PII-Identity,
retained under their declared purposes, not anonymous data. An Active key match
with a different raw subject refuses; a Closed key match always refuses admission
and never merges identities. The permanent key/actor tombstone prevents
recreation indefinitely; closure removes the raw subject rather than claiming
that the retained tombstone is erased.

P03-1 adds no email/verification columns or claim processing. A first earlier
consumer or P03-6/G10 owns the minimum mirror fields and freshness contract before
their writer. Snapshot markers, diagnostic controls and semantic classification
remain separate requirements; none implies general exception-message scrubbing.

`IdentityDiagnosticSinkTests` exercises real tracked profile writes and global
binding creation with provider-generated, value-bearing failures. Neutral,
nested and sensitive canaries reach PostgreSQL before exclusion is checked in
serialized Serilog, the local error archive, the real Sentry SDK envelope,
exported OpenTelemetry spans and L1 response bytes. Nonempty positive controls
qualify each output. Immediate and deferred profile failures, the global binding
boundary, real validator attempted values and sibling-module event confinement
are separate controls. `TenantExistingBindingAdmissionTests` additionally reaches
a value-bearing binding SELECT failure through actual HTTP: serialized Serilog,
exported traces and response bytes exclude the neutral/nested/sensitive values
while retaining fixed failure signals and a 401. This ordinary refusal does not
execute the L1 exception, local archive or Sentry path; those sinks retain their
separate writer-failure controls above.
Identity replaces only its EF save/query-failure events with fixed diagnostics;
unexpected contextual provider failures retain no original exception payload.
Its per-context interceptor records the exact caller before command creation
and marks only the validated EF spans created for that command. Multiple tracing
compositions can produce several such spans; the preexisting caller is excluded,
even when it is another real EF command. A named processor fixes only marked
Error descriptions before export, preserving error status, span metadata and
trace ancestry. Independent started/stopped activity IDs and two actual tracing
compositions qualify complete exporter coverage; a nested Tenancy command keeps
its original provider error. Ordinary command diagnostics, other
modules' EF failure events and unmarked span descriptions remain active.
These cases qualify the named Identity boundaries, not arbitrary exception text
throughout the application.

## Rights We Support

The capabilities below are the engineering primitives. The tenant-facing data-protection UX (consent forms, privacy policy, DSAR portal) is built on top.

### Right of Access (Data Export)

Both KVKK Madde 11 ("kişisel verileri elde etme") and GDPR Article 15 require giving the user their data.

- The user (or the tenant admin on their behalf) requests an export, bound to one scope
  group ([ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md)).
- A transactional job runs each module's `IUserDataParticipant` for that user into one
  structured JSON bundle; no integration event carries the request
  ([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) § 1).
- The bundle is an encrypted private artifact, retrievable only by the subject through a
  short-lived ticketed download in their live session, readable for a fixed period after
  completion and revocable; no URL is a bearer credential. ADR-0107 § 4 owns both
  lifetimes and the [Identity module](../modules/identity/README.md) the ticket bound.
- The export job (`identity.data_export_tenant.v1` or
  `identity.data_export_organization.v1`) runs in the group's transaction. Identity,
  Tenancy and Audit supply data. Customization and Education only describe
  `attribution_reference`. The only raw identifier is the request's own. References
  to people use `self` or `third_party`, and an automated actor uses `system`.
  The API checks the `DataExport:MaxBytes` ceiling and the `DataExport:KeyRing`
  secret used to seal the chunks at startup.
- Plaintext in memory is cleared on a best-effort basis only: the buffers the export
  and download code own (the bundle's segments, each decrypted chunk, the parsed
  ticket and chunk request bodies) are overwritten with zeros, but managed strings,
  serializer internals, grown-and-discarded buffers and the runtime hold copies no
  code can reach. API and worker process dumps and crash dumps therefore contain
  personal data and secrets (the export key ring, session material) and are handled
  as such: not collected by default, access-controlled when taken, and deleted after
  use ([Data export runbook](../runbooks/data-export.md)).
- The [Identity module's bundle sections](../modules/identity/README.md#export-bundle-sections)
  define the contents, limits and counts under
  [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md).
  - **Personal exports.** In version 2 only Audit extends beyond the request's
    group. A signed read bound to the live job and person includes their activity
    and records about their User and Memberships across the tenant, even where
    they acted without a Membership. Matched global account creation events and
    unsuccessful attempts contribute limited event details. Invitations stay
    in the group and include only those the person sent or accepted.
  - **Administrator-filed exports** stay within the exact group in every section.
    Existing encrypted version 1 files retain their original, narrower personal reach.
  - **Coverage.** In version 2, `audit_scope` records whether the selection finished
    within its declared reach and any limit that intervened. A byte cap leaves
    included and total counts on the person's receipt. A Membership limit omits
    all Audit entries without a total. Group administrators cannot see personal
    Audit truncation counts.
  - **The retained list is partial.** The tenant side counts the kinds its participants
    own and the operator's completion sets the audit log's kinds from the redaction; a
    kind not listed is retained and not counted, not zero. The web surface's retention
    explanation names the classes with no subject-keyed count (P03-10 Step 4) and
    Phase 11 owns the retention periods and the counting of the stores it purges.
- Exports include: identity, memberships, profiles, enrollments, progress, attempts, bookings, attendance, recordings (metadata + signed download links), audit entries where the user is the actor.
- Exports exclude: another user's data, tenant-internal admin notes about the user, internal system identifiers that have no meaning outside LearnStack.

Tenant/org RLS is one boundary, not the subject predicate. Every participating
module additionally identifies the requested person and permitted recipient/
purpose, including third-party references inside shared JSON/audit records.
[Phase 03 G15/G16](../roadmap/phase-03-identity-admin.md#the-decision-register)
settle self/admin/delegate and org scope, eligibility/holds, artifact retrieval
authorization/revocation, expiry, cleanup and durable progress before their first
writers. PII category alone does not decide disclosure. The private artifact needs
an explicit Phase 03 prerequisite slice or an approved replacement contract; the
full Phase 04 media and Phase 08a notification engines are not implicit blockers.

### Right to Rectification

Profile edit is the everyday path. The platform must accept name / email / phone updates via the user's own profile screen or via the tenant admin's user management screen.

- Email change re-runs Keycloak's email verification.
- Audit entries record the change.

This does not grant tenant admins a global identity editor. Provider canonical
email stays mirror-owned; contextual contact data stays membership-owned under
[Phase 03's ownership table](../roadmap/phase-03-identity-admin.md#tenant-data-ownership-dsar-boundary-and-pii-classification).
G1/G3 decide trusted mirror updates and self/admin field permissions before those
writers. A matching email never merges global identities or grants membership.

### Right to Erasure (Right to be Forgotten)

Both regimes recognise exceptions (legal obligation, contract performance). LearnStack distinguishes:

- **Soft delete** — sets `deleted_at` / `deleted_by`; row is hidden from queries but retained per aggregate retention policy.
- **Anonymisation** — replaces PII fields with pseudonymous values; the row stays for analytics / audit integrity.
- **Hard delete** — row is removed; allowed only when no retention obligation applies.

Per category:

- PII-Identity → the contextual profile (display name, locale, custom values) is cleared; the
  Membership stays as a Revoked pseudonymised tombstone and the global `users` row is
  untouched (ADR-0107 § 5). The model carries no `name` or `email` field to replace.
- PII-Behaviour → anonymisation (progress / attempts retained for cohort statistics); the
  immutable actor identifier is retained and reported, never called anonymous.
- PII-Sensitive → hard delete (recordings deleted from storage; metadata anonymised).
- Payment → retained for legal period; user notified of the exception.
- Audit → redact the six permitted human-facing columns; retain the action record.
  Immutable identifiers and metadata require the bounded decision below before the
  first erasure writer can claim complete anonymisation.

Deletion is a workflow, not a single SQL statement — and there are **two** of them,
separated by authority. Conflating them lets a tenant admin close a person's account
([Phase 03 § Tenant Data Ownership](../roadmap/phase-03-identity-admin.md)).

**Tenant-scoped erasure.** Initiated by a tenant admin, or by the person acting inside
that tenant.

1. Eligibility is validated (the structural checks and the hold port of ADR-0106 § 7; no
   payment or hold source exists until Phase 09). The request waits a 24-hour cancellable
   window, and an administrator files it only for a person whose Membership is already
   Revoked (ADR-0106 §§ 3, 11).
2. The group's role assignments are removed, the `MembershipProfile` is cleared and the
   `Membership` becomes a Revoked pseudonymised tombstone (ADR-0107 § 5).
3. That tenant's behaviour rows are anonymised; its audit entries keep the action
   record, with the six permitted columns redacted by an operator act
   ([ADR-0108](../decisions/0108-privileged-audit-redaction.md)) and the surviving
   references reported.
4. This flow preserves the [permanent global binding/tombstone](#identity-foundation-and-classification-ownership).
   Nothing in this flow touches Keycloak.

G15 defines the authorized subject/org scope: an org admin cannot erase a person's
other branch, and the subject needs a request/status path without admin rights.
G16 retains sufficient workflow authority and a scoped status receipt after the
membership is removed; it settles the last-membership case without silently
turning tenant erasure into provider-account closure.

**Global account closure.** A **platform-scoped** operation. There is no tenant-admin
endpoint for it.

The person authorizes the account request through its separate surface; this
does not assign the person a Platform permission. Phase 03 G13/G16 distinguish
requesting person, any required approver, service actor and privileged executor.
The participant inventory/write fence must reconcile new memberships, pending
invites and delayed mirrors so completed closure cannot recreate account data.

1. After the 24-hour window, a platform operator, who has confirmed the request with the
   person, runs the audited Begin act under [ADR-0101](../decisions/0101-platform-operator-authority.md):
   it takes the User fence and every participant tenant fence, checks eligibility and the
   last-administrator rule, and moves the User to Closing, which is irreversible.
2. A per-group fan-out creates each participant group's erasure request and job in that
   group's own transaction; there is no integration event.
3. Each group erases as in the tenant-scoped flow and waits for the privileged step.
4. The operator's Finalize act redacts the audit rows, deletes the Keycloak user once at
   the end — never a module reacting to a tenant-scoped request — and sets the User
   Closed, removing the raw provider subject and keeping the key and actor tombstone
   (ADR-0107 § 7).
5. The operator inspection lists overdue requests; a request not completed within 30 days
   is a defect escalated by the runbook.

### Durable asynchronous store inventory

This is the canonical inventory for the durable asynchronous copies introduced by
Phase 02b, including references added to existing audit storage. Identifier-only
values can still identify a person; absence of free text is no erasure exemption.
The inventory records subject locators and existing constraints. It grants no
erasure authority and selects no retention period or deletion order.

The sixteen first-party tables are in LearnStack's database: twelve Platform
transport/custody tables and four Identity provider-intake tables. Canonical DDL and grants
remain in Database Standards: [Outbox](../standards/05-database.md#outbox),
[Inbox and delivery ledger](../standards/05-database.md#inbox), and
[Background jobs](../standards/05-database.md#background-jobs), including
[invitation SMTP custody](../standards/05-database.md#invitation-smtp-provider-storage).

<!-- async-store-first-party:start -->
| Store | Copies and subject linkage | Existing constraint |
|---|---|---|
| `outbox_messages` | `actor_user_id`, identifier-only `payload`, tenant/org, partition/causation/event IDs and `correlation_id`; new producer `metadata` is SQL NULL | Platform has `DELETE` and `SELECT` of twelve metadata columns only ([ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md)), no envelope rewrite grant |
| `event_deliveries` | Independent per-subscription envelope/`payload` copy with `actor_user_id`, tenant/org, causation/trace/partition, lease, closed failure descriptor and dead-letter/replay state | No DELETE grant to runtime roles; producer cleanup does not erase this copy |
| `inbox_messages` | `(tenant_id, subscription_id, event_id)` and `recorded_at`; indirect subject linkage without actor, payload or org columns | Immutable completion history; no generic Platform purge |
| `background_jobs` | `causal_actor_user_id`, identifier-only `parameters`/`plan`, trace/causation, lease, closed failure/terminal descriptors and parent/recipient/operation/final-attempt links | Envelope/prepared facts stay immutable; uncertain effects retain occupancy |
| `background_job_attempts` | `job_id`, identifier-only `outcome`, operation/quiescence IDs, fingerprint, selected-outcome link and finite `failure_policy` | Write-once retry/effect/cleanup facts are not a mutable person profile |
| `background_job_capacity` | `tenant_id`, finite capacity-group key and timestamp | Coordination metadata; no person content or person-erasure target |
| `background_job_reservations` | Tenant/job/attempt linkage, finite group and reservation/release facts | Erasure does not prove quiescence and cannot free unresolved occupancy |
| `background_job_recurrences` | Finite definition/revision/manifest/target/schedule/recipient-policy metadata; no user or arbitrary parameters | Infrastructure control; no ordinary app access |
| `background_job_occurrences` | Manifest/slot identity and frozen tenant/org sweep bounds/checkpoints; no person column or arbitrary payload | Preserve occurrence history and monotonic progress |
| `background_job_recipients` | Immutable tenant/org route, occurrence/manifest/target and accepted child-job receipt | Recipient is a tenant/org route, not a person; reciprocal job links constrain future purge order |
| `invitation_email_envelopes` | Encrypted recipient/subject/body/fragment link; tenant/org, Invitation/generation/job references, key version, nonce/tag and creation time | Private authenticated custody; application has only immutable-column INSERT and the two fixed provider functions, no directory/read/rewrite/purge grant. Encryption is not anonymisation |
| `invitation_email_attempt_receipts` | Envelope-to-Invitation/generation linkage plus job/attempt/operation/claim/fence/receipt references, finite submission outcome and timestamps | Terminal evidence is immutable; only the fixed claim/complete functions write it. Unknown does not establish quiescence or release the job reservation |
| `identity_provider_event_receipts` | Authority/realm/provider-event identity, normalized fingerprint, optional subject digest/affected User, disposition and frozen target count | Global machine-only minimized record; 32-day retirement is independent of tenant evidence |
| `identity_provider_event_scan` | Singleton source policy, cursor and attempted/traversed/completed times, permanent historical-gap flag | No raw body or subject; a completed traversal with problems is not a complete sweep |
| `identity_provider_event_problems` | Stable provider-event/fingerprint or interval/offset locator, closed reason and retry/resolution/irrecoverable state | No raw body, raw-body hash, provider error text or arbitrary details; 32-day record retirement preserves the historical-gap flag |
| `identity_provider_event_targets` | Tenant, affected User/subject digest, provider-event/kind/time and stable receipt/target/event delivery linkage | No receipt FK; retained independently while outbox/delivery/inbox replay or Audit evidence needs it. No runtime target DELETE grant |
<!-- async-store-first-party:end -->

The complete Platform migration census also includes this explicit scope exclusion.
Exclusion from this asynchronous inventory is not an erasure exemption.

<!-- async-store-exclusions:start -->
| Excluded table | Scope boundary |
|---|---|
| `idempotency_keys` | Synchronous HTTP replay, outside asynchronous transport scope; cached body/headers and ADR-0079's protected target metadata can retain personal linkage. The Accepted extension below names its fulfillment boundary. |
<!-- async-store-exclusions:end -->

Other module tables remain explicit scope exclusions, so a new table cannot
silently escape the complete migration census. Their own module specifications
govern personal data; exclusion here grants no erasure exemption.

<!-- async-store-module-exclusions:start -->
| Excluded table | Scope boundary |
|---|---|
| `tenants` | Tenancy aggregate |
| `organizations` | Tenancy aggregate |
| `tenant_domains` | Tenancy host configuration |
| `tenant_locales` | Tenancy locale configuration |
| `tenant_settings` | Tenancy configuration |
| `membership_field_consents` | Synchronous append-only personal consent evidence, with subject/actor, Membership, exact definition/purpose/notice and predecessor linkage; [the field privacy contract](#revision-pinned-custom-field-privacy) owns P03-10 fulfillment and Phase 11 retention. Withdrawal is neither erasure nor asynchronous delivery |
| `tenant_feature_flags` | Tenancy feature configuration |
| `platform_entitlement_cache` | Entitlement projection |
| `platform_host_to_tenant` | Host-resolution projection |
| `platform_killswitches` | Platform feature configuration |
| `customization_generations` | Customization publication metadata |
| `tenant_content_types` | Customization definitions |
| `tenant_custom_field_defs` | Synchronous immutable revision-pinned Membership field definitions, including authored metadata/classification/notices and creator/update attribution; [the field privacy contract](#revision-pinned-custom-field-privacy) owns subject linkage and fulfillment, without an asynchronous delivery copy |
| `tenant_level_taxonomies` | Customization definitions |
| `tenant_level_taxonomy_items` | Customization definition items |
| `courses` | Education aggregate |
| `lessons` | Education aggregate |
| `course_translations` | Education localized content |
| `lesson_translations` | Education localized content |
| `audit_config` | Audit coverage configuration |
| `users` | Synchronous global identity binding/tombstone; retained raw subject, digest and creation-audit linkage follow the Identity contract and P03-10 closure owner |
| `identity_authority` | Deployment-owned stable authority registration, not a per-person profile; installation and rebind remain separately confined |
| `identity_creation_capacity` | Synchronous authority-wide allocation control; aggregate UTC windows/counts contain no subject, actor, IP or payload. Creation/closure does not refund spent attempts or permanent allocation; linked User/audit rows keep their separate personal classification |
| `memberships` | Synchronous contextual identity relation; its lifecycle and personal linkage remain with Identity and P03-10 closure |
| `membership_profiles` | Synchronous tenant/organization personal profile; classification and fulfillment remain with Identity, without an asynchronous delivery copy |
| `membership_role_assignments` | Synchronous authorization links; exclusion from the asynchronous inventory grants no personal-data retention or erasure exemption |
| `roles` | Synchronous tenant-owned authority templates, not queued payloads |
| `role_permission_grants` | Synchronous explicit authority definitions, not delivery or diagnostic copies |
| `invitations` | Synchronous scoped Identity offer and acceptance result, including sensitive recipient/verifier and job linkage; the invitation inventory below owns fulfillment constraints |
| `federation_connections` | Synchronous tenant-owned federation configuration (ADR-0099): public IdP identifiers, nonsecret digests and lifecycle, with pseudonymous pending/test actor identifiers; no secret, token or assertion and no queued payload |
| `data_subject_requests` | Synchronous organization-scoped subject request receipt (ADR-0106): subject and requester UserId, frozen Membership identifiers, closed status/refusal/failure codes, participant progress and the retained-kind counts, classified `Audit` because they count the person's references; pseudonymous identifiers and counts, no content; retained as `request_receipt` with Phase 11 retention, and the job parameters carry identifiers only |
| `account_closure_finalization_receipts` | Synchronous platform-only Finalize receipt (ADR-0107 § 7): closure request identifiers and at most one bounded list of unserved tenant and organization identifiers for each Finalize. Retained as `request_receipt` with the closure evidence; it contains no export content or provider identity. |
| `data_export_artifacts` | Synchronous export receipt metadata (ADR-0107 § 4): subject, request, key-ring label, lifecycle, and the bundle's size, chunk count and immutable closed truncation statement (ADR-0107 § 3: collection names and counts), classified `Audit` because they measure the person's data; pseudonymous identifiers and counts, no content or key; retained as `request_receipt` after its chunks are purged |
| `data_export_tickets` | Synchronous session-bound download cursor (ADR-0107 § 4): subject, artifact and credential digests only, never the ticket value; retained as `request_receipt`; the digests outlive the ticket's expiry until Phase 11's retention purge nulls them |
| `data_export_chunks` | Synchronous encrypted export bundle (ADR-0107 § 4): PII-Sensitive AES-256-GCM ciphertext of the subject's own data, never in an EF snapshot or audit row; purged at revocation, expiry or erasure, not an asynchronous delivery copy |
| `pg_temp.ls_tenant_creations` | Tenancy creation check. Only the current transaction can use the tenant identifier and full transaction ID. The relation drops on commit. |
| `pg_temp.ls_role_creations` | Identity creation check. The role identifier and full transaction ID have the same transaction lifetime. |
| `audit_export_private.signing_keys` | Deployment key material and version for ADR-0109. No person, export payload or job argument. Follow [key custody](../runbooks/data-export.md#provision-the-audit-witness-key). |
| `audit_export_private.membership_receipt` | ADR-0109 verifier coordination. The migration owner inserts the backend ID, full transaction ID, tenant and subject, then removes the row within the same transaction. WAL and backup controls still apply. |
| `pg_temp.ls_audit_export_sequence` | ADR-0109 self-export sequence, linked to the job, attempt, subject, scope, memberships and cursor. This is transaction-local verification state. The table drops on commit. |
<!-- async-store-module-exclusions:end -->

LearnStack job-table no-delete triggers also bind the owner; BYPASSRLS is not
an exemption. Restrictive job/attempt/recipient foreign keys constrain deletion
order. No ordinary erasure operation can remove those facts under current DDL.

All twelve guarded Hangfire schema-23 tables are in `public`, in the same database.
The pinned table/column census is `HangfireStorageContract.Columns`; canonical
[vendor storage definitions and guards](../standards/05-database.md#p02b-4-stock-hangfire-control-storage)
forbid business payloads and credentials. Opaque identifiers remain linkable.
Vendor maintenance grants are confined transport authority, not a person-erasure
API or a generic Platform grant.

<!-- async-store-vendor:start -->
| Vendor table | Copy or control classification |
|---|---|
| `schema` | Schema-version bookkeeping; no person content |
| `counter` | Finite control counters and expiry; no person content |
| `aggregatedcounter` | Aggregated control counters and expiry; no person content |
| `hash` | Guarded recurrence/control fields and values; opaque job references can link to authoritative rows |
| `job` | Guarded invocation/argument wakeup references and state linkage; no business parameters |
| `state` | Job/state linkage, finite state metadata and redacted reason/data |
| `jobqueue` | Opaque job reference, finite queue and fetch metadata |
| `list` | Guarded control keys/values; opaque references remain linkable |
| `server` | Guarded server identity, queue/worker and heartbeat metadata |
| `set` | Guarded control/recurrence keys and opaque job references |
| `jobparameter` | Job-linked guarded parameter name/value metadata |
| `lock` | Guarded resource, acquisition and update-control metadata |
<!-- async-store-vendor:end -->

The inventory also covers these distinct copies and custody boundaries:

<!-- async-store-custody:start -->
| Store or custody boundary | Subject linkage and limit |
|---|---|
| Existing `audit_log` | Asynchronous terminal/causal `metadata`, including `causal_actor_user_id`, beside immutable actor/entity/causation identifiers. Redacting human-facing fields leaves references; see [Audit data model](31-audit-subsystem.md#7-data-model) |
| Development Keycloak user events, `EVENT_ENTITY` | Provider `USER_ID`, `SESSION_ID`, `IP_ADDRESS`, client/realm and event-detail JSON. Separate provider storage and identity namespace; account invalidation does not erase prior events. Selection and qualified finite retention remain under [ADR-0070](../decisions/0070-owned-tenant-bff-sessions.md#reads-and-durable-event-ownership) |
| External diagnostics and local error files | Log, trace, Sentry and `LocalFileErrorTracker` JSON archives can retain linkable exception/context copies; source-row deletion does not erase them |
| Database, WAL and backups | Retained copies need backup and post-restore reconciliation; source-row deletion alone does not remove them |
| Native BFF session custody | `InMemoryBffSessionStore` is volatile process-local custody under ADR-0070, not a durable ledger. Local invalidation does not erase provider events or diagnostic archives |
| SMTP server, recipient mailbox and provider backups | Recipient address and delivered link/body are external personal/credential copies. Submission acceptance is not inbox delivery or erasure; invalidating a code cannot retract prepared mail or remove provider/backup copies |
<!-- async-store-custody:end -->

ADR-0072/0073 add identity linkage to the existing `audit_log` boundary above,
not another physical store or custody owner. The implemented global branch uses
these linkages:
`metadata.identity_subject_key` carries the stable binding key, including failed
attempts without a User; proposed target and action references remain personal
data. Existing SecurityEvent retention applies, and metadata stays outside the
six-column UPDATE grant. P03-10 locates and reports retained linkage under the
same inventory boundary.

### Invitation offer and automatic email custody

[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md)
owns this P03-4 inventory. The offer and both delivery-store migrations now land
in the complete table census above. Identity owns the offer; common Infrastructure
owns the two private SQL-only delivery stores. Administrator, recipient and native
consumer activation follows the [phase Status](../roadmap/phase-03-identity-admin.md);
the selected copy/fulfillment contract below does not claim every consumer or
production retention workflow is implemented.
Canonical schema, grants and source/attempt guards remain in
[Database Standards](../standards/05-database.md); provider implementation stays
in [Infrastructure Standards](../standards/20-infrastructure-stack.md).

| Store/copy | Classification and subject locator | Custody / fulfillment constraint |
|---|---|---|
| `invitations` | Recipient email is PII-Identity; inviter/acceptor UserId, original MembershipId, tenant/org, Role/version, acceptance disposition and timestamps retain person/relationship linkage. Current and consumed token verifiers are sensitive credential material, even one-way | Identity's scoped root; immutable recipient/inviter/scope/Role pin. P03-10 locates by authorized recipient/actor/Membership relation, including expired/terminal history. Verifiers are never exported |
| `invitation_email_envelopes` | The first-party row above owns the physical copy/locator census; expiry belongs to the linked Invitation generation | AES-256-GCM bounds and key retention follow Database Standards. P03-10 locates authorized subject linkage; Phase 11 owns provider/backup retention and purge. No generic module/ExternalScope SQL access |
| `invitation_email_attempt_receipts` | The first-party row above owns direct references and the indirect envelope-to-Invitation locator; no recipient, raw SMTP text, body or token | Exact claim/complete functions do not read User/module tables. P03-10 follows authorized linkage; no generic receipt editor, status payload channel or ordinary purge grant |
| Existing authoritative job/attempt/reservation tables | Identifier-only invitation/envelope/generation references and existing causal actor; trace/failure/control links remain linkable | Existing typed external-job ownership, six-attempt budget and unresolved reservation rules continue. Erasure cannot prove SMTP quiescence or release uncertain occupancy |
| Native continuation and browser message link | Raw code/link, captured offer and same-subject verification continuation; volatile credentials under existing native owner custody | Fragment-only link; clean GET landing removes fragment before exact-Origin/CSRF POST. Bounded existing owners and teardown retain no durable link-read or handoff copy. History/BFCache/late-response proof is required |
| Protected HTTP replay | Typed original Invitation/policy target, bounded nonsecret response and current result linkage | No email link, raw code, verifier, ciphertext or provider payload in stored replay bytes; authority-checked MUST receipt read before disclosure |
| SMTP server, recipient mailbox and provider backups | The external custody row above owns this copy boundary | Revoke/reissue/accept invalidates codes; Prepare refuses obsolete generations, while prepared mail may still arrive. Recovery fencing is a separate provider action. Phase 11 qualifies retained-provider/backup reconciliation |

Creation atomically stages generation 1, its verifier, encrypted envelope and
identifier-only job in the ordinary business unit of work. `IInvitationEmailStager`
is enrolled custody, not a new aggregate. Reissue replaces the usable code with a
new generation/token/job and current TTL. Before any socket, a provider-attempt
CAS records Sending; recovery's CancelledBeforeSend CAS fences an old worker.
Definite temporary no-effect can retry within the existing budget. Ambiguous
Sending/Unknown retains its reservation and cannot be blindly retried. Stable
terminal evidence reproduces the same result after restart; no arbitrary SMTP
exactly-once claim follows. The canonical database contract owns the exact state
machine and the dedicated four-slot/five-second source limited to two functions.

Classify all mapped properties, SQL-only fields and volatile copies before their
first writer. Audit snapshots preserve redaction markers for recipient email and
token verifiers. No raw email, link, code, verifier, ciphertext, provider body or
SMTP exception text enters logs, spans, Sentry/local archives, audit values,
validation attempted values, bind-value logging, analytics or proof artifacts.
Key IDs and immutable receipt/job references are classified controls/linkage;
they are not safe high-cardinality diagnostic labels. Test each actual sink with
positive canaries; model classification alone establishes no secrecy guarantee.

Diagnostic exclusion does not remove authorized access rights. P03-10's Identity
and common Infrastructure participants locate/report recipient email,
relationships, envelope and attempt/job linkage under subject/purpose authority.
Authorized recipient-email export is allowed; credentials, verifiers, encrypted
credential payloads and secret keys never enter DSAR artifacts. P03-10 also owns
closure fencing so delayed jobs and pending offers cannot recreate admission for
a Closing/Closed User. Phase 11 owns retained-copy/purge enforcement and key/
backup/provider retention qualification. This inventory grants no early DELETE,
metadata UPDATE, ciphertext export or complete anonymisation claim.

### Accepted authorization evidence linkage

Jointly Accepted [ADR-0076](../decisions/0076-live-scoped-authorization.md) /
[ADR-0077](../decisions/0077-trusted-authorization-evidence.md) add trusted bounded
provenance to the existing `audit_log` custody boundary. Membership/Role IDs in `metadata.authorization` remain personal linkage,
not anonymous facts or a new durable store. The [Standard 18 contract](../standards/18-audit-coverage.md#trusted-authorization-evidence)
owns exact source/field bounds, fixed occurrence identity, reconciliation and
redactable transport columns. No profile/email mirror or additional metadata
UPDATE privilege is admitted.

Each row keeps its own [retention target](../standards/18-audit-coverage.md#retention):
denial/assertion SecurityEvent seven years; directory ReadSensitive two years.
Automatic purge, retention columns and tenant retention overrides are not
implemented today; Phase 11 owns that machinery, so data can outlive these targets.
P03-10's Audit participant locates authorization references through retained
actor/subject attribution and reports surviving metadata under the fulfillment
contract below. Removing a Membership or redacting the six permitted columns
does not establish removal of these references.

### Accepted native entry and protected receipt inventory

Jointly Accepted [ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md)
and [ADR-0079](../decisions/0079-bounded-identity-administration.md) add these
purposes and copies. This inventory adopts the contract; the
[phase Status block](../roadmap/phase-03-identity-admin.md) owns runtime activation
and qualification. Canonical encoding, function/ACL owners, budgets and cleanup
remain in [Database Standards](../standards/05-database.md#p03-3-storage-and-replay-contract)
and [Security](../standards/11-security.md#native-scope-and-global-self-admission).

| Copy or control | Purpose, classification and fulfillment boundary |
|---|---|
| Association witness | Authority, subject digest, actor and applicable context bind independently validated provider identity to API facts. The digest and actor/context linkage remain PII-Identity, not anonymous data or a displayed account identifier. Custody ends with its owning entry/session revision; it grants no independent authority. |
| Self-context discovery and cursors | Own Membership relationships, Tenant/Organization labels and verified destinations support navigation only. Their association with the person is PII-Identity. The read is Off/no-store, self-only and excluded from diagnostics; no profile, role graph or other person's relationship is disclosed. Cursor input supplies no subject authority. |
| Entry continuation custody | The API's subject-bound cursor remains private. One volatile cursor-only key produces authenticated browser continuation values under the matching entry lifetime; it is cleared at publication/logout/expiry/close. The ciphertext remains personal navigation data, not an anonymous identifier or admission capability. Actual pending work retains its existing ownership after invalidation; no per-page registry is introduced. |
| Transient account label | Escaped bounded provider display data supports explicit confirmation, never identity comparison or cross-account replacement. It is self-only PII-Identity in the bounded entry owner, with no User email/name mirror. Missing or visually colliding labels do not bypass verified-subject continuity. |
| Native pre-session and scoped owners | Credentials, verified identity, selected context and transition witnesses remain server-side security/PII custody. Entry and session cookies are opaque. Expiry/logout closes publication; actual work and cleanup govern release. Local invalidation does not erase provider or diagnostic copies. |
| Protected page snapshots | Authorized member/profile/Role projections and action previews are request-bound personal/authority data, not a shared application cache. Snapshot ownership and actual cleanup bound retention; no-store and history withholding do not make disclosed data anonymous. |
| Protected idempotency outcomes | The existing replay table adds internal typed original-target metadata beside actor/scope-bound fingerprints and bounded receipts. Membership target IDs remain personal linkage even when a later successor exists. Fresh disclosure authorization/audit precedes replay. The 24-hour replay window is not proof of row deletion; expiry/reclamation, not a new erasure privilege, controls reuse. |
| Creation attempt/allocation controls | Authority/window counts contain no subject, actor, IP, profile or arbitrary payload. They are nonpersonal allocation controls; account erasure does not reset spent budgets or permanent allocation accounting. Linked User/audit rows keep their separate personal classification. |
| Seed origin and release markers | Monotonic topology/release versions and fingerprints are nonpersonal configuration/provenance controls. Human actor references in their audit remain personal. Erasure does not reset adoption or authorize host/grant repair. |

Initial selection/explicit switching and actual creation add their declared
central audit linkages; ordinary refresh and own navigation do not create another
admission event. The same per-row retention targets and existing metadata UPDATE
restrictions apply. No new private Identity audit store or blanket metadata
redaction grant follows.

P03-10's Identity closure coordinator and the Audit module's redaction executor own
subject/actor/context/receipt locators and truthful retained-copy reporting before their
first affected writer. They must include these synchronous and volatile copies,
not infer erasure from a deleted source row or logout. Phase 11 owns automatic
purge, replay-table maintenance, backups and provider/diagnostic retained-copy
reconciliation. These are named fulfillment obligations, not a claim that
P03-3 implements account closure, anonymisation or retention enforcement.

### Accepted fixed-seed prerequisite metadata

[ADR-0080](../decisions/0080-fixed-seed-prerequisite-read-scope.md) admits a closed
temporary prerequisite check on the existing seed writer's ordinary owner.
Membership/Role relationships and creation/update editor IDs remain personal
linkage even when used only with lifecycle, version and finite child metadata.
They stay internal to verification, with no raw DTO, log, telemetry, cache or
durable receipt disclosure. The check selects no provider subject, email,
display-name or locale-preference value merely to establish pristine history.
It adds no personal-data store, profile-value hash or anonymity claim.

The operation is an internal prerequisite of the classified seed mutation, not
a new independently callable directory or sensitive-read audit class. An
independently callable or value-disclosing reader requires its own classification
before activation. Persisted SystemActor/version/history stamps are not
authenticated provenance: arbitrary SQL with application database credentials
can forge them without owner or bypass credentials. The check detects violations
by the closed admitted writer population and does not establish database-tamper
detection. [Database Standards](../standards/05-database.md#warm-seed-evidence-and-origin-adoption)
owns the canonical source, metadata projection and lifetime; existing personal
classification, diagnostic exclusion and fulfillment boundaries continue to
apply. Acceptance does not claim runtime proof or extend erasure authority.

Accepted [ADR-0081](../decisions/0081-fixed-seed-completion-before-origin-adoption.md)
adds a separate internal completion purpose for the fixed origin-adoption act.
Its owning-module readers may compare immutable content pins internally;
Identity selects retained lifecycle, Membership aggregate version, attribution
and finite relationship/child facts, without profile values or raw editor
evidence escaping. No global User/provider row, subject, email, credential or MFA
state is read. The retained local administrator predicate is not a fresh global
or provider eligibility attestation; marker 2 records historical qualified
adoption rather than current mutable-graph proof. No new persisted data category,
store, profile-value fingerprint or erasure privilege follows. Existing personal
linkage classification, sink exclusions and forged-history residual apply to
this separate purpose. [Database Standards](../standards/05-database.md#fixed-seed-completion-read-authority)
owns its closed projections, same-owner lifetime and repeat boundary; qualification
remains in the phase Status block.

### Erasure authority and first-writer prerequisites

- [Phase 03](../roadmap/phase-03-identity-admin.md#tenant-data-ownership-dsar-boundary-and-pii-classification)
  implements tenant-scoped DSAR export/erasure, separate global account closure,
  subject/actor mapping, request authority and audit redaction. Its first writer
  must account for every applicable reference in this inventory. This does not
  transfer those deliverables to Phase 11.
- [Phase 11](../roadmap/phase-11-production-hardening.md#data-operations) extends
  those workflows across later modules and retained copies, and owns purge,
  retention, backup, provider/diagnostic and operational reconciliation.
- Before either phase's first affected writer, its bounded decision names the
  subject mapping, permissible transformations, exact principal and minimum
  grants, immutable-fact treatment, dependency/deletion order, replay/deduplication
  floor and evidence of completion. No such authority or policy is chosen by this
  inventory. Ordinary SystemActor delivery and dispatcher credentials supply none.
- `learnstack_platform` has no grant on inbox or delivery payloads, a job's
  parameters or plan, or any outbox envelope column. It reads named metadata columns
  of `outbox_messages`, `event_deliveries`, `background_jobs` and
  `background_job_reservations` for the operator inspection of
  [ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md), and keeps
  `DELETE` on `outbox_messages` for the retention purge. `BYPASSRLS` bypasses policies,
  not SQL privileges, no-delete triggers or write-once facts. Any further authority
  change needs its own bounded decision and migration before the writer ships.
- Live/uncertain effects, reservation accounting, immutable execution evidence,
  monotonic progress and same-transaction MUST audit remain intact. Erasure,
  elapsed time and operator authority prove neither quiescence nor permission to
  reset replay or release capacity.
- Audit redaction currently permits only `actor_email`, `ip_address`,
  `user_agent`, `before_state`, `after_state` and `changes`.
  `actor_user_id` remains immutable and `metadata` is outside that grant
  ([Audit append-only enforcement](31-audit-subsystem.md#append-only-enforcement)).
  [ADR-0108](../decisions/0108-privileged-audit-redaction.md) § 6 decides the
  surviving actor, entity, causation and metadata references; this inventory does not
  claim that complete anonymisation works.

**Accepted identity fulfillment ownership — implementation remains P03-10.**
P03-10's Identity closure coordinator owns the authorized lifecycle transition
and raw-subject removal. The Audit redaction executor uses
`IUserReferenceLocator` to locate exact global failed-attempt paths by subject key
even when no User was committed, together with successful actor references and ADR-0077 authorization linkage. Its
request/result contract reports retained immutable linkage and the applicable
retention truthfully; it does not call the tombstone or subject key anonymous.
The key/actor tombstone serves indefinite anti-recreation, while audit copies
follow their per-row policy targets in [Audit Coverage](../standards/18-audit-coverage.md#retention).
This foundation contract does not widen metadata UPDATE grants. P03-10 settles exact
principal, minimum grants and participant completion before its first writer;
Phase 11 owns later purge, backup and retained-copy reconciliation operations.

### Right to Restriction of Processing

A learner can request that processing be paused while a dispute is resolved.
Tenant-service restrictions belong to their tenant or membership context.
[ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md#context)
assigns the first affected notification writer to Phase 08a and analytics
ingestion to Phase 09. Their decision passes specify storage, authority and
enforcement while preserving authorized access to the person's data. Central
marketplace processing follows the approved M5 purpose and rights scope.

### Right to Object

Specific to direct marketing under GDPR. Notifications module honours per-channel opt-out at the user level.

### Right to Data Portability

The export bundle is structured JSON suitable for machine reading. Future LTI / xAPI export is a natural extension.

## Consent Management

Consent is captured per purpose; the model lives in the Tenancy module:

- **Terms of service** — accepted at signup; version-pinned.
- **Privacy policy** — same pattern; tenant-specific URL.
- **Recording consent** — per-session (see [16-media-pipeline.md](16-media-pipeline.md)).
- **Marketing communications** — opt-in by default off; per-channel.
- **Analytics tracking** — opt-out post-MVP; honoured by the analytics ingestion layer.

Consent records are append-only; "I changed my mind" creates a new record with a different state, never edits the old one.

## Data Residency

LearnStack supports **one geographic region per deployment instance** for the MVP.
Tenants subject to data-residency obligations (Turkish data on Turkish soil, EU data
in EU, KSA data in KSA) are served by deploying a **regional instance** of the
platform; cross-region replication of tenant content is out of scope until enterprise
demand justifies it. The choice is documented in tenant onboarding.

### How "data residency" surfaces today

Per [ADR-0021](../decisions/0021-feature-based-entitlement.md), the entitlement
projection carries a `compliance.data_residency` cap:

```json
{
  "compliance": {
    "data_residency": {
      "forced": true,
      "region": "eu-west"
    }
  }
}
```

When the cap is set, the LearnStack admin surface refuses to enable any storage /
provider option whose region does not match. **Today the only enforcement is at the
deployment-mode-and-config level** — there is no runtime cross-region routing inside
a single LearnStack deployment. In practice:

| Deployment mode | Residency enforcement |
|-----------------|-----------------------|
| `SaaS` | Hub provisions the tenant on the regional instance whose `region` matches the plan's `data_residency.region`. Cross-region tenant moves are operator-driven (back up + restore in target region; not online). |
| `Dedicated` | The dedicated cluster is region-pinned at provisioning. Hub records the region in the entitlement projection; tenant-side admin sees it read-only. |
| `SelfHosted` | The customer chooses the deployment region. The signed license key can carry a `region` claim that LearnStack core validates against `IConfiguration["Deployment:Region"]`; mismatch refuses to start. |

### Per-component region pinning

Within a regional instance, the following components must run in-region:

- PostgreSQL primary + WAL archive.
- Valkey (entitlement cache, L1 invalidation).
- SeaweedFS / S3-compatible object storage (recordings, media).
- Meilisearch.
- Kafka.
- LiveKit SFU + Egress (a learner joining from another continent still has their
  media routed through the in-region SFU; this is acceptable latency-vs-residency
  trade-off; cross-region SFU is post-MVP).

Vault may run regionally **or** be replicated cross-region for operator-key
distribution — secret content is encrypted at rest, and the trade-off is operational
not residency-bound.

### Cross-region operations that remain centralised

Two flows legitimately cross regions:

- **LearnStack ↔ Hub** internal API. Hub may live in a single region (e.g. eu-west)
  while serving tenants in multiple regions. The contract surface is small,
  audit-friendly, and — by the first invariant of
  [ADR-0034](../decisions/0034-hub-contract-surface-invariant.md) — carries no tenant
  content, only plan / entitlement / licence metadata. Tenants whose plan forbids cross-region operator access are served by a
  region-local Hub instance (Hub federation is a Phase-11+ topic, not MVP).
- **Telemetry → centralised OpenTelemetry collector**. Trace and metric data can be
  shipped cross-region for unified observability; PII redaction in the pipeline keeps
  this clear of residency obligations. Tenants with stricter rules get a region-local
  collector with no upstream forwarder.

### Open questions (Phase 11+)

- Multi-region tenant pools where one tenant has learners across regions.
- Active-active region pairs with synchronous replication.
- Per-organization residency overrides within a single tenant (rare).
- Cross-region disaster-recovery RPO/RTO targets (`docs/runbooks/dr.md`, Phase 11).

These are tracked as Phase-11+ work and are not implementation blockers for the MVP.

## Processor Agreements

**Proposed marketplace impact (2026-10-01).** The arrangement below describes the
institution service. It is not an accepted legal-role assignment for central buyer,
order, fraud or support processing. [ADR-0049](../decisions/0049-institution-sites-and-course-marketplace.md)
requires a purpose-based role, consent, DSAR, retention, transfer and media-rights
decision before the first marketplace PII writer. Its
[scoping companion](34-course-marketplace-scoping.md#privacy-residency-and-media)
records those open boundaries; no new legal role or retention period is selected here.
M5 applies to platform buyers, both proposed seller types and marketplace staff.
Its data inventory distinguishes private seller and payment data from approved
profile fields and records the associated publication, export and erasure authorities.

For tenants subject to KVKK / GDPR, LearnStack acts as a **data processor** while the tenant is the **data controller**. The processor agreement template lives outside this repository (legal). Engineering-side commitments:

- Sub-processor list maintained in the tenant onboarding pack (Keycloak host, LiveKit host, S3 / SeaweedFS provider, email provider, SMS provider, payment provider).
- Sub-processor changes are notified to tenants 30 days in advance via the Tenancy module's notification channel.
- Security incident notification timeline: within 72 hours of discovery (GDPR Article 33 baseline).

## Operational Requirements

- **PII redaction in logs.** The Serilog enricher redacts structured properties
  whose names match the shared token matcher. `[PiiSensitive]` controls audit
  snapshots, not arbitrary log values or exception text; see
  [Observability](../standards/10-observability.md#errors).
- **PII redaction in error reports.** Sentry and local-file adapters redact
  matching `AdditionalTags` names. They retain exception messages and stacks;
  no whole-payload redaction or bypass-proof integration test is claimed.
  Callers must use fixed messages/closed descriptors. Phase 03 owns category
  handling at its first PII writer; Phase 11 qualifies diagnostic egress and
  retention before production use.
- **Encryption at rest.** Storage provider (S3 / SeaweedFS) + PostgreSQL volumes use the provider's at-rest encryption; specific configuration documented in [12-infrastructure.md](../standards/12-infrastructure.md).
- **TLS in transit.** [11-security.md](../standards/11-security.md) § Transport.
- **Backups.** Phase 11 owns retained backup/WAL handling and post-restore
  reconciliation against the [inventory](#durable-asynchronous-store-inventory).
  The existing propagation target remains the platform's RPO + one backup cycle;
  Phase 11 qualifies the mechanism. Source-row deletion does not prove removal
  from backups; Phase 02b delivers no nightly `delete-from-backups` job.
- **Subject-access timeline.** GDPR Article 12 requires response within 30 days. Engineering target: export bundle ready within 7 days of request; deletion completed within 30 days.

## Roadmap Touchpoints

- **Phase 03** — Tenant-scoped DSAR export/erasure, separate global closure and
  audit redaction, subject to the [first-writer prerequisites](#erasure-authority-and-first-writer-prerequisites).
- **Phase 04** — First content holding PII (page metadata, content entries with author fields). Categories declared.
- **Phase 07** — Learner portal adds PII-Behaviour. Its first such writer must
  integrate with Phase 03's export/erasure workflows.
- **Phases 08a–08c** — [Notification delivery](../roadmap/phase-08a-assessment-notifications.md#booking-notification-readiness),
  [booking and availability](../roadmap/phase-08b-scheduling.md#standalone-session-booking-readiness)
  and [attendance](../roadmap/phase-08c-classroom.md#attendance) can arrive before course
  enrollment. Apply participant, locator and retained-copy classification to each
  first person-referencing writer. Recording has separate consent and retention controls.
- **Phase 09** — Institution payment data and the applicable hold source. Qualify
  analytics ingestion under the restriction and objection rules above.
- **Phase 09a** — [M5](../roadmap/phase-09a-course-marketplace-pilot.md#decision-register)
  governs the first marketplace PII writer, including the decision on financial
  retention and a reachable rights path for [users without Membership](../roadmap/phase-11-production-hardening.md#marketplace-data-rights-readiness).
  Phase 09 and 09a coordinate before the earliest writer that can create a hold under
  [ADR-0106 § Decision, item 7](../decisions/0106-subject-data-requests-authority-and-status.md#decision).
- **Phase 11** — Complete the Phase 03 workflows across later modules and retained
  copies; decide purge/retention operations, backup reconciliation, sub-processor
  list, incident-notification runbook and KVKK / GDPR compliance review.

A separate data-protection runbook (`docs/runbooks/data-protection.md`) lands in Phase 11 and links to this architecture document.

## Risks

- **Deletion incompleteness.** Phase 03 must implement and test every applicable
  module's erasure response before its first writer; Phase 11 extends that
  coverage to later modules and retained copies. The event and coverage control
  described above are planned, not current implementations.
- **Backup re-introduction.** Phase 11 must qualify post-restore reconciliation
  and document it in its DR runbook; no current replay job or runbook is claimed.
- **Cross-tenant data in exports.** Phase 03's DSAR integration tests must prove
  that an export excludes another user's identifiable data before release.
- **Sub-processor surprise.** Adding a new sub-processor without notice breaks the processor agreement. The Tenancy module tracks the sub-processor list and emits a notice 30 days before any change.
- **Audit-vs-erasure tension.** Redacting the six permitted columns leaves immutable
  actor/entity/causation identifiers and causal metadata. Phase 03's bounded
  first-writer decision must reconcile those references with accountability; the
  existing redaction grant does not establish complete anonymisation.

## Revision-pinned custom-field privacy

[ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md)
classifies each definition revision explicitly; `PII-Sensitive` alone requires
purpose-specific personal consent. `None` does not automatically exclude a
subject-linked value from P03-10 fulfillment. Withdrawal withholds ordinary
disclosure but does not erase values or evidence. P03-10 owns fulfillment and
Phase 11 owns operational retention and backup purge.

All custom values, schemas, labels and notices are excluded as whole payloads from
diagnostics and audit snapshots/diffs. The Profile collection has static Sensitive
classification and whole-property redaction; consent links and keyed replay
fingerprints remain personal data. HMAC reduces guessing exposure without
anonymizing linkage. Physical expired receipt rows, WAL and backups remain in
inventory; key rotation and restore retain the keys needed by those rows and backups.
[Observability](../standards/10-observability.md#custom-field-diagnostic-boundary)
owns the required sink proof; acceptance is not implementation evidence.

### Provider-event subject references

**Derives from:** [ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md).

The [intake storage contract](../standards/05-database.md#provider-event-intake-storage)
owns retention/grants. P03-6 supplies subject-key and affected-User indexes on
receipts, subject lookup on retained targets and stable delivery IDs for transport
reconciliation. P03-10's locator/closure inventory includes those relations and
linked outbox, delivery, inbox and Audit rows. Hashes and identifiers remain PII.
An unbound problem has only its minimized source/interval locator, not a new
person directory. Receipt retirement cannot authorize removing tenant copies;
Phase 11 owns coordinated retained-copy purge. Neither exclusion from business
queries nor source history expiry proves erasure.
