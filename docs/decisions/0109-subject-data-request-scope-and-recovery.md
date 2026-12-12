# ADR-0109: Subject Data Request Scope and Recovery

## Status

Accepted — 2026-12-12, with the maintainer's review corrections.

**Date:** 2026-12-12
**Deciders:** @cemil

## Decision Drivers

- An export currently sees only its group's audit rows. Someone acting in
  another organization through a tenant-wide Membership can have no access
  to their own audit evidence there.
- Current email ownership cannot establish who received an old invitation.
- A hold may start after filing. Closure recovery also needs a precise
  refusal without a general identity or Audit reader.

## Considered Options

1. **A job-bound Audit projection and exact recovery** (chosen). Separate
   personal access from ordinary tenant administration.
2. **Group-limited disclosure**. Some people cannot retrieve covered rows.
3. **The ordinary tenant-wide hatch or Platform credential**. Both grant
   access broader than the requested person and export purpose.

## Decision

LearnStack issues a single-purpose Audit read capability only to the actual
self-export job. Audit delivers the subject's covered tenant and sentinel
rows. Administrator exports retain exact group reach. Invitation attribution
requires the existing durable issuer or acceptor binding. Execution serializes
hold decisions with their writers, and operators can inspect the precise
blockers of an admitted closure.

## Context

### Audit export authority

The transactional job runtime supplies a scoped `IDataRequestExportWitness`
only to the two registered export roots, after their actual unit of work
starts. Issuance derives the confirmed job and attempt IDs, definition,
tenant/organization and request ID from the admitted job receipt and its
stored parameters. For each page the runtime signs a domain-separated,
versioned tuple with HMAC-SHA-256. It includes those fields, the business
connection's PostgreSQL backend PID and full `xid8`, the sequence nonce,
page ordinal, exact cursor and an expiry no later than the attempt deadline.
The closed tuple uses a fixed binary encoding. Audit receives only the
scoped capability. Normal handler dispatch cannot issue it. The API-side
job owner resolves the key through `ISecretProvider`. Provision the matching
version in restricted database custody through the migration owner. Exclude
key and witness parameters from logs and archives.

`public.fn_audit_read_subject_export` runs on the same app-role connection
and business transaction as a static, parameterized `SECURITY DEFINER`
function with `search_path=pg_catalog`. The function owner
`learnstack_audit_export` is `NOLOGIN NOINHERIT NOBYPASSRLS` with no role
memberships or schema CREATE. Only `learnstack_app` gets EXECUTE on the
entry point. The function checks the signature, PID, full transaction ID,
expiry, ordinal and cursor before reading. It calls two migration-owned
definers executable only by the projection owner.
`fn_jobs_verify_subject_export_attempt` checks the exact live transactional
attempt, definition, job parameters and announced group.
`fn_identity_verify_subject_export_request` checks the exact requested
self-export and Active User, then returns the canonical subject and subject
key and up to 4,096 of that person's current or retained Membership IDs in
the same tenant. Any larger census omits the Audit entries with a declared
bound. The projection owner has no grants on the other modules' tables.

Keep FORCE RLS. Add a SELECT-only arm in the canonical audit policy gated by
`current_user = 'learnstack_audit_export'` and an owner-private verified row
keyed to PID and full transaction ID. In the real tenant this arm admits the
subject actor, subject User entity or verified Membership entities. In the
sentinel it admits only the existing global creation and failed-attempt
operations matching the canonical subject key. The owner has SELECT only on
the audit columns for timing, row/dedup and subject selection, envelope,
actor IP/user-agent and authorized payload projection. The function returns
only its bounded projection. A GUC confers no access. Consume the ordinal
before releasing each result. Keep the selector active only during that
statement and delete the sequence state before the job commits. Rollback
clears it and retry requires a fresh attempt/transaction. The existing
application policy, write checks and Platform grants remain in force. Seek
on indexed branches and return at most 200 rows per page.

### Bundle and invitation evidence

New bundles use schema version 2. Self exports announce
`audit_scope.reach = tenant_subject_whole`. The selector includes the
subject's actor rows and their User and Membership entity rows across this
tenant. The person's matched sentinel events appear envelope-only in
`audit.entries`, merged by descending `(timestamp, id)` with tenant rows.
Those sources share one 8 MiB Audit cap. Administrators keep their exact
group reach, including the null organization case. Within the declared
reach, `complete` is true only when the whole selector ran to exhaustion
without a cap. `truncated` records the limit when it cuts the result,
including an over-bound Membership census. Projection failure rolls back the
job. Retain existing payload sanitization and the subject-actor predicate
for personal scalar fields. Old encrypted bundles retain their stored bytes.

Export the invitations the subject issued or accepted through the existing
durable User bindings. Apply third-party redaction to the issuer projection.
Unaccepted email-only invitations, old and new, are outside recipient
disclosure. Explain the limitation by category without revealing which
invitations exist.

### Hold and execution order

The exclusive canonical User transaction fence serializes activation and
release of a person's holds with the request commitments. Phase 09 writes
hold state under that fence, before any Tenant fence, and in the same
database that the gates read. The hold takes effect at commit. Before any
affected writes, the owning READ COMMITTED transaction reads the hold under
its existing fences. Export uses a shared Tenant fence, erasure an exclusive
Tenant fence, and Begin the ordered participant Tenant fences. Unavailable
hold state triggers rollback and retry. Closure Begin makes the global
eligibility commitment and Finalize continues that same act.

The export keeps one business transaction. Observe the hold before collecting
data without locking the request or taking mutation fences. When the
observation denies, acquire the User/shared Tenant fences, lock and recheck
the request version and hold before running any participant. A continuing
hold records `requested → fulfilling → blocked`, both arrows in this
transaction. If the hold cleared, roll back and retry the normal unlocked
path. When the first observation allows collection, build without those
locks and perform the authoritative recheck under the existing publish
fences. If it denies, commit the same terminal transition and MUST result.
On either blocked path record `blocked_hold` and preserve any previous
readable artifact. A concurrent cancellation or erasure that already changed
the request wins and the job discards collected bytes. A pre-commit failure
leaves the original durable state. There is no committed `fulfilling`
export. Creation refusal writes no request. Ordinary erasure keeps its
terminal refusal, including the Accepted readmission check. A refused
closure Begin keeps `scheduled` with its closed `last_refusal` code.

### Recovery and the closure witness

`PlatformClosureBlockers` maps
`GET /api/platform/v1/data-requests/{requestId}/closure-blockers` and takes the
closure ID and existing reason ticket. Use `platform.data_request.read`
and the MUST sensitive-read `platform.data_request.inspect` entry audit
with an exact path descriptor. The read shares the fenced Finalize
readiness predicate. A 200 lists up to 256 covered blockers with tenant,
organization, closed reason and current erasure ID, or a null ID when the
group lacks an open erasure. The reasons are `erasure_pending`,
`erasure_scope_short`, `erasure_required` and `export_outstanding`. A
scope-short open request is actionable when its old snapshot must be
settled before Begin can replace it. A ready closure gives an empty list. Mask absent,
completed, wrong-kind and unrelated requests as 404. An admitted scheduled
closure gives 409 before Begin. No person data appears.

`ReadRevokedMembershipForErasure` maps
`GET /api/v1/identity/memberships/{id}/erasure-target`, with the existing
`identity.membership.admin` live authorization and a MUST sensitive
Membership read. Return only Membership ID, Revoked status and revocation
time. Outside the exact group or state, return masked 404.

The operator locks the initiating closure for the same person. The User
trigger requires a due scheduled closure for Active to Closing, and a
fulfilling closure of the same person for Closing to Closed. Update User
first while that witness is still valid, then settle the request arrows
and receipt in the same transaction. Finalize can complete the person's
other scheduled/fulfilling closures in that transaction. A scheduled
sibling cannot witness Closing to Closed. Membership-tenant and sentinel
redaction retain ADR-0108's boundary. The runbook identifies retained
rows from never-member tenants and Phase 11 owns further retention review.

## Consequences

- A person with a tenant-wide Membership can obtain their own covered audit
  history. Operators can recover the exact blocking request.
- Key custody, grant census, constrained projection and forward database
  migration are prerequisites. Prior unprovable invitation recipients stay
  outside the export.

## Implementation Notes

- Qualify the real app-role job and the registered production source. Check
  missing registration and substituted request, attempt, connection, xid,
  cursor, ordinal, signature, expiry and GUC. Prove physical RLS, cross-org
  own actor/entity reach, foreign-tenant refusal, exact admin group and
  sanitized sentinel order. Measure keyset and byte/row cap behavior.
- Test hold before collection, hold clearance, hold before publication and
  a writer waiting behind the last read, plus cancel/erase/rollback/retry
  races and the older readable artifact. Verify closure siblings, matching
  User witness and absence of unrelated/superseded blockers.
- This supersedes the affected export transitions in ADR-0106 §§ 7–8 and
  the Audit and email-only recipient clauses of ADR-0107 § 3. It adds the
  exact closure witness and recovery reads to ADR-0107 §§ 1 and 7–8. Dated
  disclosures in both records identify those bounded changes.

## References

- [ADR-0033](0033-audit-durability-model.md)
- [ADR-0044](0044-audit-write-path.md)
- [ADR-0047](0047-transactional-background-job-runtime.md)
- [ADR-0072](0072-application-owned-identity-bootstrap.md)
- [ADR-0073](0073-scoped-membership-and-identity-data-foundation.md)
- [ADR-0093](0093-verified-invitation-acceptance-and-handoff.md)
- [ADR-0097](0097-retained-provider-events-and-tenant-audit-mirror.md)
- [ADR-0106](0106-subject-data-requests-authority-and-status.md)
- [ADR-0107](0107-data-request-fulfillment-and-account-closure.md)
- [ADR-0108](0108-privileged-audit-redaction.md)
- [Data Protection](../architecture/23-data-protection.md)
- [Database Standards](../standards/05-database.md)
- [Security Standards](../standards/11-security.md)
- [Audit Coverage](../standards/18-audit-coverage.md)
- [Identity module](../modules/identity/README.md)
- [Audit module](../modules/audit/README.md)
