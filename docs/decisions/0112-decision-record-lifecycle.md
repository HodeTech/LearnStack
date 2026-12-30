# ADR-0112: Decision Record Lifecycle

## Status

Accepted

**Date:** 2026-12-29
**Accepted:** 2026-12-29
**Deciders:** Codex under delegated maintainer authority

## Decision Drivers

- A reader following a decision link needs the reasoning at the original path,
  including after another decision replaces it.
- Implementation reports in Status age independently of a decision. A partial
  replacement must leave the surviving clauses easy to identify.
- Corrections already have an evidence rule. Reviewers need a separate rule
  for the lifecycle declaration and for navigation.

## Considered Options

1. **Keep records in place and separate delivery history.** Chosen because it
   preserves links, dates and reasoning while allowing a precise successor.
2. **Move old decisions to redirect files.** Rejected because the original
   anchors and context would no longer travel with references to those decisions.
3. **Append delivery updates inside Status.** Rejected because two histories of
   implementation would compete with the phase records.

## Decision

LearnStack keeps each accepted decision at its numbered path. Only a lifecycle
transition changes the declaration. Full supersession identifies the successor
with a link in that declaration. A bounded replacement keeps the original status and names
the affected clauses and successor in a dated amendment. Record the transition
in the [index](README.md) and retain the original decision and metadata.
Deprecation and full supersession also carry a dated disclosure in the old file.

Implementation evidence belongs in the
[phase records](0069-phase-documents-and-delivery-logs.md). Keep existing
delivery banners as historical snapshots. Link later navigation from the index
or an amendment. Apply [ADR-0041](0041-correcting-false-statements-in-accepted-adrs.md)
to corrections, including those inside amendments.

## Context

[ADR-0050](0050-publication-and-course-content-access.md) and
[ADR-0051](0051-ordered-text-card-presentation.md) describe the placement of
their delivery reports inside Status. Those reports describe the delivery
known then. The [redirects](README.md#redirect-adrs) record early draft names.
All four superseded decisions still have their original paths.

## Consequences

- Readers can follow an old link and see when and where the authority moved.
- Reviewers consult the phase document for delivery and read amendments
  throughout older records, including entries after References.
- CI checks new acceptances for required sections and checks prior Accepted
  records for status drift and dated disclosure. Review still establishes
  the evidence for a correction, the scope of a replacement and the meaning
  of the change.

## Amendments

### Amendment 1 — Decision authority (2026-12-30)

The maintainer (@cemil) delegated decisions for the work in
[PR #50](https://github.com/HodeTech/LearnStack/pull/50) to Codex.
That delegation covers the lifecycle record introduced in `cd9ca68c`
on 2026-12-29 and the review corrections for this change. The Deciders
field records who exercised that authority. The Decision is unchanged.

## References

- [Documentation conventions](0007-documentation-language-and-conventions.md)
- [Documentation standard](../standards/13-documentation.md#correcting-and-amending-adrs)
- [Lifecycle checks](../../scripts/adr-status.py)
