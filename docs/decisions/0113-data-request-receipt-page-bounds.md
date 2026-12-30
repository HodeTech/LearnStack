# ADR-0113: Data Request Receipt Page Bounds

## Status

Accepted

**Date:** 2026-12-30
**Accepted:** 2026-12-30
**Deciders:** Codex under @cemil's delegated authority for PR #50
**Bounded supersession:** ADR-0079 § Native/UI execution and failure, response ceiling only for the two live list operations below

## Decision Drivers

- A page of 20 administrative receipts with frozen Membership identifiers,
  retained counts and export truncations can exceed 256 KiB. The API and
  SDK permit up to 100 receipts. The native reader can reject a valid page
  before the SDK validates it.
- Holding larger page snapshots would multiply retained data across 128
  slots. A list needs far less information than a detailed receipt.

## Considered Options

1. **Allow a larger decoded body on two exact reads and project before
   publication** (chosen). This preserves pagination and the snapshot pool.
2. **Reduce the page size.** This changes existing clients and still needs
   a worst-case byte budget for each receipt.
3. **Raise every native response and snapshot limit.** Unrelated operations
   would consume more memory without a demonstrated need.

## Decision

The SDK and native API transport allow at most **2 MiB of decoded body**
for HTTP 200 on `GET /api/v1/identity/me/data-requests` and
`GET /api/v1/identity/data-requests` in a live session. Only the canonical
SDK query with optional `cursor` and `limit` qualifies. Use the same SDK
limit selector before reading the stream. Other responses retain their
existing limits, including the 256 KiB ceiling for problems on these reads.

## Context

An administrative receipt can carry 256 UUIDs and 32 export truncations.
The [SDK fixture](../../frontend/packages/sdk/src/data-request-server.test.ts)
exercises 100 such receipts. Studio requests 20 per page and resolves
subject labels under [ADR-0106](0106-subject-data-requests-authority-and-status.md)
before retaining the presentation data. The snapshot keeps the count and
the first 20 identifiers per receipt. Own receipts omit those arrays on
the wire. The [Studio preload test](../../frontend/apps/web/src/server/auth/data-request-administration.test.ts)
checks a page larger than 256 KiB through the native reader and snapshot pool.

## Consequences

The two reads can use more transient memory. Validate the response and
refuse overflow before publication. The ten-second operation deadline,
authorization, retained entry, mutation receipts and
[export batches](0110-bounded-export-download-and-retained-continuation.md)
keep their existing contracts. The 256 KiB serialized snapshot and 32 MiB
aggregate snapshot ceilings still apply.

## References

- [ADR-0079](0079-bounded-identity-administration.md#nativeui-execution-and-failure)
- [API response limits](../standards/04-api-design.md#request-and-response-limits)
- [Subject data requests](../standards/07-frontend-architecture.md#subject-data-requests)
- [Delegation record](0112-decision-record-lifecycle.md#amendment-1--decision-authority-2026-12-30)
