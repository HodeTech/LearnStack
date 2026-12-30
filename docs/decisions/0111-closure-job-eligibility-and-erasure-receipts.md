# ADR-0111: Closure Job Eligibility and Erasure Receipts

## Status

Accepted — 2026-12-12, approved by the maintainer before implementation.

**Date:** 2026-12-12
**Deciders:** @cemil

## Decision Drivers

- Begin closes access globally. Before the later erasure of a served group,
  an invitation can still acquire a delivery plan and an export can still
  publish. The signed self-export Audit read cannot order either commitment
  with Begin.
- The [P03-10 register](../roadmap/phase-03-delivery-log.md#p03-10--owed-adr-amendments-and-maintainer-decisions-2026-11-23)
  records differences between the original decisions and the shipped
  transaction, ticket, grant and receipt contracts. Readers need to know
  what commits together and which counts they can rely on.

## Considered Options

1. Depend on per-group cleanup. Both commitments remain possible after
   Begin and depend on a group remaining serviceable.
2. Lock the User throughout collection and SMTP. This holds a business
   transaction across external work and changes delivery recovery.
3. Order the two short commitments with Begin. Preserve existing SMTP and
   job boundaries. Keep single-writer erasure and describe its actual
   receipt and retry semantics. **Chosen.**

## Decision

### Eligibility at the two commitments

Begin's transition to Closing takes effect at commit. Add two Boolean
projections in one forward Identity migration. Both are
`SECURITY DEFINER`, owned by `learnstack_migration`, with the search
path fixed to `pg_catalog`, qualified objects, no PUBLIC execute and an
explicit execute grant to `learnstack_app` alone among runtime roles.
Use existing owner read policies. Add no general User lookup, table
grant, RLS bypass, browser route or configurable operation.

- `public.fn_identity_invitation_prepare_allowed(uuid, uuid, uuid)` takes
  the invitation, generation and current delivery job IDs. Resolve the
  inviter from that exact pending invitation.
- `public.fn_identity_export_publish_allowed(uuid)` takes the request ID.
  Resolve the subject from that exact requested export, for either origin.

Each function verifies the session and function owner, a writable READ
COMMITTED transaction, the announced exact tenant and nullable organization,
no widening and no ambient subject selector. Derive the person from the
matching scoped row. Never accept a User ID. Return true for Active and
false only for an established Closing or Closed state. Missing, stale or
inconsistent evidence confers no authority. A missing or changed business
row follows the existing locked stale-work path. Unknown User state or a
database failure on a current row aborts the attempt. A failed observation
cannot cancel a request or authorize a delivery.

The app role can learn eligibility for the matching scoped record. This
bit grants no right to act. Confine reads to the two typed Identity job
paths and their stores with the actual owning operation and current job.
Require separate SQL statements after lock waits to read committed state.
Keep the trigger-only User status witness and signed Audit verifier intact.

1. Invitation Prepare holds the shared tenant fence and locks the invitation.
   Begin takes every participant tenant fence exclusively. Recheck the
   generation, pending state, expiry, current job and inviter before returning
   a plan. An inactive inviter follows the existing obsolete-plan refusal.
   A plan that committed first retains ADR-0093's delivery semantics. SMTP
   can still deliver such a message. Keep Finalize able to record its result
   and keep acceptance subject to current admission. No database lock
   survives into SMTP.
2. Export observes eligibility before collection. An inactive observation
   goes directly to the locked decision. After any collection, take the
   subject's exclusive User fence, shared tenant fence and request row lock
   in that order. Recheck kind, status, version and eligibility before
   publication. A confirmed inactive subject cancels the still-requested
   export in that transaction using the existing `requested → cancelled`
   arrow and attributed job result. Write no new artifact, ticket or purge
   job and leave prior artifacts for the existing withdrawal path. For
   Active subjects preserve ADR-0109's hold checks. If the signed projection
   loses eligibility mid-read, roll back and retry from the first observation.
   A cancellation or erasure that won the lock remains authoritative.

### Existing job and storage contracts

- One transactional erasure attempt commits its participant progress,
  retained counts, Identity changes and required audit together. Failure
  rolls back the whole attempt. Identity is the sole participant writing
  domain rows. Other participants describe retained data. The operator
  builds the privileged plan from the locked request and Audit executes it
  separately. A second writing module must establish its own durable
  handoff before its first write. The prohibition on cross-module writes
  in one transaction stands.
- A dead job can make a receipt read failed before storage changes. At
  refiling, lock the old request and recheck the dead job before moving a
  requested export or due scheduled erasure through fulfilling to failed
  with `execution_failed` in the same transaction. Inspection is read-only.
  This does not fail a closure or an already fulfilling fan-out.
- App request updates include refusal, failure, completion and update
  stamps. Artifact updates include purge, version and update stamps.
  Platform can update the closure refusal and read only artifact ID, tenant,
  request, status and expiry for inspection. Preserve the transition guards
  and column inventories in
  [Database Standards](../standards/05-database.md#data-request-operator-storage)
  and [closure storage](../standards/05-database.md#account-closure-storage).
  These reflect existing grants. This decision adds no column privileges.
- A readable export prevents replacement by an administrator. The subject
  may replace it. The relay reads in order. A bound and unexpired ticket
  admits any valid index or contiguous range until a successful read of the
  last chunk consumes it transactionally with the MUST audit. Unconsumed
  ranges may repeat. There is no server-side sequence cursor. Keep ADR-0110's
  limits, single attachment, owner isolation and bounded retries.

### What each reader receives

The group receipt reports only attributable counts for that group. On
completion replace preliminary Audit counts with final group counts.
Keep wider redaction totals and unscoped evidence with the operator.
Closure intent carries per-tenant detail through 200 tenants, then totals.
A tenant administrator can see the local fan-out erasure and its origin,
never the closure request or other groups. Honor the unserved-group receipt
and exact sibling completion under ADR-0107 Amendment 1 and ADR-0109.

Report retained transport, execution, idempotency, invitation envelope and
external-copy categories in the explanatory copy where there is no reliable
subject count. A missing count does not imply zero. Give operators the
[retention schedule](../standards/18-audit-coverage.md#retention) through the
[erasure runbook](../runbooks/data-erasure.md#reading-the-result). Do not
assign one target to a mixed-class receipt or promise an executed purge.
Phase 11 owns physical purge and offboarding. Preserve ADR-0108's scoped
redaction, actor protection and linkable-reference disclosure.

## Consequences

An operator can distinguish preparation from delivery and group evidence
from the wider privileged act. The additional decisions cost indexed
lookups on job attempts. No User key or subject identifier appears in the
new responses. A waiting job can retry after a storage failure.

## Implementation Notes

- On acceptance, disclose the bounded replacements in ADR-0106 §§ 3, 7–8,
  ADR-0107 §§ 1, 4, 6–9 and ADR-0108 §§ 3, 6, 8 by dated amendments.
  Update Identity, the database and test catalogues and the runbooks.
- Use the physical app role for both projections. Test wrong group, missing
  row, obsolete generation and job, owner/grant drift and a missing or
  substituted call site. Exercise both lock orders with a committed Begin
  and a rollback, each export origin, a prior file, a failed MUST write and
  retry, and preparation before and after Begin. Prove late Finalize still
  records an already admitted outcome.
- Verify participant rollback on failure, dead-job reconciliation, repeat
  and final ticket reads, exact grant census and distinct report audiences.
  Keep the 200/201 boundary and actual second-tenant login after erasure.

## Amendments

### Amendment 1 — Context for closure ordering (2026-12-29)

[ADR-0107](0107-data-request-fulfillment-and-account-closure.md) separates
global Begin from later group erasure. During that interval a job can still
reach a publication or preparation commitment. A successful eligibility
read at collection time cannot establish eligibility at commit. The two
short ordered checks address that interval and preserve prior preparation
receipts. The Decision is unchanged.

## References

- [ADR-0047](0047-transactional-background-job-runtime.md)
- [ADR-0093](0093-verified-invitation-acceptance-and-handoff.md)
- [ADR-0106](0106-subject-data-requests-authority-and-status.md)
- [ADR-0107](0107-data-request-fulfillment-and-account-closure.md)
- [ADR-0108](0108-privileged-audit-redaction.md)
- [ADR-0109](0109-subject-data-request-scope-and-recovery.md)
- [ADR-0110](0110-bounded-export-download-and-retained-continuation.md)
- [Phase 03](../roadmap/phase-03-identity-admin.md#phase-exit-decision)
