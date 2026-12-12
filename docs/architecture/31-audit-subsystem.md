# Audit Subsystem

**Derives from:** [ADR-0033](../decisions/0033-audit-durability-model.md)
(supersedes [ADR-0016](../decisions/0016-audit-log-subsystem.md)),
[ADR-0044 (The Audit Write Path)](../decisions/0044-audit-write-path.md),
[ADR-0065 (Bounded Tenant Assertion Diagnostics)](../decisions/0065-bounded-tenant-assertion-diagnostics.md),
[ADR-0046 (Durable Event Delivery and Recovery)](../decisions/0046-durable-event-delivery-and-recovery.md),
[ADR-0057 (Transactional Event Production and Completion)](../decisions/0057-transactional-event-production-and-completion.md),
[ADR-0076 (Live Scoped Authorization)](../decisions/0076-live-scoped-authorization.md),
[ADR-0077 (Trusted Authorization Evidence)](../decisions/0077-trusted-authorization-evidence.md),
[ADR-0078 (Native Session Scope and Self Entry)](../decisions/0078-native-session-scope-and-self-entry.md),
[ADR-0079 (Bounded Identity Administration)](../decisions/0079-bounded-identity-administration.md),
[ADR-0017 (Tenant + Organization)](../decisions/0017-tenant-organization-hierarchy.md),
[18-audit-coverage.md](../standards/18-audit-coverage.md).

The audit subsystem captures and persists an append-only history of security- and
compliance-relevant operations across every LearnStack module. This document describes
the pipeline, the durability model, the data model, retention, redaction, and operational
concerns.

[ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md)
adds retained Keycloak account-history observations through frozen tenant targets,
ordinary outbox/inbox and the central MUST writer. This is not a tenant-login
assertion. Local expiry, unreceived refresh and outage-local logout still have
closed diagnostics only; no provider event is fabricated for them. No standalone
session audit API or atomic provider/BFF commit is introduced.
[Audit 18](../standards/18-audit-coverage.md#retained-provider-event-observations)
owns the typed evidence and outcome boundary.

## 1. Two durability classes

The single most important thing to understand about this subsystem is that **audit is not
one mechanism**. ADR-0016 treated it as one and inherited a contradiction: Standards 18
required MUST-class rows to be written in the same transaction as the change they record,
while ADR-0016 required that audit never block business logic. Under the shipped MediatR
order — `Validation → Logging → AuditLog → TenantContext → Authorization → Transaction →
OutboxFlush → Handler` — `AuditLogBehavior` wraps `TransactionBehavior` from the outside,
so its write lands **after** the business transaction has already committed or rolled
back. Both requirements could not hold.

Worse, once the corrected Row Level Security template from
[ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md) lands, an
audit insert executed outside that transaction runs with no `app.tenant_id` set. The
policy's `WITH CHECK` rejects the row, and a catch-and-log posture swallows the
rejection: the audit log would record nothing while reporting success. A silent, complete
audit failure is strictly worse than a loud one.

[ADR-0033](../decisions/0033-audit-durability-model.md) resolves it by splitting the
classes rather than reordering the pipeline:

| Class | Where the row is written | On failure | Rationale |
|---|---|---|---|
| **MUST**, with a business transaction — security, compliance, privileged access | **Inside the business transaction**, as one parameterised `INSERT` issued by `IAuditStore.WritePendingAsync` immediately before `COMMIT` | **Fail closed** — the transaction rolls back and the caller receives `503 audit_unavailable` | For these events the audit row *is* part of the operation's contract. "Platform admin read tenant B's learner records" with no audit row is an audit finding |
| **MUST**, with no committed business transaction — `denied` outcomes, security events raised outside MediatR, **and any request whose transaction rolled back or whose commit outcome is unknown** | **Standalone**, through `IAuditStore.WriteStandaloneAsync`, on a connection outside the business transaction: `BEGIN;` `set_config('app.tenant_id', …)` **and** `set_config('app.organization_id', …)`; `INSERT; COMMIT` | **Fail closed only where there is something to fail closed on.** The `503 audit_unavailable` replaces the response when the operation would otherwise have **succeeded**; a row recording an operation that is already being **refused** keeps its own 403 / 404 ([ADR-0033 Amendment 1](../decisions/0033-audit-durability-model.md)). Either way the failure logs at `Critical`, increments the standalone-write-failure counter and marks the audit health check unhealthy | There is no business transaction to ride, or the one that existed is gone. The row must still satisfy `audit_log`'s `WITH CHECK` — **both** halves of it, since the table is org-scoped — so it announces both session variables on its own terms. Reusing the *business* connection here would be a defect: a row written inside a transaction that is about to roll back rolls back with it |
| **SHOULD / MAY** — operational, diagnostic | Outside any business transaction, best-effort, same standalone shape | Logged and dropped; the accepted loss is written down in the module's matrix, not assumed | Losing "course renamed" costs a support conversation |

**Named standalone admission exception — Accepted 2026-10-20.**
[ADR-0065](../decisions/0065-bounded-tenant-assertion-diagnostics.md) admits at most
600 authenticated rejected-assertion write attempts per independently defended
host tenant per API instance in a first-request-anchored monotonic minute. A
singleton `TenantAssertionAuditBudget` in API/Tenancy shares accounting across
scoped recorders, actors, sources and dimensions. Failed writes spend allowance;
suppressed occurrences make no store call and cannot extend the window. Each
retains its refusal, mismatch count and exactly one attributed Warning (4006
rather than normal 4001). Admitted events remain MUST-class with the table's
standalone failure semantics. This is event admission, never a tenant
`AuditConfig` override or a change to general mutation MUST durability.

An attacker can exhaust that allowance and remove later actors' durable evidence
for the window. Warnings/counters remain, with explicitly unbounded aggregate
log volume. Anonymous bursts and tenantless refusal behavior remain separate.
There is no independent tenant-registry cap; known host tenants bound keyspace,
expired-only sweeps inspect at most 128 entries per call, and no timer or disposal
owner is added. ADR-0065 owns the illustrative nominal 864,000 rows/24h/tenant/instance
steady-saturation rate (not a calendar-day hard cap) and assumed storage costs;
Phase 11 owns measured capacity and distributed admission.
Implementation and local proofs are delivered and merged; the
[P02b-5 merge closeout](../roadmap/phase-02b-delivery-log.md#p02b-5-merge-and-closeout-2026-10-20)
owns final-source qualification. Production capacity remains unqualified.

**A granted read-sensitive query rides the first row, not the second.** It used to sit
in the standalone class, on the reasoning that a read opens no transaction. Packet 6
shipped `TransactionBehavior` without a request-kind gate — it opens the ambient
transaction for everything that reaches step 6, reads included, because a read needs the
`SET LOCAL` as much as a write does — so the durable path is the one a granted read takes
([ADR-0033 Amendment 2 § 7](../decisions/0033-audit-durability-model.md)).
`WriteStandaloneAsync` is reached by three shapes and only these: a short-circuit at step
4 or 5 — a refusal at step 1 writes no row, because validation runs outside the audit step
and nothing has been classified yet; a non-MediatR caller, of which `AuditingTenantAssertionRecorder` is the one
Packet 9 ships — `TenantAssertionMiddleware` detects the mismatch and names no store, and
the distinction is the architecture rule `Assertion_Recorder_Is_The_Only_Writer_Of_Its_Audit_Slugs`
enforces; and the reconcile step after a `RolledBack` or `Indeterminate` outcome.
`EnterPlatformAdminScope(reason)` is **not** among them: its row takes the fourth write
method, `IAuditStore.WritePlatformScopeAsync`, on the scope's own platform-role connection
and **before** the operation runs — so an operation that later fails is still recorded
([ADR-0044 § 10](../decisions/0044-audit-write-path.md),
[ADR-0033 Amendment 2 § 6](../decisions/0033-audit-durability-model.md)). None of the
other three could serve it: the row runs on a connection the request path does not own, as
a role the other three never use, and ahead of what it describes. A step-4
short-circuit reaches it only when a tenant is decidable — the ceiling refusal on a
*resolved* context does, the `tenant_mismatch` refusal of an unresolved one does not,
because § 7's fourth case leaves it with no tenant to write under.

The single most important consequence: **"written" is not "committed".** The
in-transaction `INSERT` at step 6 becomes durable only when `COMMIT` returns. Between the
two, a constraint violation, a lost connection, or — far more commonly — a handler that
calls `SaveChanges` and then returns `Result.Fail(...)` takes the audit row away with the
business row. A per-request "consumed" flag cannot observe that: the flag lives in a DI
scope and a database rollback does not touch it. `TransactionExecutionCoordinator`
therefore reports the commit boundary explicitly — `Committed`, `RolledBack` or
`Indeterminate` — on the owning UoW frame. `AuditExecutionCoordinator` reconciles
at the outermost audit frame, writing non-durable MUST intents standalone. The
two ownership questions are distinct.

Redaction, projection and external fan-out happen after the commit, reading the committed
row; none of them updates it. ADR-0016's "audit never blocks business logic" is preserved
for that second stage and withdrawn for the first.

### Accepted global identity audit extension

Jointly Accepted [ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md) /
[ADR-0073](../decisions/0073-scoped-membership-and-identity-data-foundation.md)
extend the common owner in P03-1 Step 3 with `WriteGlobalIdentityPending` and
`ReconcileGlobalIdentity`, alongside the six existing ordinary/platform/event/job
seams. The trusted-evidence extension below supplies two further writes. Exact
method/call-site controls and actual app-role positive/planted proofs qualify
the global extension. The [Phase 03 Status block](../roadmap/phase-03-identity-admin.md)
owns current qualification and review state.

`PreparedGlobalIdentityOwner` binds the verified authority/subject, source and
physical connection/transaction/generation under a distinct global authority
kind. It serializes and freshly checks the subject before allocation or an
audit intent; an existing binding returns without a mutation intent. Only
serialized absence enters the common typed audit/capture entry. The single-use
`GlobalIdentityCreationReference` supplies the exact audit key to the deferred
User handler; the common transaction owner consumes the prepared handle and
reports the actual commit boundary. No tenant/global joining, synthetic tenant
context, private Identity writer or handler-owned capture manipulation is admitted.

The typed global creation attribution flows through `AuditIntent`, captured
attribution and `AuditDraftComposer`. Central composition supplies immutable
metadata and exact creation references for success and non-success; callers
receive no arbitrary metadata/draft writer. Reciprocal User/success witnesses
are forced before commit; evidence APIs return only an exact Boolean match, and
a duplicate-key error proves neither matching evidence nor business commitment.
Unknown acknowledgement keeps the possible indeterminate pair and independent
bounded reconciliation. A non-success row proves only its own durability, never
User absence or business success. Bootstrap actor is NULL, seed adoption uses
SystemActor, and proposed target remains distinct.

The sentinel global class is exactly `identity.user.create`, MUST/SecurityEvent,
with NULL organization and closed source; it never announces a tenant sentinel.
Classification uses the central baseline directly, without tenant overrides or
assertion suppression. The [Database standard](../standards/05-database.md#proposed-global-central-audit-branch)
alone owns canonical typed fields, metadata, grants, policy/function/evidence
predicates and global writer signatures. The [Identity matrix](../modules/identity/audit.md)
owns the one operation row. Subject keys/targets remain linkable personal data;
P03-10 owns locators and truthful retained-copy fulfillment, not this schema step.
`Global_Identity_Creation_Uses_The_Common_Audit_Owner` is implemented in
`IdentityAuditConventionTests` / `GlobalIdentityBootstrapTests`. Physical
COMMIT fault twins, reciprocal preflight refusal and exact duplicate evidence
remain separate from source inspection.

### Accepted trusted authorization evidence extension

**Central evidence and completion barriers are implemented.** ADR-0077 adds one
central denial owner beside ordinary plural resource intents. Off and best-effort
operation classifications cannot remove this separate MUST event. HTTP rejection,
application/resource refusal and absorbed nested denial retain the exact distinct
populations in [Standard 18](../standards/18-audit-coverage.md#trusted-authorization-evidence),
which owns the full contract rather than the ordinary-resource sketches below.

The actual owner enforces a pre-success barrier: unresolved denial events commit
atomically with otherwise-successful ReadWrite business work; ReadOnly/ownerless
success waits for standalone acknowledgement. A joiner never acknowledges or
clears the population, and normal capture's Committed state cannot suppress it.
Failure prevents outer success before commit/disclosure. An actual refused caller
retains its 403/404. There is no finally-only successful-commit gap or durable
recovery queue for an uncompleted refusal lost before any event write commits.

The central owner freezes one occurrence reference, decision time and complete
draft. Its confined store methods reuse the sole INSERT/binder and verify only
expected-key duplicates against the entire captured row in a clean scoped read
transaction. This proves the denial event, never an uncertain business COMMIT.
Ordinary resource reconciliation keeps its different-timestamp contract.
[Standard 05](../standards/05-database.md#authorization-and-evidence-source-ledger)
owns auxiliary source/cleanup capacity and topology; no global function, sentinel,
bypass, additional SELECT grant or second Identity audit store follows.

Typed immutable source provenance reaches the central composer, then the existing
columns and versioned authorization metadata. No handler dictionary or enrichment
UPDATE exists. Standard 18 owns field/source limits and per-row retention targets;
[Data Protection](23-data-protection.md#accepted-authorization-evidence-linkage)
owns retained linkage and P03-10 fulfillment. The actual central owner, typed
snapshot and confined source/store methods are wired together with live policy
in the API composition. The
[Phase 03 Status block](../roadmap/phase-03-identity-admin.md) owns current
qualification and review state.

### Accepted native scope and administration extension

ADR-0078/0079 extend these common owners; acceptance defines the contract and
does not qualify an unimplemented writer. The
[Phase 03 Status block](../roadmap/phase-03-identity-admin.md) owns activation and
runtime proof. The Identity/Tenancy audit matrices own exact request/operation
classifications rather than another Identity-specific audit subsystem.

Actual global User creation retains the prepared owner and typed common global
creation seam. Existing-binding lookup declares no second creation event;
declared failed/indeterminate attempts retain central reconciliation. Initial
context selection and explicit switching separately commit MUST
`identity.membership.admit_session_scope` through the ordinary ReadWrite
audit/transaction owner. Its successful row proves API admission only, not
browser cookie delivery or continuing session authority.

Ordinary refresh uses ADR-0078's unchanged-context `ValidateRefreshedScope`
check: Off GET self supplies association evidence for the new held access token,
then Off AccountSite verifies that same token against the unchanged native
candidate and actual host. This check does not call the admission POST or write
another admission security event. GET self/contexts and own-capability previews
remain explicitly Off navigation, without removing independent denial evidence.

Protected administration mutations and fixed seed-origin adoption keep their
declared resource intents on the state-changing transaction. Default selection
attributes the changed Tenant root; a topology-adoption marker and mapping
projection commit with their plural MUST intents. A protected receipt replay
instead performs fresh authorized MUST receipt-read auditing before disclosing
stored bytes. It never repeats the original mutation's audit as new evidence.
The [Database contract](../standards/05-database.md#p03-3-storage-and-replay-contract)
owns durable outcome/target binding; the central denial contract above still
owns failed disclosure evidence and pre-success barriers.

Admission/replay references remain personal linkage under
[Data Protection's inventory](23-data-protection.md#accepted-native-entry-and-protected-receipt-inventory).
Retention periods are policy targets, with automatic purge owned by Phase 11.
Local BFF expiry, cookie receipt and provider/BFF atomicity are not newly audited
durability guarantees.

### Confined event-terminal audit

**ADR-0046 fifth seam implemented in P02b-2 Step 2; both review rounds complete.**
Existing four delivered writes
retain their contracts. The new narrow method is:

```csharp
IAuditStore.WriteEventTerminalAsync(
    AuditEntryDraft draft,
    EventTerminalTransition transition,
    DbConnection connection,
    DbTransaction transaction,
    CancellationToken cancellationToken);
```

A successful fenced terminal `UPDATE ... RETURNING` alone mints the immutable
restricted witness. It binds actual stored tenant/org/event, acquisition,
producer/subscriber kind, closed reason, attempts, optional subscription ID and
live connection/transaction. The store checks declared MUST/SecurityEvent
operation, draft identity and transaction before INSERT, opens/commits nothing
and remains the sole audit SQL writer. Mismatch rolls back both state and audit.
GUCs cannot bind a bypass INSERT; real tenant/org/event/transaction mismatch proofs
and a matching organization-scoped positive control are required.

P02b-2 supplies `platform.outbox.dead_letter`; P02b-3 Step 4 implements and
registers `platform.delivery.dead_letter`, both off-path under Tenancy. The
subscriber witness binds the actual tenant/subscription/event tuple and uses a
validated attempt trace without causal-envelope or payload SELECT. Outcome success
describes terminal state, not publication. Producer terminal audit omits invalid
causal fields in favor of a fresh validated attempt trace. The operator's reset of a
dead-lettered row is a sibling seam, `WriteOperatorRecoveryAsync`
([ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md)): its witness
carries the admitted operator and the fence before and after, the row names the real
event tenant with no actor and no ticket, and the outbox role needs no new policy arm
because it bypasses row security and already holds `INSERT`.
Absent optional causal IDs are valid and do not alone invalidate the stored trace.
Closed terminal values use bounded metadata; `Reason` stays for platform entry.
Audit failure retains terminal work for retry without delivery; uncertain COMMIT
is reconciled before retry and cannot duplicate a completed terminal audit.

The platform scope's intent seam, `WritePlatformOperatorIntentAsync`
([ADR-0044 Amendment 18](../decisions/0044-audit-write-path.md)), is the sibling for an
operator act whose effect is outside the database: the scope handle's checkpoint writes
the intent row on the operation's attempt slug with the outcome `indeterminate`, commits
it, and only then lets the provider be called; the result row follows on a fresh
transaction. An effect that fails afterwards leaves the intent row standing, and the
result row is refused before an intent that its operation declares.

The existing outbox role gains audit INSERT-only in the Audit chain, with exact
grants owned by [Database Standards](../standards/05-database.md#grant-matrix).
Routine confined poll/claim/mark uses the accepted bounded audit exemption;
platform-admin pre-entry audit and other bypass operations are unchanged.
P02b-3 Step 3 adds inbox/delivery machinery to capture exclusions, because explicit
intents audit business effects; retry/completion bookkeeping is not another root.

## 2. Pipeline overview

```mermaid
flowchart TB
    Cmd["Command / Query / Action"] --> Behavior["AuditLogBehavior (step 3)<br/>AuditExecutionCoordinator: DECIDE"]
    Behavior --> Config["IAuditConfigService.ClassifyAsync<br/>in-process catalogue + cached audit_config<br/>(no request-path DB read)"]
    Config -->|"not in the catalogue"| Closed["REJECT<br/>audit_unclassified_operation"]
    Config --> Intent["MUST-class: park ONE INTENT PER audited<br/>(resource, operation) in IAuditStateCapture<br/>(no DbContext)"]
    Intent --> Tx["TransactionBehavior (step 6)<br/>TransactionExecutionCoordinator: BEGIN; announce"]
    Tx --> Handler["Handler + OutboxFlush<br/>DbContext.SaveChangesAsync (1..n)"]
    Handler --> Capture["AuditChangeTrackerInterceptor<br/>snapshots every Added/Modified/Deleted entry<br/>into IAuditStateCapture (writes nothing)"]
    Capture --> Write["WRITE — IAuditStore.WritePendingAsync<br/>owning frame only; every pending intent<br/>on the ambient transaction"]
    Write --> Commit[("COMMIT — business rows + MUST audit row,<br/>atomically, with app.tenant_id set")]
    Commit -->|"CommitAsync returned"| Ok["state := Committed"]
    Commit -->|"rolled back / commit faulted"| NotOk["state := RolledBack | Indeterminate"]
    Ok --> Recon["RECONCILE — outer AuditExecutionCoordinator"]
    NotOk --> Recon
    Recon -->|"state = Committed"| Done["nothing to do — the row is durable"]
    Recon -->|"anything else, MUST"| Standalone["IAuditStore.WriteStandaloneAsync<br/>own transaction, real outcome"]
    Recon -->|"SHOULD / MAY"| Best["IAuditStore.WriteBestEffortAsync"]
```

This diagram describes ordinary resource intents; the Accepted denial population
uses the separate pre-success barrier above.

Read as text — **decide → write → reconcile**. At step 3 the behavior classifies the
request from in-process state and, for MUST, parks one intent per audited
`(resource, operation)` in the scoped `IAuditStateCapture`; it opens no transaction and
touches no `DbContext`. Step 6 delegates to `TransactionExecutionCoordinator`,
which opens the ambient transaction and announces before handler dispatch under
[Security's sequencing rule](../standards/11-security.md#the-rule). The interceptor
captures each flush and writes nothing. On its owning UoW frame, the coordinator
calls `IAuditStore.WritePendingAsync` before commit and reports the actual boundary.
The outermost `AuditExecutionCoordinator` then reconciles non-durable MUST rows
standalone with the real outcome; SHOULD/MAY use the best-effort outbound path.
P02b-1 Step 3 delivers ADR-0057's owner-only domain drain before MUST audit/commit.

Five components, separated concerns:

1. **`AuditChangeTrackerInterceptor`** — runs inside `DbContext.SaveChangesAsync`, walks
   the ChangeTracker, snapshots every entry in state `Added`, `Modified` or `Deleted`
   minus a named exclusion list (§ 3) into `IAuditStateCapture` — one capture per
   aggregate, with the entities it contains folded in (§ 3). It **never** constructs
   an `AuditEntry` and never inserts one. Making it the writer would work in EF Core terms
   but would leave two questions unanswerable: which of several flushes in one transaction
   owns the row, and how the audit type gets mapped into every module's `DbContext`
   without inverting the dependency direction (see § 7 and
   [ADR-0033 § Implementation Notes](../decisions/0033-audit-durability-model.md)).
2. **`IAuditStateCapture`** — the scoped (per-request) audit state: the entity snapshots,
   the ordered list of pending MUST-class intents, and the ambient transaction's
   lifecycle state.
3. **`TransactionExecutionCoordinator`** — owns announcement, producer enrollment,
   completion and durable audit write/state reporting on its owning UoW frame.
   `TransactionBehavior` is the step-6 request-mode adapter to this shared entry.
4. **`AuditExecutionCoordinator`** — classifies, attributes intents and outcomes,
   catches/rethrows unexpected failures and reconciles in `finally` at the
   outermost capture frame. `AuditLogBehavior` remains its step-3 request adapter.
   The same entry serves direct owners and P02b-3 Step 3's delivery executor;
   Step 5 activates both real defaults with Off-classified coordinators and nested
   MUST-classified initializer commands.
5. **`PlatformAdminScope`** — the one writer outside the pipeline. `EnterAsync` records
   `platform.admin_scope.enter` through `IAuditStore.WritePlatformScopeAsync`, on the
   scope's own platform-role connection and transaction, **before** the operation runs
   (§ 7 and [ADR-0044 § 10](../decisions/0044-audit-write-path.md)). It is not four
   components but five in the shipped tenant/platform lifecycle. This platform
   population carries `TenantId.PlatformSentinel`; the separately accepted global
   identity population uses its qualified prepared owner in Step 3 above.

## 3. The interceptor

```csharp
namespace LearnStack.Infrastructure.Audit;

public sealed class AuditChangeTrackerInterceptor : ISaveChangesInterceptor
{
    private readonly IAuditStateCapture _capture;

    public AuditChangeTrackerInterceptor(IAuditStateCapture capture) => _capture = capture;

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        var ctx = eventData.Context;
        if (ctx is null) return ValueTask.FromResult(result);

        // WHAT THIS LISTING ELIDES. The shipped class runs one body, Capture(DbContext),
        // from both SavingChanges hooks, and before describing anything it folds every
        // contained entity into its aggregate root — one capture per aggregate, with the
        // member's changes under the root's pointer (§ Contained entities, below). The loop
        // here keeps the two things this section is about: which entries are captured, and
        // what a capture holds. The file is the authority for the rest.
        foreach (var entry in ctx.ChangeTracker.Entries())
        {
            if (!IsCaptured(entry)) continue;
            _capture.Add(Describe(entry));
        }
        return ValueTask.FromResult(result);
    }

    // EVERY tracked write, minus a closed exclusion list. NOT "AuditableEntity<>
    // descendants": that predicate is withdrawn by ADR-0044 § 7, because the modules
    // ship plain entities with no such base class — Audit Coverage § Required
    // Behaviours names them and their classes. The MUST-classified ones among them
    // would have carried empty snapshots, and the host mapping is the one the Tenancy
    // matrix singles out as mattering most.
    //
    // Excluded BY NAME, not by type: LearnStack.Infrastructure.Audit may not reference a
    // module assembly (CoreInfrastructure_DoesNotDependOn_AnyModule); AuditEntry and
    // AuditConfig are module types.
    private static readonly HashSet<string> Excluded =
    [
        "OutboxMessage",   // its payload IS the audited event; the row is machinery
        "InboxMessage",    // transport completion identity, not a business root
        "EventDelivery",   // retained envelope and retry/completion machinery
        "IdempotencyKey",  // request plumbing
        "AuditEntry",      // the audit tables themselves — unreachable anyway, since the
        "AuditConfig",     //   store writes parameterised SQL and never a DbContext
    ];

    private static bool IsCaptured(EntityEntry entry) =>
        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
        && !Excluded.Contains(entry.Metadata.ClrType.Name);

    private static CapturedEntityChange Describe(EntityEntry entry)
    {
        // Build Before/After snapshots and the per-property diff, and run the PII gate and
        // the size gate below on every value emitted.
        //
        // FOUR PROPERTIES ARE LEFT OUT: TenantId, CreatedAt, UpdatedAt and Version.
        // The first is the row's own tenant_id, so repeating it says nothing; the other
        // three move on every write, so a diff carrying them buries the property that
        // actually changed under three that always do. The soft-delete pair is
        // deliberately NOT among them — DeletedAt moving is the whole content of a soft
        // delete, and DeletedBy is who did it.
        //
        // These are EF MODEL PROPERTY NAMES, not column names, because the filter matches
        // on property.Metadata.Name. The concurrency token's column is row_version and its
        // property is Version, and an entry spelled for the column excluded nothing at all
        // on any shipped aggregate.
        //
        // A value is emitted as JSON decided by its COLUMN, never by its content: a jsonb
        // column passes through verbatim, everything else is serialised. Deciding from the
        // value retypes ordinary text whose content happens to parse — a varchar display
        // name of "[1,2,3]" would become a JSON array — and emits escapes jsonb refuses,
        // failing the INSERT inside the business transaction.
        //
        // AND THE VALUE IS THE ONE THE COLUMN HOLDS, not the one the entity holds: a
        // converted property's model value and provider value are different objects with
        // different shapes, so every value goes through the property's ValueConverter
        // first. Measured: a LocalizedText display name stores
        // {"en":"Vocabulary Card","tr":"Kelime Kartı"} and serialises from its CLR side as
        // {"Locales":["en","tr"]} — which records which languages exist and none of the
        // text. That path also unwraps a Vogen identifier to its Guid and renders an
        // enum mapped by HasEnumAsText() as the member name the column stores, so an
        // audit row and the table it describes cannot disagree. entity_id goes through the
        // same converter for the same reason — it is what a reader joins on.
        //
        // AND A VALUE POSTGRESQL CANNOT HOLD BECOMES AN EXPLICIT MARKER rather than
        // failing the write: a NUL or an unpaired surrogate cannot live in a text column
        // and cannot be parsed by the jsonb input function even escaped (22P05, measured).
        // Such a value is one no column holds — the business write carrying it fails too —
        // and the audit write must not fail with it, because the audit write is what
        // records that the business write failed. The marker is
        // {"_unstorable": true, "reason": …, "chars": n}, on the size cap's precedent:
        // never a silent substitution.
    }
}
```

The interceptor's job is **capture only**. It returns the unmodified
`InterceptionResult`, adds nothing to the context, and issues no SQL. It runs once per
flush, and a MUST-class command may flush more than once inside one transaction — which
is precisely why audit rows are not built here. `TransactionExecutionCoordinator`
composes them
once, after the last flush and before `COMMIT`, so the snapshots are complete regardless
of how many times the handler saved.

**It sees what the `ChangeTracker` holds, and nothing else**
([ADR-0044 § 7](../decisions/0044-audit-write-path.md)). EF Core's set-based writes —
`ExecuteUpdate`, `ExecuteDelete`, `ExecuteSql*` — change rows no entry describes, so an
operation written that way commits a row with no `before_state`, no `after_state` and no
`changes`, and nothing fails. Backend source uses none of them, and
[`No_Set_Based_Write_Bypasses_The_Audit_Capture`](../standards/21-architecture-tests-catalogue.md#no_set_based_write_bypasses_the_audit_capture)
keeps it that way. Hand-written SQL is the visible exception
[Database Standards § Raw SQL](../standards/05-database.md#raw-sql) governs.

### Two gates run inside the capture

Both run before anything reaches `IAuditStateCapture`
([ADR-0044 § 8](../decisions/0044-audit-write-path.md)); after the buffer there is no
second place to catch either.

- **PII.** A property carrying the SharedKernel `[PiiSensitive]` attribute, or whose name
  matches the shipped `SensitiveTokenCatalog`, has its **value** replaced with
  `SensitiveTokenCatalog.RedactedValue` in `before`, `after` and `changes`. The corpus
  names the constant and never the string, because the shipped value is `***REDACTED***`
  and a second literal would make a log line and an audit snapshot disagree about what a
  redacted value looks like. The property is **not dropped**: the
  diff must still record *that* it changed.
- **Size.** Each of `before_state`, `after_state` and `changes` is capped by Packet 8's
  `JsonValue.MaxRowBytes` (256 KiB). Above the cap the value becomes an explicit elision
  record — `{"_elided": true, "bytes": <n>, "sha256": "<hex>"}` — never an empty object
  and never a silent truncation. **The elision preserves the column's JSON type.**
  `changes` is an array on both sides of the cap, so an elided `changes` is
  `[{"_elided": …}]` and not a bare object; `before_state` and `after_state` are objects
  on both sides, so theirs is the object form. A reader that has to branch on the shape
  before it can tell whether it is looking at a diff is a reader that gets it wrong once,
  and the Phase 06 diff viewer and the per-module `IUserReferenceLocator` (§ 10) both
  parse this column.

`audit_blob_id` is **struck from the corpus.** It exists in no DDL, names no blob store,
and the elision record is what the one sentence that mentioned it was reaching for.

### The `changes` shape

`changes` serialises as a JSON **array** of `{ path, before, after }` — never the
polymorphic object-or-array shape ADR-0016 described. One shape, for every entity kind, on
both sides of the size cap.

`path` is **instance-qualified**: `/{EntityType}/{EntityId}` followed by an RFC 6901 pointer
into that instance's snapshot — `/TenantContentType/0190…/Status`, and for a contained
entity `/TenantLevelTaxonomy/0190…/Items/b2/DisplayName`, which is exactly where the band
sits in the root's `after_state`. Every reference token is escaped as RFC 6901 requires, so
a composite key's `/` is `~1`. Qualified by type alone the pointer could not say which of
two instances moved, and a publication's row carries two: the successor activated and the
incumbent retired ([ADR-0044 Amendment 6 § 5](../decisions/0044-audit-write-path.md)).

### Contained entities are captured with their aggregate

A captured entity that is **not** an `IAggregateRoot<>`, and that exactly one relationship
reaches through a navigation on its principal — the `HasMany(t => t.Items)` each module
already writes to express its aggregate boundary for EF — is **folded into its root's
capture** rather than captured on its own. Its field changes join the root's diff under a
pointer through the navigation's name and its own key within the root (its primary key minus
the columns that point at the root) — `/TenantLevelTaxonomy/0190…/Items/b2/DisplayName` — so an
added or removed band is in `changes` either way. Captured on its own it carried a type name no
intent declares, the composer dropped it, and a taxonomy's row recorded none of the bands the
tenant authored ([ADR-0044 Amendment 6 § 4](../decisions/0044-audit-write-path.md)).

**Membership goes into the snapshot only where it is known to be complete** — for a root
created in this request, which contains exactly what was tracked with it, for as long as the
tracker still holds every member it was seen with; the interceptor remembers such a root
because EF reports `IsLoaded = false` for a new entity even after it is saved. Its
`after_state` then lists every contained entity under the navigation's name:
`"Items": { "a1": { … }, "b2": { … } }`. For any other root the collection is left out of
both snapshots as unknown. `IsLoaded` is not evidence of completeness: a filtered `Include`
sets it over a partial collection, and trusting it recorded a three-band taxonomy as owning
one — measured on PostgreSQL. Neither is creation once a member has left the tracker without
being deleted — detached, or the tracker cleared and the root attached again alone: its row
stays, so the root reads as unknown for the rest of the request (measured the same way: three
bands saved, two detached, the root renamed — the row said one). A deleted member is no loss,
because the save that deletes it is captured while it is still tracked. So a root read without
its collection is never recorded as owning nothing, nor one read with part of it as owning
only that part. A contained entity whose
root is not tracked is captured on its own rather than dropped. `TenantLocale` and
`TenantFeatureFlag` fold into `Tenant` by the same rule.

### Where it is attached

`AddModuleDbContext` is the wiring site: it resolves
`IEnumerable<ISaveChangesInterceptor>` from the provider and passes them to
`AddInterceptors` beside the shipped `TenantContextGuardInterceptor`, which is what
reaches every module `DbContext` from one place rather than from each module's
registration. **Registering an `ISaveChangesInterceptor` in DI does not attach it** —
measured against this repository's hand-built options shape, for both interceptor kinds
and whether registered as `IInterceptor` or by its own type.

## 4. The scoped buffer

```csharp
namespace LearnStack.SharedKernel.Audit;

public enum AuditIntentState
{
    None,                  // no MUST-class intent for this request
    Pending,               // declared at step 3; nothing written yet
    WrittenInTransaction,  // INSERTed on the ambient transaction — NOT yet durable
    Committed,             // the ambient transaction committed; the rows are durable
    RolledBack,            // the ambient transaction rolled back; the rows are gone
    Indeterminate,         // COMMIT faulted; the server-side outcome is unknown
}

public interface IAuditStateCapture
{
    IReadOnlyList<CapturedEntityChange> Changes { get; }
    void Add(CapturedEntityChange change);

    // ONE INTENT PER audited (resource, operation), in declaration order — not one per
    // request. ProvisionTenantCommand declares two, tenancy.tenant.create and
    // tenancy.organization.create, and the Tenancy matrix classifies both MUST.
    IReadOnlyList<AuditIntent> Intents { get; }

    // The commit boundary is one fact about one transaction, so one State serves however
    // many intents the scope holds.
    AuditIntentState State { get; }
    bool HasOpenFrame { get; }              // scoped audit ownership, not UoW ownership

    // FRAMES. The common coordinator opens one per classified invocation, request
    // or direct handler, and closes it on every way out (§ 5). An
    // intent belongs to the frame that declared it and a capture to the frame innermost
    // when its flush ran, so a row is composed from its OWN request's writes; closing a
    // frame records what that request returned on the intents it declared (ADR-0044
    // Amendment 6 § 3).
    IReadOnlyList<CapturedEntityChange> ChangesOf(AuditIntent intent);
    void OpenFrame();
    void CloseFrame(AuditIntentResult result);

    void DeclareIntent(AuditIntent intent); // AuditExecutionCoordinator; appends
    void MarkWrittenInTransaction();        // IAuditStore.WritePendingAsync
    void MarkCommitted();                   // transaction coordinator, OWNER ONLY
    void MarkRolledBack();                  // transaction coordinator, OWNER ONLY
    void MarkIndeterminate(Exception cause);// transaction coordinator, OWNER ONLY

    void Clear();                           // outermost audit coordinator, once
}

// The unit of declaration: minted at step 3, drained at step 6, and re-written standalone
// by the reconcile step. TenantId is NON-NULLABLE and OrganizationId is the organization
// the ambient transaction announces — both resolved by AuditLogBehavior at step 3, which
// is the only place all four of § 7's cases are decidable, and carried here because
// WritePendingAsync takes only the unit of work and the store never resolves a tenant
// itself ([ADR-0044 Amendment 3 § 2](../decisions/0044-audit-write-path.md)). A request
// with no decidable tenant declares no intent, which is how § 7's fourth case — "no row"
// — is enforced before anything can be written rather than after.
//
// EntityType is the aggregate the row is about, from the catalogue entry, and is what
// fills entity_type / entity_id. The composer takes the captures of that type made by the
// intent's own request. entity_id is the SUBJECT instance — SubjectId when the handler
// designated one through IAuditSubject, otherwise the one instance captured, and two
// undesignated instances are refused rather than guessed between. before_state is the
// subject's EARLIEST capture's BeforeJson and after_state its LATEST one's AfterJson — the
// merge is not hypothetical, ProvisionTenantCommand captures Tenant twice — and `changes`
// is every capture of the type in capture order, so a retired incumbent stays on the
// record ([ADR-0044 Amendment 5 § 2, Amendment 6 § 1](../decisions/0044-audit-write-path.md)).
//
// ActorUserId and CorrelationId are read here, at step 3, beside the tenant, so both
// writers carry them: the principal the request carried, or null — never a substituted
// SystemActor ([ADR-0044 Amendment 6 § 2](../decisions/0044-audit-write-path.md)).
public sealed record AuditIntent(
    AuditEntryId Id,
    TenantId TenantId,
    OrganizationId? OrganizationId,
    UserId? ActorUserId,
    string? CorrelationId,
    string ModuleName,
    string Operation,                       // {module}.{resource}.{verb}
    OperationType OperationType,
    OperationClass OperationClass,
    Type? EntityType,                       // the aggregate the row is about, or null
    DateTimeOffset DeclaredAt)
{
    public string? SubjectId { get; init; }            // IAuditSubject.Designate, or null
    public AuditIntentResult? Result { get; init; }    // set when its frame closes
}

// What the declaring request returned: Succeeded, Refused(denied | failed, key), or Thrown.
// The in-transaction row takes it (none = the owner's own request, which succeeded); a
// reconciled row takes a returned refusal first, then `indeterminate` for a COMMIT in
// doubt, then `success` only for a request that succeeded in a transaction that committed,
// and `failed` otherwise (ADR-0044 Amendment 6 § 3).
public sealed record AuditIntentResult(AuditOutcome Outcome, string? ErrorKey, bool Threw);

// The port a handler names its row's subject through, when it writes two instances of the
// aggregate its operation declares — a publication retires the incumbent and activates the
// successor. The same scoped instance as IAuditStateCapture; it binds the innermost open
// frame's intents of that type (ADR-0044 Amendment 6 § 1).
public interface IAuditSubject
{
    void Designate<TId>(IAggregateRoot<TId> aggregate)
        where TId : struct, IStronglyTypedId<Guid>;
}

// The interceptor's unit of capture, declared beside the buffer that holds it.
// `Fields` is what the audit row's `changes` column serialises to: a JSON ARRAY of
// { path, before, after }, `Path` an instance-qualified RFC 6901 pointer (§ 3).
//
// EVERY VALUE SLOT HERE HOLDS JSON TEXT, which is why each is named `…Json`. It is not
// cosmetic: 42 and "42" are different values, a C# null is the JSON null rather than an
// absent key, and the redaction sentinel therefore enters quoted. A slot holding a
// rendered value would make `changes` unparseable by the two readers that consume it.
public sealed record CapturedEntityChange(
    string EntityType,
    string? EntityId,
    string? BeforeJson,                     // object, or the elision record
    string? AfterJson,                      // object, or the elision record
    IReadOnlyList<CapturedFieldChange> Fields);

public sealed record CapturedFieldChange(string Path, string? BeforeJson, string? AfterJson);
```

`State` is the ordinary resource buffer's durability signal, deliberately **not**
a "consumed" flag. ADR-0077's separate denial implementation uses
independent per-event/actual-owner state; this global state cannot acknowledge it.
`WrittenInTransaction` is not durable; only `Committed` is. This interface is a `SharedKernel` abstraction and names no EF Core type — it lives in
`LearnStack.SharedKernel.Audit` beside the other four ports, `IAuditStore`,
`AuditEntryDraft`, `AuditIntent` and `AuditEntryId`
([ADR-0044 § 11](../decisions/0044-audit-write-path.md)).

**The value types those ports carry live there too**, not in the Audit module:
`OperationType`, `OperationClass`, `AuditOutcome`, `AuditClassification`,
`AuditIntentState` and `CapturedEntityChange`
([ADR-0044 Amendment 3 § 3](../decisions/0044-audit-write-path.md)). `AuditIntent` and
`AuditEntryDraft` name the first three by value, every module's `IAuditCatalogSource`
names the first two, and `LearnStack.Modules.Audit.Domain` already references
SharedKernel — so declaring them in the module would need SharedKernel to reference it
back, which is the project cycle
[ADR-0023 Amendment 9](../decisions/0023-strongly-typed-id-source-generator.md) resolves
for `AuditEntryId`, resolved the same way. The Audit module's `AuditEntry` consumes them
(§ 7); it does not declare them.

**Only the owning unit-of-work frame writes and reports transaction durability.**
`IUnitOfWorkScope.IsOwner` is that gate. The owner calls
`IAuditStore.WritePendingAsync` and drains **every** intent
in the scope, not only the ones its own frame declared, and it is the only caller of
`MarkCommitted` / `MarkRolledBack` / `MarkIndeterminate`. A joiner — the nested dispatch
[ADR-0040 § Nesting](../decisions/0040-ambient-unit-of-work.md) sanctions — writes
nothing and signals nothing. Only the outermost audit frame reconciles and calls
`Clear()`; `HasOpenFrame` on its scoped capture identifies that owner. A joiner that
signalled `Committed` would claim durability for a row nothing has committed, and if the
outer transaction then rolled back the MUST row would be gone; a joiner that cleared would
erase the outer request's intents and every snapshot before the owner committed.

```csharp
namespace LearnStack.Infrastructure.Audit;

public sealed class AuditStateCapture : IAuditStateCapture, IAuditSubject
{
    // Index-parallel lists rather than dictionaries keyed by id: two intents may share an
    // id in a harness, and position is what ties a change or an intent to its frame.
    private const int RequestFrame = 0;                  // captures outside any frame
    private readonly List<CapturedEntityChange> _changes = [];
    private readonly List<int> _changeFrames = [];       // the frame each change arrived in
    private readonly List<AuditIntent> _intents = [];
    private readonly List<int> _intentFrames = [];       // the frame each intent was declared in
    private readonly List<int> _openFrames = [];         // a stack; the last is innermost
    private int _framesOpened;

    public IReadOnlyList<CapturedEntityChange> Changes => _changes;
    public IReadOnlyList<AuditIntent> Intents => _intents;
    public AuditIntentState State { get; private set; } = AuditIntentState.None;
    public bool HasOpenFrame => _openFrames.Count != 0;

    private int CurrentFrame => _openFrames.Count == 0 ? RequestFrame : _openFrames[^1];

    public void Add(CapturedEntityChange change)
    {
        _changes.Add(change);
        _changeFrames.Add(CurrentFrame);                 // the innermost frame when the flush ran
    }

    public void DeclareIntent(AuditIntent intent)
    {
        _intents.Add(intent);
        _intentFrames.Add(CurrentFrame);
        if (State == AuditIntentState.None) State = AuditIntentState.Pending;
    }

    // A row is composed from its OWN request's writes — the changes captured in the frame
    // that declared the intent (ADR-0044 Amendment 6 § 3). Found by reference: a copy made
    // before its frame closed is refused rather than guessed at.
    public IReadOnlyList<CapturedEntityChange> ChangesOf(AuditIntent intent)
    {
        var frame = _intentFrames[_intents.FindIndex(declared => ReferenceEquals(declared, intent))];
        return [.. _changes.Where((_, index) => _changeFrames[index] == frame)];
    }

    public void OpenFrame() => _openFrames.Add(++_framesOpened);

    // Records what the closing frame's request returned on the intents it declared, so an
    // inner refusal an outer handler absorbed keeps its own outcome.
    public void CloseFrame(AuditIntentResult result)
    {
        var frame = _openFrames[^1];
        _openFrames.RemoveAt(_openFrames.Count - 1);
        for (var index = 0; index < _intents.Count; index++)
            if (_intentFrames[index] == frame)
                _intents[index] = _intents[index] with { Result = result };
    }

    // IAuditSubject: binds the innermost frame's intents whose declared type the aggregate
    // is; a second, different instance for the same intent throws (Amendment 6 § 1).
    public void Designate<TId>(IAggregateRoot<TId> aggregate)
        where TId : struct, IStronglyTypedId<Guid> =>
        Designate(aggregate.GetType(), aggregate.Id.Value.ToString());

    // Set by the frame that owns the commit, and by nothing else. A joiner's
    // CompleteAsync commits nothing, so a joiner calling MarkCommitted would claim a
    // durability no transaction has (ADR-0033 Amendment 2 § 2).
    public void MarkWrittenInTransaction() => State = AuditIntentState.WrittenInTransaction;
    public void MarkCommitted() => State = AuditIntentState.Committed;
    public void MarkRolledBack() => State = AuditIntentState.RolledBack;
    public void MarkIndeterminate(Exception cause) => State = AuditIntentState.Indeterminate;

    public void Clear()                                  // every list, every counter, the state
    {
        _changes.Clear(); _changeFrames.Clear();
        _intents.Clear(); _intentFrames.Clear();
        _openFrames.Clear(); _framesOpened = 0;
        State = AuditIntentState.None;
    }

    // WHAT THIS LISTING ELIDES: argument guards, the non-generic Designate(Type, string)
    // the generic one calls, the refusals ChangesOf and CloseFrame raise on a misuse, and
    // the IndeterminateCause MarkIndeterminate keeps. The file is the authority.
}
```

Registered as **scoped** in DI. Cleared once per execution by the outermost audit
coordinator, to prevent state bleed
([`AuditStateCapture_ClearedPerRequest`](../standards/21-architecture-tests-catalogue.md)
enforces this). Because the lifetime is the DI scope and not the database transaction, a
rollback leaves every field of this object intact — which is exactly why `State` must be
set by the component that owns the commit, and never inferred.

## 5. The MediatR behavior

P02b-1 Step 1 extracts the common audit lifecycle into
[`AuditExecutionCoordinator`](../../backend/src/LearnStack.Application/Audit/AuditExecutionCoordinator.cs).
The request adapter retains step 3 and delegates its operation type and optional
provisioning contract:

```csharp
public sealed class AuditLogBehavior<TRequest, TResponse>(
    AuditExecutionCoordinator coordinator)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : IResultBase
{
    public Task<TResponse> Handle(TRequest request,
        RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(next);
        return coordinator.ExecuteAsync(
            typeof(TRequest), request as IProvisionsTenant, () => next(), ct);
    }
}
```

The coordinator refuses an unregistered operation before invoking deferred work;
registered Off is a different answer. It opens a frame before declaration or any
cancelable work, records that invocation's returned result on its own intents,
and closes the frame in `finally`. The outermost frame alone reconciles and
clears, including on classification cancellation, refused work or a faulted
commit. `IAuditStateCapture.HasOpenFrame` is the ownership authority, read before
opening the frame. It belongs to the scoped capture; a separate DI scope on the
same async flow has its own ownership. There is no static AsyncLocal audit flag.

Outcome rules remain unchanged: the three 403 codes are Denied, other returned
refusals are Failed, and an exception remains Thrown. `AuditDraftComposer`
combines each intent's result with the transaction's reported state. It takes
returned refusal first, then Indeterminate for commit in doubt, then Success only
for successful work on a committed transaction, and Failed otherwise. Metadata
comes from the intent and snapshots from `capture.ChangesOf(intent)`; neither
writer re-resolves an ambient tenant during reconciliation. MUST, SHOULD and MAY
all declare intents; their store paths differ.

A direct owner enters the same coordinator with its declared handler type before
constructing that handler. Its deferred work enters
[`TransactionExecutionCoordinator`](../../backend/src/LearnStack.Application/Persistence/TransactionExecutionCoordinator.cs),
then constructs and invokes the handler after announcement. Direct one-root work
declares its own intents; nested commands retain their own, without an extra
business row. Step 1 supplies the common entry and producer ancestry groundwork;
Steps 2–3 deliver immediate outbox enqueue, successful-save collection/promotion
and owner-only domain drain. P02b-2 Step 3 implements hosted producer dispatch,
with both independent review rounds complete. P02b-3 Step 3 implements the
app-role delivery owner and per-subscription audit frames; Step 4 implements
independent scheduling and terminal audit. Step 5 activates both real defaults
and semantic Seeder handoff under Accepted ADR-0046.

### The two catalogue faces, and the three columns nothing fills yet

**A module writes a source; the behavior reads a catalogue.** A module owns an
`IAuditCatalogSource` and describes its request types into an `IAuditCatalogBuilder`
([ADR-0044 § 6](../decisions/0044-audit-write-path.md)); the composition root merges every
source **once at startup** into the `IAuditCatalog` the coordinator injects, so
`TryGet(typeof(TRequest), out …)` is a dictionary lookup returning an `AuditRegistration`
— a `WritesNoRow` flag and its `AuditCatalogEntry` entries,
`(ModuleName, Operation, OperationType, OperationClass, EntityType)` — with no merge, no
allocation and no query on the request path.
`IAuditConfigService.ClassifyAsync(TenantId?, AuditCatalogEntry, …)` is the second face:
it applies the tenant's cached `audit_config` override to a descriptor and re-applies the
MUST floor, returning the `AuditClassification` the loop branches on. The merged catalogue
is composition-root machinery a module author never writes.

All five — `IAuditCatalog`, `IAuditCatalogSource`, `IAuditCatalogBuilder`,
`AuditCatalogEntry` and `IAuditConfigService` — live in `LearnStack.SharedKernel.Audit` for
the reason [ADR-0044 Amendment 3 § 3](../decisions/0044-audit-write-path.md) gives for the
value types: `LearnStack.Application` references only `LearnStack.SharedKernel`,
`LearnStack.Domain` and `LearnStack.Application.Contracts`, and a module's `Application`
project references only SharedKernel plus its own Domain and Contracts, so SharedKernel is
the one assembly the behavior and every module source share. Four of the five ship with
the ports; `IAuditConfigService` shipped with `AuditLogBehavior`, and the extracted
`AuditExecutionCoordinator` now owns that call.

**Three of `audit_log`'s columns have no source in Packet 9, and the document says so
rather than implying one.** `actor_user_id` and `correlation_id` come from
`ITenantContext` — `UserId` and `CorrelationId`, injected into the common
coordinator — read before deferred work and carried on the intent, so the
in-transaction write and the
reconcile cannot disagree about them; the in-transaction write once had no way to reach them
and wrote both columns `NULL` on every successful row
([ADR-0044 Amendment 6 § 2](../decisions/0044-audit-write-path.md)). The actor is the
principal the request carried, or `NULL` when it carried none: a handler's
`UserId ?? UserId.SystemActor` for `created_by` attributes the aggregate and is not the audit
actor, and an execution that acts as the system carries `UserId.SystemActor` in its own
context. `actor_email` stays `NULL`: the global User foundation stores no email
mirror. [Phase 03 G10](../roadmap/phase-03-identity-admin.md#the-decision-register),
or an earlier proven consumer, must decide its first source/freshness contract;
`actor_user_id` carries no foreign key. `ip_address` and `user_agent` need HTTP-layer
enrichment `LearnStack.Application` cannot see — that project references no
`Microsoft.AspNetCore.*` package, and must not begin to. The trusted provenance
port carries them from the admitted HTTP transport — as `System.Net.IPAddress`, not `string`: the column is `inet`, Npgsql maps
that type onto it with no configuration, and a `string` maps onto `text`, which
PostgreSQL will not assign to `inet`. The accepted [Standard 18 contract](../standards/18-audit-coverage.md#trusted-authorization-evidence)
owns their bounded source/field rules. That port's population sites are enumerated the
way [ADR-0036 Amendment 2](../decisions/0036-tenant-resolution-trusted-inputs.md) counts
the ambient tenant context's four, and for the same reason: an ambient value anyone may
write is an ambient value nobody can reason about.

Key invariants enforced by the shared lifecycle:

- **One intent per audited `(resource, operation)`, not one per request.**
  `ProvisionTenantCommand` writes `Tenant` and `Organization` on the one transaction
  [ADR-0042](../decisions/0042-tenant-provisioning-cross-aggregate-transaction.md)
  sanctions, and [the Tenancy matrix](../modules/tenancy/audit.md) classifies both MUST.
  Under the singular reading the `Organization | create` row it requires would never be
  written and the matrix would be wrong the day it was implemented.
- **Ownership gates distinct duties.** A UoW joiner writes and signals nothing.
  A nested audit frame does not reconcile or clear; the outermost audit
  coordinator owns those duties (§ 4).
- **Only `Committed` counts for ordinary resource intents.** The reconcile step branches on
  `IAuditStateCapture.State`, never on a "consumed" flag. **Any** state other than
  `Committed` produces standalone rows — `Pending` included, which is the state a
  short-circuit at step 4 or 5 leaves behind, and which the three-shapes sentence in § 1
  already routes to `WriteStandaloneAsync`. A MUST-class row that was inserted and then
  rolled back is re-written with outcome `failed`, so a rolled-back privileged operation
  is still on the record.
- **No decidable tenant, no row — and the decision is made before the intent exists.**
  `AuditIntent.TenantId` is non-nullable, so § 7's fourth case cannot be reached by a
  reconcile loop that has already declared something: an unresolved, non-provisioning
  request declares no intent and adds nothing to `classified`, writes zero rows, logs
  nothing at `Critical`, and leaves the audit health check where it found it
  ([ADR-0044 § 2](../decisions/0044-audit-write-path.md)). Deciding it at reconcile time
  instead would make an audit-store failure reachable from a request that was never
  entitled to a row.
- **An unclassified request is rejected.** The in-process catalogue cannot be
  unavailable, so "proceeding unaudited" is not a reachable state; what is reachable is a
  request type nobody registered, and that fails with `audit_unclassified_operation`
  (HTTP **500** — a deployment defect the caller cannot act on).
- **A tenant-override read failure does not reject.** Classification falls back to the
  in-process catalogue, which carries the MUST floor, and the failure is logged at `Error`
  — the whole of its report: the audit health check answers only whether a MUST-class row
  can be written ([ADR-0033 Amendment 6](../decisions/0033-audit-durability-model.md)).
  Rejecting every request platform-wide because a
  cache is unavailable is a worse compliance outcome than losing one tenant's voluntary
  narrowing of a SHOULD or a MAY; the property ADR-0016 lost — silently switching
  auditing *off* —
  is impossible here either way.
- **An in-transaction MUST-class audit failure fails the operation, as an exception.**
  `IAuditStore.WritePendingAsync` throws
  `AuditWriteFailedException : InfrastructureException` carrying the `audit_unavailable`
  `Error`; `TransactionExecutionCoordinator` rolls back and rethrows, and
  `HttpStatusMap.For(Exception)`'s existing `LearnStackException known => For(known.Error)`
  branch answers **503** with a matching body. This behavior's shipped
  catch-and-rethrow-via-`ExceptionDispatchInfo` contract is untouched.
- **A standalone MUST-class failure is narrower.** It replaces the response only when the
  operation would otherwise have succeeded; a row recording a refusal keeps the refusal's
  own status ([ADR-0033 Amendment 1](../decisions/0033-audit-durability-model.md)). This
  is a real availability trade-off, stated in
  [ADR-0033 § Consequences](../decisions/0033-audit-durability-model.md) and required to
  be visible in the operational runbooks.
- **SHOULD/MAY audit failure never blocks the business write.** The cheap path stays
  cheap; the platform does not pay compliance-grade cost for "a course was renamed".
- **Failed handlers still get audited.** The behavior catches the handler exception,
  writes the `failed` outcome through the standalone path — the business transaction has
  rolled back, so there is no transaction left to ride — then rethrows via
  `ExceptionDispatchInfo` so the original stack trace survives.
- **Ordinary resource `Indeterminate` prefers a duplicate to a loss.** When `CommitAsync` faults, the rows'
  fate is genuinely unknown, so each standalone row is written anyway, carrying the same
  `AuditEntryId` as the in-transaction attempt and outcome `indeterminate`. The pair is
  legal under the composite primary key because `PostgresAuditStore` supplies a **fresh**
  `IClock` reading for the re-write (§ 7). A `23505` there is instead positive evidence
  that the `COMMIT` landed — logged at `Warning`, counted, and swallowed; it is not an
  audit failure and must not produce `audit_unavailable`. Two rows with one id is the
  recorded signature of a commit-in-doubt event; the audit read model groups by id and
  flags it.
- **A tenant override cannot remove MUST coverage.** `IAuditConfigService.ClassifyAsync`
  applies the per-tenant `audit_config` override and then re-applies the catalogue's MUST
  floor. A tenant may audit *less* of what the baseline leaves optional, and never less
  than the MUST floor — `is_enabled = false` silences a SHOULD or a MAY, `true` is the
  baseline, and elevation is not expressible and is deliberately not wanted
  ([ADR-0033 Amendment 4 § 1](../decisions/0033-audit-durability-model.md)).

## 6. Pipeline order

MediatR pipeline behaviors are registered in this order by
`LearnStack.Application.Pipeline.MediatRPipelineRegistration`, which feeds the list below
to MediatR one `AddBehavior` at a time and which
`MediatR_Pipeline_Order_Matches_Canonical_Sequence` reflects on:

```csharp
public static IReadOnlyList<Type> CanonicalBehaviorOrder { get; } =
[
    typeof(ValidationBehavior<,>),
    typeof(LoggingBehavior<,>),
    typeof(AuditLogBehavior<,>),
    typeof(TenantContextBehavior<,>),
    typeof(AuthorizationBehavior<,>),
    typeof(TransactionBehavior<,>),
    typeof(OutboxFlushBehavior<,>),
    // Step 8 (the handler) is resolved by MediatR itself.
];
```

Effective execution order (outer → inner):

```
Request
  → Validation        (reject before any work; FluentValidation)
  → Logging           (request scope; correlation id)
  → AuditLog          (classifies; rejects an unclassified operation)
  → TenantContext     (assert tenant_id resolved)
  → Authorization     (resource-scoped checks beyond endpoint-level [Authorize])
  → Transaction       (begin transaction; SET LOCAL app.tenant_id; commit/rollback)
  → OutboxFlush       (producer enrollment/invariant guard; P02b-1 Step 2)
  → Handler           (business logic)
```

**The order did not change, and does not need to.** `AuditLogBehavior` still sits outside
`TransactionBehavior`, which is exactly why its *own* write cannot be the durable one. The
durable MUST-class row is written by its `TransactionExecutionCoordinator` on the
owning frame, from intents declared by `AuditExecutionCoordinator`. The decision
travels inward
through the pipeline; the commit outcome travels back out.

The current request adapter selects the existing public-read mode and delegates
entry/completion to the common coordinator:

```csharp
public sealed class TransactionBehavior<TRequest, TResponse>(
    TransactionExecutionCoordinator coordinator)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : IResultBase
{
    private static readonly TransactionMode Mode = typeof(TRequest)
        .IsDefined(typeof(PublicSurfaceAttribute), inherit: false)
            ? TransactionMode.ReadOnly
            : TransactionMode.ReadWrite;

    public Task<TResponse> Handle(TRequest request,
        RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(next);
        return coordinator.ExecuteAsync(
            request as IProvisionsTenant, Mode, typeof(TRequest).Name,
            () => next(), ct);
    }
}
```

[`TransactionExecutionCoordinator`](../../backend/src/LearnStack.Application/Persistence/TransactionExecutionCoordinator.cs)
uses the existing `IUnitOfWorkScope` handle, announces admitted tenant/organization
before dispatch and enrolls
[`ProducerExecution`](../../backend/src/LearnStack.Application/Messaging/ProducerExecution.cs).
The invocation stays open through completion. Successful production records sticky
receipts in its invocation and ancestors; a returned refusal with produced work
marks rollback-only before frame resolution. Ordinary event-free absorbed
refusals retain ADR-0040's meaning; ADR-0077 additionally requires unresolved
denial evidence to pass its pre-success barrier before outer success. Producer
frames remain distinct from audit ownership and cannot make a raw transaction into an enrolled producer owner.

Only the transaction owner writes pending MUST intents and reports durability.
It refuses rollback-only or read-only-with-produced-work before composition;
Commit success reports Committed, an already poisoned refusal reports RolledBack,
and a genuinely uncertain commit fault reports Indeterminate. Rollback cleanup
uses `CancellationToken.None` and cannot replace the original failure. The shared
execution boundary creates a W3C Activity even without a telemetry listener and
restores ancestry/Activity on disposal. P02b-1 Steps 2–3 deliver immediate outbox
enqueue, successful-save collection/promotion and owner-only domain drain before
MUST audit/commit. P02b-2 Step 3 implements hosted producer dispatch, with
both independent review rounds complete. P02b-3 Steps 1–4 implement shared
storage, acceptance, app-role business ownership and independent scheduling;
Step 5 activates both real defaults and semantic Seeder handoff.

`IUnitOfWork` remains the seam through which every module context and `IAuditStore`
reach the one ambient connection/transaction. Packet 6 shipped that seam and the
original transaction behavior; Packet 9 added the durable audit write and state
reporting. Step 1 moves those responsibilities into the common coordinator without
changing their classification or durability contracts. The linked source files
own implementation details; this document keeps the adapter and ownership shape.

The one structural change Packet 9 made was the `try`/`catch` around the commit call.
Packet 6's body had a single catch filtered `when (!committing)` precisely so it did
**not** run after a faulted commit — which left no reachable branch for
`MarkIndeterminate` at all. `MarkCommitted` and `MarkRolledBack` dropped into the existing
success and failure paths; the in-doubt outcome needed a catch of its own, and once it
existed it had to tell a REFUSED commit from a FAULTED one, because `CompleteAsync` throws
the same way for both.

The common coordinator retains the shipped frame handling, which
[ADR-0040 Amendment 2](../decisions/0040-ambient-unit-of-work.md) settled after an earlier
draft of this section. It resolves its frame through the `IUnitOfWorkScope`
handle (`CompleteAsync` / `FailAsync`) rather than through the frame-blind
`unitOfWork.CommitAsync` / `RollbackAsync`, because a nested frame nobody resolved
otherwise turns the outer commit into a silent no-op. ADR-0057 adds rollback-only
for a returned refusal whose invocation or descendants
produced work; ordinary event-free absorbed refusals keep ADR-0040 § Nesting
semantics, subject to ADR-0077's accepted denial-evidence pre-success barrier.
The `committing` flag keeps a faulted `COMMIT` from being followed by
a rollback attempt.

That same handle carries `IsOwner`, which is why the audit gating above is a property of
the seam ADR-0040 already ships rather than a second mechanism invented for audit.

The alternative — moving `TransactionBehavior` outward so it wraps `AuditLogBehavior` —
was considered and rejected in
[ADR-0033 § Considered Options](../decisions/0033-audit-durability-model.md): it would
also drag `TenantContext` and `Authorization` inside the transaction and open the
transaction before validation has finished, changing a shipped, test-asserted global
ordering (`MediatR_Pipeline_Order_Matches_Canonical_Sequence`) to solve a problem
belonging to one behavior.

## 7. Data model

### `AuditEntry` aggregate

```csharp
namespace LearnStack.Modules.Audit.Domain;

[TenantOwned]
[OrganizationScoped]
public sealed class AuditEntry            // NOT AuditableEntity — append-only
    : Entity<AuditEntryId>, IOrganizationScoped, IAggregateRoot<AuditEntryId>
{
    public TenantId TenantId { get; private set; }
    public OrganizationId? OrganizationId { get; private set; }

    public UserId? ActorUserId { get; private set; }
    public string? ActorEmail { get; private set; }

    // ModuleName, not Module: CA1716 flags `Module` as colliding with a Visual Basic
    // keyword and the solution builds with TreatWarningsAsErrors. The COLUMN stays
    // `module` through an explicit HasColumnName — see below.
    public string ModuleName { get; private set; } = default!;
    public string Operation { get; private set; } = default!;   // {module}.{resource}.{verb}
    public OperationType OperationType { get; private set; }
    public OperationClass OperationClass { get; private set; }

    public string? EntityType { get; private set; }
    public string? EntityId { get; private set; }

    public AuditOutcome Outcome { get; private set; }
    public string? Reason { get; private set; }
    public string? ErrorKey { get; private set; }

    public string? BeforeState { get; private set; }
    public string? AfterState { get; private set; }
    public string? Changes { get; private set; }

    public string? CorrelationId { get; private set; }
    public IPAddress? IpAddress { get; private set; }   // System.Net; the column is inet
    public string? UserAgent { get; private set; }

    public DateTimeOffset Timestamp { get; private set; }
    public string? Metadata { get; private set; }

    // EF materialization, and the only way an instance comes to exist. There is NO
    // factory and no mutator: rows are written by PostgresAuditStore as one
    // parameterised INSERT from an AuditEntryDraft, never through this type, because
    // mapping it into every module's DbContext would need SharedKernel to reference the
    // Audit module (ADR-0033 § Implementation Notes). What the type is for is the model —
    // the query filter, the isolation sweep and the migration — and the read side the
    // Phase 03 admin API projects from.
    private AuditEntry() { }
}
```

The enums the aggregate reads are **not** declared beside it — they are SharedKernel
types the aggregate takes a `using` on:

```csharp
namespace LearnStack.SharedKernel.Audit;

public enum AuditOutcome { Success, Denied, Failed, Indeterminate }

public enum OperationType
{
    Create,
    Update,
    Delete,
    ReadSensitive,
    SecurityEvent,
    PlatformAdmin,   // cross-tenant operator action — ADR-0016, 2026-05-19
    Action,          // generic non-CRUD action that doesn't fit above
}

// What the catalogue and the module matrix DECLARE. Three members, and no fourth:
// OperationClass is persisted on audit_log, and a value no row can legally hold would
// need a CHECK to exclude it.
public enum OperationClass { Must, Should, May }

// What IAuditConfigService.ClassifyAsync RETURNS, after the tenant's audit_config
// override and the MUST floor. `Off` is how a request that writes no row is registered —
// the test-only request types among them — and `Unclassified` is the rejection that
// answers audit_unclassified_operation. Never persisted
// (ADR-0044 Amendment 3 § 4).
public enum AuditClassification { Off, May, Should, Must, Unclassified }
```

Five things about those declarations are decided rather than stylistic:

- **The class is tenant-owned, org-scoped.** `audit_log` carries `organization_id`, and
  under [Database Standards § Table classes](../standards/05-database.md) the class
  follows the column — so the entity carries both markers, implements
  `IOrganizationScoped`, and takes the canonical template with both `AS RESTRICTIVE`
  write guards.
- **The identifiers are the typed ones, and so are the enums.** `AuditEntryId` is a
  **SharedKernel** identifier, not a module-local one
  ([ADR-0023 Amendment 9](../decisions/0023-strongly-typed-id-source-generator.md)):
  three SharedKernel types name it — `AuditIntent`, `IAuditStateCapture` and
  `AuditEntryDraft` — so a module-local id would require SharedKernel to reference the
  Audit module back, which is a project cycle rather than a style preference. The same
  argument reaches one type further than Amendment 9 followed it: `AuditIntent` and
  `AuditEntryDraft` carry `OperationType`, `OperationClass` and `AuditOutcome` by value,
  and every module's `IAuditCatalogSource` names the first two from a project that
  references only SharedKernel — so the enums are SharedKernel types too, and the
  aggregate above consumes them
  ([ADR-0044 Amendment 3 § 3](../decisions/0044-audit-write-path.md)). Duplicating them
  in the module would give the schema sweep two `OperationType`s to choose between.
- **`Outcome` replaces ADR-0016's `bool IsSuccess`.** A boolean cannot carry `denied`,
  which [Audit Coverage Standards](../standards/18-audit-coverage.md) requires in order
  to detect probing, nor `indeterminate`, which a reader has to be able to filter on.
- **`Reason` is a first-class column.** It carries `EnterPlatformAdminScope(reason)` — why
  a cross-tenant access happened, the fact a compliance reviewer asks for and neither
  `ErrorKey` nor `Metadata` answers. A refusal's cause is not here: it is the refusal's
  message key, in `ErrorKey`, and every writer other than the scope leaves `Reason` null.
- **The property name *is* the column name.** `SnakeCaseNaming.ApplySnakeCaseNames`
  rewrites every mapped property with no per-property `HasColumnName`, deliberately, so
  that a forgotten one cannot stay silently `PascalCase`. `Metadata` is therefore the
  property behind `metadata` and `MetadataJson` would have produced `metadata_json` — a
  column the DDL below does not declare and which `EveryMappedIdentifierIsSnakeCase`
  would pass, since it is valid snake_case. `IpAddress` is `System.Net.IPAddress?` for
  the mirror-image reason: Npgsql maps that type onto `inet` with no configuration,
  where a `string` maps onto `text`.

### `audit_log` table

`audit_log` ships in [Phase 02a Packet 9](../roadmap/phase-02a-kernel-tenancy.md) as a
**single, plain, unpartitioned table**, in a **fourth migration chain** owned by
`LearnStack.Modules.Audit.Infrastructure`'s `AuditDbContext`, on the pattern Packet 8 set
for Customization. Monthly partitioning, the partition-management job, and the retention
purge from [ADR-0028](../decisions/0028-audit-log-partition-management.md) move to
[Phase 11](../roadmap/phase-11-production-hardening.md) per
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md), against the trigger
"measured `audit_log` growth justifies partition maintenance". Nothing in ADR-0028 is
executed by the Packet 9 migration
([its 2026-09-07 amendment](../decisions/0028-audit-log-partition-management.md)). Audit
**correctness** cannot be added later; audit **scale** can, and the platform has no rows
yet to scale.

Two details that a partition-ready design gets wrong if it is copied carelessly:

- The primary key is the **composite** `(id, timestamp)`. ADR-0016's DDL declared a
  primary key twice — inline on `id` and again as a table constraint on `(id, timestamp)`
  — and PostgreSQL rejects that table outright. When partitioning arrives, a partitioned
  table must include every partition-key column in its primary key, so the composite is
  the correct one and the inline declaration was the error. Shipping the composite now
  means Phase 11 adds `PARTITION BY RANGE (timestamp)` without a key migration.
- Cross-tenant reads use **`learnstack_platform`**, entered through the audited
  `EnterPlatformAdminScope(reason)` path. There is no separate `learnstack_audit_admin`
  role: the database role model fixed by
  [ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md) has
  exactly four roles, and every additional `BYPASSRLS` role is a hole in the isolation
  model that would need its own ADR.

```sql
CREATE TABLE audit_log (
    -- Both id paths, which is what makes audit_log the written exception in
    -- Database Standards § Identifiers: every row PostgresAuditStore writes carries an
    -- id minted app-side at step 3, because the Indeterminate pair needs one identity
    -- across two connections, and the DEFAULT is the backstop for a row inserted by
    -- something other than the store (ADR-0023 Amendment 9).
    id               uuid NOT NULL DEFAULT uuidv7(),
    tenant_id        uuid NOT NULL,
    organization_id  uuid NULL,
    actor_user_id    uuid NULL,
    actor_email      text NULL,
    module           text NOT NULL,
    operation        text NOT NULL,
    operation_type   text NOT NULL,
    operation_class  text NOT NULL,
    entity_type      text NULL,
    entity_id        text NULL,
    outcome          text NOT NULL,     -- see the CHECK below
    error_key        text NULL,
    reason           text NULL,          -- EnterPlatformAdminScope(reason); a refusal's cause is error_key
    before_state     jsonb NULL,
    after_state      jsonb NULL,
    changes          jsonb NULL,
    correlation_id   text NULL,
    ip_address       inet NULL,
    user_agent       text NULL,
    timestamp        timestamptz NOT NULL DEFAULT now(),
    metadata         jsonb NULL,
    CONSTRAINT audit_log_pkey PRIMARY KEY (id, timestamp),
    -- Four values, not three. `indeterminate` is the commit-in-doubt row of
    -- ADR-0033 § Decision; a three-value CHECK would reject it at insert, and the
    -- caller would then be told `audit_unavailable` for an operation that in fact
    -- committed. Closed-set text columns carry a CHECK per Database Standards
    -- § Constraints.
    CONSTRAINT ck_audit_log_outcome
        CHECK (outcome IN ('success', 'denied', 'failed', 'indeterminate')),
    -- The other two closed-set text columns take the same rule, and the value lists
    -- below ARE the stored rendering: the C# enum member name unchanged, on the
    -- ck_tenants_status precedent, so EF's HasConversion<string>() needs no custom
    -- converter and § 11's ?operationType=SecurityEvent filter is the same string.
    CONSTRAINT ck_audit_log_operation_type
        CHECK (operation_type IN ('Create', 'Update', 'Delete', 'ReadSensitive',
                                  'SecurityEvent', 'PlatformAdmin', 'Action')),
    CONSTRAINT ck_audit_log_operation_class
        CHECK (operation_class IN ('Must', 'Should', 'May'))
);
-- Phase 11 does NOT alter this table in place: PostgreSQL has no
-- ALTER TABLE ... PARTITION BY. It creates a partitioned parent, attaches this
-- table to it, and recreates the indexes and the policy on the parent, under a
-- lock. The composite key above is what keeps that a data operation rather than
-- a key migration (ADR-0033 § Corrected audit_log DDL).

CREATE INDEX ix_audit_log_tenant_id_timestamp
    ON audit_log (tenant_id, timestamp DESC);
CREATE INDEX ix_audit_log_actor_user_id_timestamp
    ON audit_log (actor_user_id, timestamp DESC)
    WHERE actor_user_id IS NOT NULL;
CREATE INDEX ix_audit_log_correlation_id
    ON audit_log (correlation_id)
    WHERE correlation_id IS NOT NULL;
CREATE INDEX ix_audit_log_module_operation_timestamp
    ON audit_log (module, operation, timestamp DESC);
-- P03-10: the subject data-request statements (ADR-0107 § 3, § 6; ADR-0108 § 4).
CREATE INDEX ix_audit_log_tenant_id_entity_type_entity_id_timestamp
    ON audit_log (tenant_id, entity_type, entity_id, timestamp DESC);
CREATE INDEX ix_audit_log_tenant_id_organization_id_person_reference
    ON audit_log (tenant_id, organization_id, timestamp DESC)
    WHERE organization_id IS NOT NULL
      AND (metadata ? 'causal_actor_user_id'
       OR (metadata -> 'authorization') ? 'causal_actor_user_id'
       OR (metadata -> 'provider_event') ? 'affected_user_id');
CREATE INDEX ix_audit_log_tenant_id_tenant_level_person_reference
    ON audit_log (tenant_id, timestamp DESC)
    WHERE organization_id IS NULL
      AND (metadata ? 'causal_actor_user_id'
       OR (metadata -> 'authorization') ? 'causal_actor_user_id'
       OR (metadata -> 'provider_event') ? 'affected_user_id');

-- Row security is NOT written here. Database Standards owns the ordinary
-- tenant-owned, ORG-SCOPED template and ADR-0072's accepted exact global-identity
-- insertion/evidence departure. Do not copy either
-- policy here. Ordinary cross-tenant reads retain the audited platform path;
-- the global branch adds only its exact confined owner evidence functions.
```

**Nine secondary indexes.** The seven baseline indexes above are joined by the
[two partial subject export indexes](../modules/audit/README.md#subject-data-export). The canonical template carries
`ix_<table>_tenant_id_organization_id` so the organization arm of the policy has an
index to read. This table does not take it. Every read the admin API issues is
tenant-scope — `audit.event.read` is a Tenant-scope permission
([§ 11](#11-querying-audit-log)) — so the arm that fires is
`current_setting('app.scope') = 'tenant'`, which no index serves, and the indexes above
all lead with a column those queries filter on. Such an index on a high-volume
append-only table is a write cost paid on every row for a predicate arm the shipped
readers do not take. Phase 03's admin API is the place to revisit it, against a measured
plan rather than this paragraph. The three P03-10 indexes serve the subject data-request
statements, measured in the
[Audit module's performance budget](../modules/audit/README.md#performance-budget). The
person-reference indexes order the keyed rows rather than index the person: under the
row policy PostgreSQL applies a non-leakproof qual, and every JSON operator is one, only
after the policy, so no expression index on a `metadata` path can take a person's value
as an index condition. The keyed rows are split by organization into two partial
indexes so that each branch of a request's reach (its organization, the tenant-level
rows) is one newest-first seek that stops at the window: no organization's window reads
another organization's keyed rows only to drop them at the policy, and the tenant-level
branch has an index of its own because an `organization_id IS NULL` index condition
yields no order and would sort the whole branch.

**`module` is the column; `ModuleName` is the CLR property.** The names differ in exactly
one direction and for one reason: `CA1716` flags `Module` as an identifier that collides
with a Visual Basic keyword, and the solution builds with `TreatWarningsAsErrors` under
CI. An analyzer rule about C# identifiers is not a reason to rename a database column, so
the mapping carries an explicit `HasColumnName("module")` and the catalogue key
[ADR-0044 § 6](../decisions/0044-audit-write-path.md) fixes — `(module, operation)` —
reads the same in SQL as it does in the record. `audit_config` takes the same pair for
the same reason.

**One constraint name diverges from
[Database Standards § Naming](../standards/05-database.md), and it is not a precedent.**
The primary key is `audit_log_pkey` rather than `pk_audit_log`, because
[ADR-0033](../decisions/0033-audit-durability-model.md) and
[ADR-0016](../decisions/0016-audit-log-subsystem.md) both write it that way and two
Accepted records fix a name. The three `CHECK`s and the seven baseline indexes take the standard's
`ck_<table>_<rule>` and `ix_<table>_<columns>` forms, and so does the `TRUNCATE`
trigger; the only other divergence on this table is `audit_log_append_only_guard`, which
two Accepted records fix in the same way.

The ordinary tenant policy shape is [Database Standards § Table classes](../standards/05-database.md)'s.
Its [accepted global audit extension](../standards/05-database.md#proposed-global-central-audit-branch)
names the implemented additional exact insertion/evidence arms;
the standard also owns `audit_log`'s grants and class. Two
departures from the surrounding tables are stated there and repeated here because a
reader of this section will look for them: `audit_log` carries **no foreign key** to
`tenants` — the platform-scope row's sentinel tenant deliberately has no `tenants` row,
and a foreign key is a constraint no role and no `BYPASSRLS` moves — and an audit log
that cascaded on tenant deletion would lose the record of what happened to the tenant,
which is the case a regulator asks about most often.

The `WITH CHECK` clause is the reason a MUST-class audit row must be written either inside
the business transaction or inside a short transaction that sets the GUC itself. With
neither, `app.tenant_id` is unset or reset to `''`, `NULLIF(current_setting(…), '')`
yields `NULL`, the predicate is false, and the insert is rejected — which the old
catch-and-log posture would have swallowed. Note honestly what this clause does and does
not buy: because the standalone writer derives both GUCs and the row's own `tenant_id` and
`organization_id` from one source — the draft it was handed — `WITH CHECK` is vacuous for
that write. The guard that matters is the table below: both values are decided once, at
pipeline step 3, from the tenant context and the provisioning marker, and an audit row is
never *authorised by* the payload it describes. See
[Database Standards](../standards/05-database.md) for the template and
[ADR-0033](../decisions/0033-audit-durability-model.md) for the durability rule.

**Which tenant and organization a row carries.** Ordinary tenant rows follow
[ADR-0044 § 2](../decisions/0044-audit-write-path.md) and
[Amendment 3 § 2](../decisions/0044-audit-write-path.md): their scope is the ambient
tenant transaction's announcement, carried on `AuditIntent` (§ 4). Platform rows
retain the separately admitted standalone scope below.
ADR-0072 separately admits the typed global row below; sentinel attribution
never comes from announcing tenant context. Its exact discriminator and owner
guards are specified only in the Database standard:

| Request shape | `tenant_id` on the row | `organization_id` on the row |
|---|---|---|
| Resolved context | `ITenantContext.TenantId` | `ITenantContext.OrganizationId` — `NULL` when the request targets a tenant-wide resource, which is what makes the row's scope follow the resource's |
| `IProvisionsTenant` under an unresolved context | `IProvisionsTenant.ProvisioningTenantId` — the value the common transaction coordinator announced | `NULL`, and not by choice: `SetProvisioningTenantContextAsync` announces `app.organization_id` as the empty string, so any other value fails the org-scoped `WITH CHECK` |
| No transaction and no resolvable tenant (`EnterPlatformAdminScope`) | `TenantId.PlatformSentinel` | `NULL` — the sentinel has no organizations |
| Admitted global identity creation/reconciliation owner (implemented in Step 3) | `TenantId.PlatformSentinel`, fixed by central typed composition, never a tenant announcement | `NULL`; exact `identity.user.create` discriminator |
| Ordinary unresolved context, not provisioning/global identity | no row — there is no admitted attribution owner | — |

**The third row has exactly one user in Packet 9**: entry into
`EnterPlatformAdminScope(reason)` itself, which is not a MediatR request and writes its
own row through the fourth write path. `tenancy.killswitch.toggle` — the operation
[ADR-0044 § 1](../decisions/0044-audit-write-path.md) names as the first to be performed
*inside* that scope — shipped no writer in Packet 9; P03-9 Step 1 ships it as a service
entered with an operator admission
([ADR-0101 § 13](../decisions/0101-platform-operator-authority.md),
[ADR-0045 Amendment 5](../decisions/0045-entitlement-and-feature-flag-socket.md)).
[The Tenancy matrix](../modules/tenancy/audit.md) classifies it MUST and marks it
`(off-path)`: the scope is entered by a service method rather than by a MediatR request,
so there is no request type to key a catalogue entry on (§ 13). It carried `(planned)`
as well until its writer shipped; a cell carries every marker that applies.

The organization column is decided from the same source as the tenant and at the same
moment, which is what keeps the two paths agreeing. On the in-transaction path the
`WITH CHECK` bounds the value to `NULL`-or-the-announced-organization anyway; on the
standalone path it does not, because that writer announces both GUCs from the draft — so
the rule has to be the writer's discipline rather than the database's. Getting it wrong is
a one-way door: `organization_id` sits outside `learnstack_platform`'s column-restricted
`UPDATE` grant, so an existing row's scope cannot be corrected.

`TenantId.PlatformSentinel` is the reserved constant
`00000000-0000-7000-8000-000000000002`, UUIDv7-shaped on the precedent `UserId.SystemActor`
already sets, and **not** the nil UUID: all-zero is what three shipped mechanisms read as
*no tenant* — `NpgsqlUnitOfWork.SetTenantContextAsync` maps it to the empty string,
`SetProvisioningTenantContextAsync` throws on it, and `TenantOwnership.EnsureRealTenant`
refuses it in every aggregate factory — and `StronglyTypedId.IsAssigned` reports it
unassigned. Both named sentinel populations are invisible to ordinary tenant
readers. Platform-scope access remains its separate platform path; global
identity evidence is exposed only through the exact owner functions, with no
app self-audit read or user/tenant endpoint. These global additions are
implemented in Step 3; the tenant announcement guards remain in force.

**The sentinel's invariant has an enforcer, and it is not the CHECK.** Packet 9 puts the
guard where the value enters: `SetProvisioningTenantContextAsync` refuses
`TenantId.PlatformSentinel` exactly as it already refuses `Guid.Empty`, and `Tenant.Create`
refuses it in the factory. `tenants` still carries
`ck_tenants_not_platform_sentinel`, so no tenant can be provisioned under the sentinel —
but a constraint is the **backstop**, not the control, because it cannot stop a GUC from
being announced ([ADR-0044 Amendment 3 § 5](../decisions/0044-audit-write-path.md)).

**The ordinary resource row's identity and its clock.** `AuditEntryId` is minted **app-side** by
`AuditLogBehavior` at pipeline step 3 — the one high-volume append-only table whose id is
([ADR-0023 Amendment 9](../decisions/0023-strongly-typed-id-source-generator.md)) —
because the `Indeterminate` pair has to carry a single identity across two connections and
a server-generated default would give the two inserts two. `PostgresAuditStore` likewise
always supplies `timestamp` from `IClock`: the intent's `DeclaredAt` for the in-transaction
row, a **fresh** reading for a standalone re-write, which is what keeps that pair legal
under the composite primary key instead of raising `23505`. `DEFAULT uuidv7()` and
`DEFAULT now()` both stay on their columns for the same narrow purpose — a backstop for a
row inserted by something other than the store — which is why the fence above carries both
and Database Standards § Identifiers names `audit_log` as the table that takes **both** id
paths. ADR-0077 denial occurrences instead keep their exact fixed decision time
and complete draft across owned attempts, as defined in
[Standard 18](../standards/18-audit-coverage.md#trusted-authorization-evidence).

The [personal export selector](../modules/audit/README.md#subject-data-export)
uses the [confined column grant](../standards/05-database.md#subject-export-projection-and-hold-ordering)
and two additional partial indexes. Its stored `identity_creation_subject_key`
is derived from the sentinel tenant, creation operation and metadata.
Every source field is immutable. The six-column redaction grant is unchanged.

### Append-only enforcement

Append-only is enforced in **three layers**, and each stops a different actor — not by
convention and not by an architecture test alone. Measured on PostgreSQL 18.6. The third
layer needs **two** triggers, because a row trigger cannot see the one statement that
empties a table without touching a row.

```sql
-- Layer 1. The runtime role may only add rows and read them back, so the ordinary
-- path fails with 42501 before any trigger runs. The grant matrix in Database
-- Standards is the authority for this row.
GRANT SELECT, INSERT ON audit_log TO learnstack_app;

-- Layer 2. The platform role's UPDATE is restricted BY COLUMN, so an UPDATE touching
-- anything but the six redactable columns is refused by the privilege system — again
-- before the trigger. The outbox row is the existing precedent for a column grant.
GRANT SELECT, INSERT, DELETE ON audit_log TO learnstack_platform;
GRANT UPDATE (actor_email, ip_address, user_agent, before_state, after_state, changes)
    ON audit_log TO learnstack_platform;

-- Exactly two mutating paths exist. Both are owned by the Audit module and both run as
-- learnstack_platform through the audited EnterPlatformAdminScope(reason) path:
--   1. GDPR redaction  — UPDATE, restricted to the redactable columns (§ 10).
--   2. Retention purge — DELETE of rows past their tenant's and class's retention (§ 9).
--      Still a row-level DELETE after Phase 11 partitioning: a monthly partition holds
--      many tenants and classes. Only a partition past the platform's MAXIMUM retention is
--      detached and dropped, by the separate partition-management job (ADR-0028).
CREATE FUNCTION fn_audit_log_append_only()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF current_user <> 'learnstack_platform' THEN
        RAISE EXCEPTION 'audit_log is append-only (attempted % as %)', TG_OP, current_user
            USING ERRCODE = 'insufficient_privilege';
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;   -- allow the purge; returning NULL here would cancel it
    END IF;

    -- Generated values in NEW are unavailable during BEFORE UPDATE.
    -- Compare every source column except the six redactable fields.
    IF (to_jsonb(NEW) - 'actor_email' - 'ip_address' - 'user_agent'
                      - 'before_state' - 'after_state' - 'changes' - 'identity_creation_subject_key')
       IS DISTINCT FROM
       (to_jsonb(OLD) - 'actor_email' - 'ip_address' - 'user_agent'
                      - 'before_state' - 'after_state' - 'changes' - 'identity_creation_subject_key')
    THEN
        RAISE EXCEPTION 'audit_log UPDATE may only redact actor_email, ip_address, user_agent, before_state, after_state, changes'
            USING ERRCODE = 'insufficient_privilege';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER audit_log_append_only_guard
    BEFORE UPDATE OR DELETE ON audit_log
    FOR EACH ROW EXECUTE FUNCTION fn_audit_log_append_only();

-- The second half of layer 3. TRUNCATE fires neither an UPDATE nor a DELETE trigger,
-- and row security does not apply to it at all, so the guard above never sees it. No
-- role in the GRANT matrix holds TRUNCATE on audit_log — learnstack_platform included,
-- whose retention purge is a per-tenant, per-retention-class DELETE and needs none — so
-- this guard takes no current_user test and admits no exception: it is unconditional.
CREATE FUNCTION fn_audit_log_no_truncate()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'audit_log is append-only (TRUNCATE attempted as %)', current_user
        USING ERRCODE = 'insufficient_privilege';
END;
$$;

CREATE TRIGGER tg_audit_log_no_truncate
    BEFORE TRUNCATE ON audit_log
    FOR EACH STATEMENT EXECUTE FUNCTION fn_audit_log_no_truncate();
```

Four properties worth stating, because a careless copy loses each of them:

- **`actor_user_id` is deliberately immutable.** It preserves distinct actor
  histories after a user row is erased; removing it would collapse those histories
  and prevent the probe-detection queries in
  [Audit Coverage Standards](../standards/18-audit-coverage.md). An orphan identifier
  does not prove that a person cannot be reidentified through other retained copies.
  The [durable-copy inventory](23-data-protection.md#durable-asynchronous-store-inventory)
  and Phase 03's first-writer decision cover the surviving references.
- **`BEFORE` row triggers on partitioned tables are supported from PostgreSQL 13**, and
  LearnStack runs 18+ ([ADR-0031](../decisions/0031-postgresql-major-version.md)). The
  row trigger is inherited by partitions created later, so Phase 11 partitioning remains
  additive — no re-creation, no gap.
- **The `TRUNCATE` guard is not inherited, and Phase 11 has to carry it.** A `TRUNCATE`
  trigger is a **statement** trigger on the table it was created on: the parent's guard
  answers `TRUNCATE audit_log`, and nothing answers `TRUNCATE audit_log_2027_03`. Phase
  11's `learnstack:audit:partition-management` job therefore creates
  `tg_audit_log_no_truncate` on every partition it creates, which is the one place
  partitioning is not additive for this table.
- **The triggers are the third layer, and they are the only one that binds the table
  owner.** `learnstack_app` is stopped by the absent privilege and a stray
  `learnstack_platform` `UPDATE` by the column grant, both before any trigger runs. What
  neither reaches is `learnstack_migration`: it owns the table, so it holds every
  privilege implicitly, and under `FORCE` the policy constrains it by **tenant**, not
  by immutability. Measured: an owner's `UPDATE` returns `UPDATE 0` with no tenant
  announced, and `UPDATE 1` with one — so once a tenant is announced nothing but these
  functions stands between the owner and a rewritten or emptied table.
  They are therefore not redundant with the grants; they are the layer that exists for
  the actor the grants cannot describe. State the bound honestly: what they do **not**
  stop is an owner who first runs `ALTER TABLE audit_log DISABLE TRIGGER`. No layer
  inside the database stops that one, which is why `learnstack_migration` is a migration
  credential rather than a runtime one — the guarantee is that nothing the platform runs
  day to day holds it.

### `audit_config` table

```sql
CREATE TABLE audit_config (
    id                uuid PRIMARY KEY,
    tenant_id         uuid NOT NULL,
    module            text NOT NULL,
    operation         text NOT NULL,
    is_enabled        boolean NOT NULL,
    -- The seven audit columns, unconditionally: AuditConfig derives from
    -- AuditableEntity<TId>, so EF maps the full set and a table that carried only
    -- created_at / updated_at would fail to materialize its own entity
    -- (Database Standards § Audit Columns). updated_at is NULL until the first
    -- change — MarkCreated stamps only the created pair — so NOT NULL DEFAULT now()
    -- would be wrong here as well as unnecessary.
    created_at        timestamptz NOT NULL,
    created_by        uuid NOT NULL,
    updated_at        timestamptz NULL,
    updated_by        uuid NULL,
    deleted_at        timestamptz NULL,
    deleted_by        uuid NULL,
    row_version       bigint NOT NULL DEFAULT 0,
    CONSTRAINT ux_audit_config_tenant_id_module_operation
        UNIQUE (tenant_id, module, operation),
    -- Unlike audit_log this table keeps its foreign key: it is live configuration rather
    -- than history, and a row is meaningless without the tenant it configures. RESTRICT,
    -- because the standing cascade exception is a child inside an aggregate boundary and
    -- audit_config is not inside the Tenant aggregate. Single-column is correct under the
    -- standard's one written exception, the self-keyed parent: the referencing column IS
    -- tenant_id, so it cannot point at another tenant by construction.
    -- The UNIQUE above leads with tenant_id, so the supporting-index rule is already met.
    CONSTRAINT fk_audit_config_tenant FOREIGN KEY (tenant_id)
        REFERENCES tenants (id) ON DELETE RESTRICT
);
-- This is the schema's ONLY foreign key crossing two migration chains: `tenants` belongs
-- to the Tenancy chain and this table to the Audit chain. Chain application order is
-- therefore load-bearing and the Tenancy chain applies first — the rule, the recipe and
-- the test that keeps it honest are in Database Standards § Migrations.
--
-- Row security, again, from the one document that owns it. audit_config is
-- tenant-owned and TENANT-WIDE — it has no organization_id, so it takes the tenant
-- term only and carries no restrictive write guards; there is no organization to
-- guard. audit_log, which does carry organization_id, is the org-scoped one of the
-- pair (ADR-0044 Amendment 1). See Database Standards § Table classes.
```

Defaults are declared **in code**, per module, through
`IAuditCatalogSource.Describe(IAuditCatalogBuilder)` discovered from DI and keyed by
request type — [§ 5](#5-the-mediatr-behavior) is the authority and
[ADR-0044 § 6](../decisions/0044-audit-write-path.md) is the deciding record. This table
holds per-tenant overrides only, and holds none in Packet 9: both runtime roles hold
`SELECT` and nothing more, so the only writer is the table owner. The editor that authors
a row lands with the Studio tenant-settings screens in
[Phase 06](../roadmap/phase-06-renderer-admin-studio.md), and the
`INSERT, UPDATE, DELETE` grant for `learnstack_app` lands in that phase's migration
alongside the command — never ahead of its caller. Packet 9's own test of the override
branch seeds the row as the migration role.

`is_enabled` is deliberately **not** the whole story. A row here can narrow SHOULD/MAY
coverage; it cannot switch off an operation the catalogue classifies MUST.
`ClassifyAsync` applies the override and then re-applies the MUST floor, and a read
failure against this table falls back to the in-process catalogue — which carries that
same MUST floor — logged at `Error`, and not on the audit health check, which answers
only whether a MUST-class row can be written — rather than rejecting the operation. Rejecting would turn a cache outage into a platform-wide denial
of service; see [§ 5](#5-the-mediatr-behavior), which is the authority.

## 8. Per-module coverage matrix (baseline)

Standard 18 defines the MUST / SHOULD / MAY matrix per module. Excerpt for Tier-1 core
modules:

| Module | create | update | delete | read-sensitive | security-event |
|--------|:------:|:------:|:------:|:-------------:|:--------------:|
| Identity | MUST | MUST | MUST | MUST (export users) | MUST (login, logout, MFA, permission change, role change, impersonation) |
| Tenancy | MUST | MUST | MUST | MUST (export tenant settings) | MUST (tenant create/suspend/terminate, custom-domain change) |
| Organization | MUST | MUST | MUST | SHOULD (export members) | MUST (org admin role assignment) |
| Content | SHOULD | SHOULD | SHOULD | MAY | MAY |
| Catalog | MUST | MUST | MUST | SHOULD (bulk export) | MUST (publish, unpublish) |
| Enrollment | MUST | MUST | MUST | MUST (export enrollments / progress) | MUST (manual override of progress) |
| Classroom | MUST | MUST | MUST | SHOULD (recording download) | MUST (recording start/stop, consent change, instructor change) |
| Notifications | SHOULD | SHOULD | SHOULD | MAY | MUST (template change affecting recipients) |
| Audit | n/a | n/a | n/a | MUST (any read of audit log) | MUST (retention purge, admin query) |
| Media | SHOULD | SHOULD | MUST (especially recordings) | SHOULD (download of restricted asset) | MAY |

Hub-side modules audit to **Hub's own audit stream**, separate from LearnStack's; same
shape, different table.

## 9. Retention

[Standard 18 Retention](../standards/18-audit-coverage.md#retention) is the
single policy source for per-row OperationType/domain targets and permitted
bounds. Denial/assertion SecurityEvent rows target seven years; directory
ReadSensitive rows target two years, including their retained authorization
metadata. MUST is a durability class, not a blanket retention period.

Automatic purge, retention columns and tenant retention overrides remain
unimplemented. Rows can outlive policy targets until the separately admitted
Phase 11 machinery exists. The two planned daily jobs have distinct duties:

| Hangfire recurring job | Target cadence | Planned duty |
|---|---|---|
| `learnstack:audit:partition-management` | Daily | Create future partitions and remove only partitions beyond the applicable platform maximum; ADR-0028 owns partition lifecycle. |
| `learnstack:audit:retention-purge` | Daily | Delete eligible individual rows in batches under the canonical policy; use audited Platform authority and a MUST result row. |

Neither job is activated by the P03-2 evidence contract. A retention table or
declared job name is not proof of deletion or production capacity.

## 10. GDPR / PII redaction

When a person's data is erased or their account is closed, audit rows containing that
person's PII are **redacted in place** (not deleted — the audit row's existence must remain
auditable). No `UserGdprDeletedIntegrationEvent` carries the request; the redaction is an
operator act ([ADR-0108](../decisions/0108-privileged-audit-redaction.md)):

Redaction is one of exactly **two** sanctioned mutations of `audit_log` (the other is the
retention purge, § 9). It is not an exception carved out of the append-only rule by
convention — it is the shape the `audit_log_append_only_guard` trigger in § 7 was written
to permit, and nothing else.

**Phase 03 decision, Accepted; implementation is P03-10.** No privileged subscription is
registered: ADR-0046's ordinary app-role executor keeps refusing them, and its shared inbox
cannot atomically complete a platform-role transaction on another connection. The privileged
half is a human-operator act on the platform scope under
[ADR-0101](../decisions/0101-platform-operator-authority.md), with the platform operation
`complete_erasure` (audit slug `audit.redaction.apply`) and, for a closure, the Finalize act.

Scope entry commits its own audit before work. One Audit-owned executor behind the
SharedKernel port `IAuditRedactor`, reached through one method of the scope handle bound to
those operations, redacts the six granted columns; the facade rule that platform scope SQL
cannot name `audit_log` stays. Per-module `IUserReferenceLocator` implementations only
*declare* where person references live (entity type, property, kind); they run no SQL. The
redaction, the request's status change and the witness-bound result row share one platform
transaction, and a closure's Finalize uses the intent checkpoint of ADR-0044 Amendment 18,
so a crash cannot duplicate a result row. No two-connection atomicity or external
exactly-once effect is promised, and no new `IAuditStore` method exists. Phase 11 owns
retention purge, not redaction.

`actor_user_id`, `module`, `operation`, `operation_type`, `operation_class`, `outcome`,
`correlation_id` and `timestamp` are **never** redacted; the trigger rejects an `UPDATE`
that changes any of them. `metadata` is also outside the six-column redaction
grant and can retain causal actor and authorization Membership/Role references.
Preserving an attributable history is not proof of complete anonymisation. Phase 03
settles those references under the
[erasure first-writer prerequisites](23-data-protection.md#erasure-authority-and-first-writer-prerequisites)
as [ADR-0108](../decisions/0108-privileged-audit-redaction.md) § 6 decides. P03-10's
Audit participant locates the accepted authorization metadata through retained
actor/subject attribution and reports surviving references; no metadata UPDATE authority
follows.

Every module that stores user references in audit payloads registers an
`IUserReferenceLocator`. [Phase 03 P03-10](../roadmap/phase-03-identity-admin.md#inherited-architecture-obligations)
owns its applicable-module census and the handler above; P03-1 supplies their
global User prerequisite. Neither creating that table nor its PII census grants
the privileged redaction writer. The rule
`Every_PII_Module_RegistersUserReferenceLocator` in
[the catalogue](../standards/21-architecture-tests-catalogue.md) asserts the census, and
each declared path has a canary that proves the executor redacts it.

## 11. Querying audit log

The Audit module's admin API exposes:

```
GET    /api/v1/audit/events                        — paged list with filters
GET    /api/v1/audit/events/{id}                   — single entry
GET    /api/v1/audit/events?correlationId=<id>     — trace by correlation
GET    /api/v1/audit/events?actorId=<userId>       — by actor
GET    /api/v1/audit/events?module=identity&operationType=SecurityEvent
                                                   — filtered

POST   /api/v1/audit/events/export                 — CSV / JSON export job (async)
GET    /api/v1/audit/exports/{exportId}            — download URL when ready
```

Permission keys, in [Permission Standards](../standards/19-permissions.md)' three-part
`{module}.{resource}.{action}` form — lowercase, **singular** resource, and an action from
the closed set `read | write | delete | admin`. `export` is not in that set, so the export
job is modelled as a sub-resource rather than as a verb:

| Key | Scope | Governs |
|---|---|---|
| `audit.event.read` | Tenant | The list and single-entry queries above |
| `audit.event_export.write` | Tenant | Creating the async export job |
| `audit.event_export.read` | Tenant | Fetching the export's download URL |
| `platform.audit.read` | Platform | The cross-tenant query |

Three more gate the override table rather than the query API, so they are listed with
the module's own matrix rather than here: `audit.config.read`, `audit.config.write` and
`audit.config.delete`, which
[Phase 06](../roadmap/phase-06-renderer-admin-studio.md)'s Studio editor needs and which
narrow a SHOULD or a MAY without ever removing a MUST.

The registry that makes all of these enforceable lands with the Identity module in
[Phase 03](../roadmap/phase-03-identity-admin.md); Packet 9 forward-declares them in
[docs/modules/audit/permissions.md](../modules/audit/permissions.md), which is the
module's authoritative matrix.

## 12. Hub-side audit stream

Hub maintains a parallel audit stream in its own database (`hub_audit_log`), capturing
operator actions:

- Tenant create / suspend / terminate.
- Plan create / update / assign.
- Compliance cap change.
- Custom domain approval / revocation.
- License key issue / revoke.
- Cross-tenant query by operator.

Cross-stream correlation by `correlation_id`. A regulatory inquiry covering "what
happened to tenant X on date Y" pulls from both streams and joins by correlation.

## 13. Architecture tests

Blocker-level rules, registered by
[Phase 02a Packet 9](../roadmap/phase-02a-kernel-tenancy.md) in
[Architecture Tests Catalogue](../standards/21-architecture-tests-catalogue.md), which is
authoritative for each rule's canonical name, **assembly, kind and status**. Four of them
are not architecture tests at all: they need a live PostgreSQL under
`[Trait(RequiresDocker…)]`, because an architecture test cannot observe a transaction.
Three connect as `learnstack_app`; the fourth, rule 11, connects as each role whose
update it constrains.

**Structural** — `LearnStack.Tests.Architecture`:

1. The join between the module's **in-code** catalogue (`IAuditCatalogSource`) and the
   `Operation` column of `docs/modules/<module>/audit.md`, as three rules in
   `AuditCoverageTests`: `Every_TenantOwned_Command_HasAuditCoverage` (catalogue → matrix),
   `Every_Matrix_Row_Whose_Command_Exists_Is_Registered` (matrix → catalogue) and
   `Every_Shipped_Request_Is_Registered`, which asks the catalogue for every request type
   with a handler — the half a slug comparison cannot see when two requests share one. The
   key is declared in code and not parsed from Markdown
   ([ADR-0044 § 6](../decisions/0044-audit-write-path.md)). **The join runs in two
   directions with two different domains**
   ([Amendment 3 § 1](../decisions/0044-audit-write-path.md)), because the matrices are
   written ahead of the commands they classify and the standard asks them to be:
   - *Catalogue → matrix is total.* Every entry a module's source registers has a matrix
     row carrying the same slug. No exemption.
   - *Matrix → catalogue binds only to what exists.* A matrix row fails when a request
     type that raises it **exists** and no catalogue entry names it. A row classified
     ahead of its command carries `(planned)` and is outside this direction — and a
     `(planned)` row whose command has since shipped **fails**, which is what stops the
     marker from becoming an escape.
   - *Off the request path.* Non-MediatR operations carry `(off-path)` and
     register by slug when their writer ships. Module matrices own the current
     population, including P03-2's denial/assertion events. See
     [Standard 18's join rules](../standards/18-audit-coverage.md#the-join);
     no absent writer is made registered by its acceptance.
   - *An `Off` registration carries no slug*, so it raises no matrix row and is outside
     both directions too (§ 5).
2. `AuditEntry_Inherits_Entity_Not_AuditableEntity` — append-only by construction: an
   audit row that carries `UpdatedAt` / `DeletedAt` is a contradiction.
3. `AuditEntry_Is_AppendOnly` — no `UPDATE` or `DELETE` against `audit_log` outside the
   closed exception list in `LearnStack.Modules.Audit.Infrastructure`, and `IAuditStore`
   exposes no update method.
4. `Modules_Do_Not_Write_AuditLog_Directly` — the types that name `AuditEntry` are the
   entity, its configuration and `AuditDbContext`; the only SQL that inserts into
   `audit_log` is `PostgresAuditStore`'s; and no module but Audit names the table.
   `IAuditStore` is every other module's only write path.
5. `OperationType_Enum_Matches_Catalog` — the `OperationType` enum and § Operation Types
   in [Audit Coverage Standards](../standards/18-audit-coverage.md) carry the same seven
   members.
6. `AuditStateCapture_ClearedPerRequest` — after a request completes, success or failure,
   the scoped `IAuditStateCapture` holds no changes, no intents, and `State == None` for
   the next request.
7. `Every_Module_Has_An_AuditCoverage_Matrix` — a module without a matrix cannot classify
   its operations, and under ADR-0033 classification is functional, not documentary.

**Behavioural** — `LearnStack.Tests.Integration/Database`, Testcontainers, connected as
`learnstack_app` (`NOBYPASSRLS`) except where rule 11 says otherwise:

8. `MustClass_Audit_Writes_Share_The_Business_Transaction` — the binding test for
   [ADR-0033](../decisions/0033-audit-durability-model.md). A MUST-class command produces
   exactly one `audit_log` row **per declared intent**, all inserted on the same
   transaction as the business write — so the command that audits two resources produces
   two ([ADR-0033 Amendment 2](../decisions/0033-audit-durability-model.md)); a command
   whose durable audit write is forced to fail produces **zero** business rows and returns
   `503 audit_unavailable`. The zero-intent boundary belongs to this rule too, because it
   is the same count asserted at its lower end: a MUST-classified request under an
   unresolved, non-provisioning context declares no intent (§ 7's fourth case), so it
   writes **zero** `audit_log` rows and logs nothing at `Critical` — while the same
   request carrying `[AllowsUnresolvedTenantContext]` and `IProvisionsTenant` writes one
   row per intent under `ProvisioningTenantId` with a `NULL` `organization_id`. The pair
   is what stops the gate from being widened into the provisioning case by accident.
9. `Audit_Survives_Transaction_Rollback` — the test that closes the gap a "consumed" flag
   would have left open. A MUST-class command whose transaction is forced to roll back
   produces zero business rows and one `failed` row per declared intent. A companion case
   covers the ordinary path: a handler that calls `SaveChanges` and then returns
   `Result.Fail(...)` produces the same pair. A **faulted** `COMMIT` is the third case and
   its outcome is `indeterminate`, not `failed`: the row is re-written standalone under
   the same `AuditEntryId` with a fresh `timestamp`, and a `23505` there is evidence the
   commit landed rather than an audit failure.
10. `Audit_Classification_Does_Not_Read_The_Database_On_The_Request_Path` — with the
   `audit_config` table made unreadable, a MUST-class command still completes and still
   writes its row at the catalogue classification, and classification is never even handed
   a connection to answer a MUST with. Without this, a silent RLS-filtered empty read is
   indistinguishable from "this tenant has no overrides". The rule's other half — an
   operation absent from the catalogue rejected with `audit_unclassified_operation` — is
   **not** behavioural and is not in this list's suite: it is
   `AuditLogBehaviorTests.An_unregistered_request_is_refused_and_the_handler_never_runs`
   in `LearnStack.Tests.Unit`, because a handler can be registered there for a request the
   catalogue does not know, and the seeder's composition root has no such request to send.
11. `AuditLog_Update_Is_Column_Restricted` — as `learnstack_app`, any `UPDATE` or
    `DELETE` on `audit_log` raises `42501`. As `learnstack_platform`, an `UPDATE`
    touching only the six redactable columns succeeds, one touching any other column is
    refused by the **column grant**, a `DELETE` succeeds (the retention purge), and a
    `TRUNCATE` raises `42501` for want of the grant. The third case is the table
    **owner**, whom only the two triggers stop — `UPDATE` by the row guard and `TRUNCATE`
    by the statement guard.

`Every_PII_Module_RegistersUserReferenceLocator` is absent from the Packet 9 list above
because P03-10 supplies the locators and the redaction executor it asserts, consuming
P03-1's User foundation; the catalogue row, not this list, is where its status lives.

`Audit_Config_Failure_Rejects_Operation` from the earlier draft is **withdrawn**, not
renamed: under ADR-0033 as settled, a tenant-override read failure falls back to the
in-process catalogue rather than rejecting, so the assertion would have locked in a
platform-wide denial of service triggered by a cache outage. Entry 10 above —
`Audit_Classification_Does_Not_Read_The_Database_On_The_Request_Path` — asserts the
property that actually matters.

`AuditLogBehavior_NeverBlocks_BusinessWrites` from the ADR-0016 era is **replaced**: the
property it asserted is now true only for SHOULD/MAY-class operations, and asserting it
for MUST-class would lock in exactly the defect ADR-0033 removes.

## 14. Phasing

| Phase | Deliverable |
|-------|-------------|
| [02a Packet 9](../roadmap/phase-02a-kernel-tenancy.md) | `AuditChangeTrackerInterceptor` with the broad capture predicate, the `[PiiSensitive]` redaction gate and the size cap; `IAuditStateCapture` + impl, holding an **ordered list** of intents; `AuditLogBehavior` lit up per ADR-0033 as amended; `IAuditStore` + `PostgresAuditStore` with **four** write methods, the fourth serving `EnterPlatformAdminScope`; the classification catalogue as a **pair** — the module-owned `IAuditCatalogSource` / `IAuditCatalogBuilder` and the `IAuditCatalog` the composition root merges them into once at startup — with the six value types beside the five ports in `LearnStack.SharedKernel.Audit`; `TenantId.PlatformSentinel` and the **four** guards that enforce its invariant — `SetProvisioningTenantContextAsync`, `TenantOwnership.EnsureRealTenant`, `EventTenantContext.FromEnvelope` and, deliberately redundant at the one site every announcement passes, `SetTenantContextAsync`; `AuditEntry` aggregate and `AuditConfig` with the fail-closed MUST floor; `audit_log` as a **single plain table** with the composite primary key, org-scoped, in a fourth migration chain, with its append-only grants and its two triggers; and the named `audit` health check §§ 1, 5 and 7 read, registered through `AddHealthChecks()` at the `LearnStack.Api` composition root. |
| P02b-1 Steps 1–3 | Common audit/transaction coordinators, capture-owned audit frames, producer ancestry/receipts and no-listener trace groundwork; Steps 2–3 deliver immediate outbox enqueue, successful-save collection/promotion and owner-only domain drain. Hosted dispatch is implemented in P02b-2 Step 3; P02b-3 implements consumer delivery/inbox. |
| P02b-2 Steps 1–4 | Schema/grants and confined producer transitions with MUST audit through the row-bound fifth seam; real-role atomicity/identity proofs. Steps 1–2 completed both review rounds. Step 3 implements hosted dispatch and observation, with both independent review rounds complete; Step 4 enforcement and local closeout are complete; all four steps completed both independent review rounds. The [merge closeout](../roadmap/phase-02b-delivery-log.md#p02b-2-merge-and-closeout-2026-10-13) owns CI/merge status. |
| P02b-3 Steps 1–6 | Shared transport-owned inbox and retained delivery envelopes, durable acceptance, per-subscription audit frames and fenced business completion; independent scheduling/replay and Tenancy-owned subscriber terminal audit through the row-bound fifth seam. Ordinary executor refuses privileged subscriptions. Both real default subscriptions are Active with nested initializer MUST audits and semantic Seeder handoff; Step 6 extends classification to each concrete integration handler, with actual API/Seeder catalogue and missing-Off controls. P02b-3 is complete and merged through PR #31; its [merge closeout](../roadmap/phase-02b-delivery-log.md#p02b-3-merge-and-closeout-2026-10-15) owns final verification. |
| [03](../roadmap/phase-03-identity-admin.md) | Admin API endpoints over the audit stream; the privileged redaction executor behind `IAuditRedactor` and per-module `IUserReferenceLocator` declarations ([ADR-0108](../decisions/0108-privileged-audit-redaction.md)). |
| [06](../roadmap/phase-06-renderer-admin-studio.md) | Admin Studio audit UI: timeline view, filters, diff viewer, CSV / JSON export. |
| [09](../roadmap/phase-09-billing-integrations-analytics.md) | Hub-side `hub_audit_log` + cross-stream correlation query. |
| [11](../roadmap/phase-11-production-hardening.md) | **Scale, not correctness**, and nothing in [ADR-0028](../decisions/0028-audit-log-partition-management.md) is executed by the Packet 9 migration ([its 2026-09-07 amendment](../decisions/0028-audit-log-partition-management.md)): `PARTITION BY RANGE (timestamp)` plus monthly partitions, the daily partition-management job, the daily retention purge, off-archive policy for partitions older than a year, per-tenant retention enforcement under plan limits. Trigger: measured `audit_log` growth ([ADR-0035](../decisions/0035-demand-gated-infrastructure.md)). |

## References

- [ADR-0033](../decisions/0033-audit-durability-model.md) — Audit Durability Model
  (supersedes ADR-0016); the two durability classes, the fail-closed rules, and the
  corrected `audit_log` primary key.
- [ADR-0016](../decisions/0016-audit-log-subsystem.md) — Audit Log Subsystem
  (**superseded**; retained for its data model and coverage rationale).
- [ADR-0003 Amendment 1 + Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md)
  — organization scope on the audit row; the corrected RLS template and four-role model.
- [ADR-0028](../decisions/0028-audit-log-partition-management.md) — partition management
  via Hangfire; lands in Phase 11.
- [ADR-0035](../decisions/0035-demand-gated-infrastructure.md) — why partitioning is
  demand-gated and correctness is not.
- [Database Standards](../standards/05-database.md) — the canonical RLS template.
- [18-audit-coverage.md](../standards/18-audit-coverage.md) — MUST/SHOULD/MAY matrix
  (standard).
- [15-event-and-outbox.md](15-event-and-outbox.md) — audit fan-out to external sinks
  rides the outbox; MUST-class audit does not.
- [29-dapr-integration.md](29-dapr-integration.md) — transport; no `UserGdprDeletedIntegrationEvent`
  is introduced ([ADR-0108](../decisions/0108-privileged-audit-redaction.md)).

### Native logout notification evidence

[ADR-0098](../decisions/0098-session-targeted-back-channel-logout.md) keeps accepted/duplicate/refused/unavailable notification categories
inside the existing local BFF diagnostic exception. Provider mirror facts remain
separate: no invented tenant, durable native session ledger or atomic provider/
BFF commit follows from a successful ACK.
