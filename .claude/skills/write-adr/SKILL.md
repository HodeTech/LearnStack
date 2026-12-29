---
name: write-adr
description: >
  Author a new Architecture Decision Record using the LearnStack template (Decision
  Drivers + Considered Options) and reserve its number. USE FOR: capturing a
  one-time architectural decision that other docs will cite, picking between two or
  more incompatible technology / pattern choices, recording the reason a rule is
  the way it is. DO NOT USE FOR: changing an existing Accepted ADR's decision
  (write a new ADR that supersedes it), correcting a false statement in an
  Accepted ADR's body (that is an erratum or a replacement under
  [ADR-0041](../../../docs/decisions/0041-correcting-false-statements-in-accepted-adrs.md),
  not a new ADR), recording day-to-day implementation choices
  (those go in code review / commit messages), or research notes (use
  `docs/analysis/`, which is gitignored).
---

# Writing a LearnStack ADR

## Purpose

Record a one-time architectural decision in `docs/decisions/NNNN-<topic>.md` using
the project's template so the decision is traceable, immutable, and properly
cross-linked.

## When to use

- A technology choice between two or more incompatible options.
- A pattern adoption that other code must comply with.
- A change to a cross-module contract.
- Decisions required by [Documentation Standards § ADRs](../../../docs/standards/13-documentation.md#adrs).

## When not to use

- Changing the decision an Accepted ADR records. Write a **new** ADR that
  supersedes it instead.
- Correcting a statement in an Accepted ADR's body that was false when it entered
  the record. That is an inline erratum, or in-place replacement where the text is
  a canonical artifact for reuse — see
  [13-documentation.md § Correcting and Amending ADRs](../../../docs/standards/13-documentation.md).
- Implementation-level choices that fit in a commit message.
- "We might do X someday" — defer until the decision is real.
- Tenant-customization rule changes that are data, not code.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Decision topic | Yes | Short title; will appear in filename and ADR header. |
| Reserved number | No | Check [decisions/README.md § Open ADR Drafts](../../../docs/decisions/README.md) first — your topic may already have a reserved number. |
| Forces / constraints | Yes | The Decision Drivers you'll list. |
| Alternatives considered | Yes | At least the chosen option and one rejected. |

## Workflow

### Step 1: Pick the number

1. Open [decisions/README.md](../../../docs/decisions/README.md).
2. If your topic is in the **Open ADR Drafts** table, use the reserved number.
3. Otherwise, use the next free number after the highest existing or reserved
   number, including Proposed records.
4. Never reuse a number. Keep superseded ADRs at their original paths.

### Step 2: Create the file

Copy the [ADR template](../../../docs/decisions/template.md) to
`docs/decisions/NNNN-<topic-kebab>.md`. Keep the template's
`# ADR-NNNN: <Title>` heading format, including the hyphen. Fill in the
number, title, date and actual deciders. Start with `Proposed`, remove unused
options and placeholders, and link the standards, decisions and phase it affects.

Omit `## Amendments` when drafting a new record. Add it with the first dated
entry before `## References`. In a record with split history, append after the
last existing amendment. Use `### Amendment N — Title (YYYY-MM-DD)`. Preserve
historical headings. A correction explains the error, evidence and every
carrier changed under [Standard 13](../../../docs/standards/13-documentation.md#correcting-and-amending-adrs).

### Step 3: Cross-link

After writing the ADR:

1. Add the record to the matching status table in the
   [decision index](../../../docs/decisions/README.md). Move the entry from
   Proposed to Active when the decision is accepted.
2. Remove the topic from the **Open ADR Drafts** table if it was reserved.
3. Update any standard that derives from this decision — set its `Derives from`
   header to include this ADR.
4. Update relevant architecture docs to cite the new ADR.
5. When a successor is accepted, update the index and preserve the older file
   and its rationale. For full supersession, update only the declaration in
   Status to `Superseded by [ADR-NNNN](NNNN-topic.md)`, filling in the
   successor's actual number and filename. For partial
   supersession, retain Status and name the affected clauses and successor.
   Both transitions and deprecation require a dated amendment in the older
   record. Delivery updates belong in the roadmap. Reserve `_redirects/` for
   historical renumbering. Follow [ADR-0112](../../../docs/decisions/0112-decision-record-lifecycle.md).

## Validation

- Ensure the **Decision Drivers** section is concrete (constraints, deadlines,
  stakeholder asks — not aesthetic preferences).
- Ensure the **Considered Options** section lists at least the chosen option **and**
  one rejected alternative, each with a reason.
- State the **Decision** in a short paragraph or bullets in the present tense.
- Ensure the **Status** is `Proposed` (flip to `Accepted` only when the team agrees).
- Keep [local research paths](../../../docs/standards/13-documentation.md) out of the body.

## Common pitfalls

- **Future tense Decision.** Use "LearnStack uses…" not "LearnStack will use…". An
  Accepted ADR is the present state.
- **Vague Drivers.** "We want flexibility" is not a driver; "Self-Hosted customers
  must run air-gapped" is.
- **One-option Considered Options.** Forces the author to compare, even briefly,
  against at least one rejected alternative. If you cannot name a rejected option,
  the decision probably isn't ADR-worthy.
- **Rewriting an Accepted ADR's Decision.** Add an Amendment (date +
  clarification), or write a superseding ADR. The two bounded corrections
  [ADR-0041](../../../docs/decisions/0041-correcting-false-statements-in-accepted-adrs.md)
  permits do not reach the decision itself: where a correction would change how
  the decision *reads* rather than what it *names*, the body stays and the
  amendment carries the reading.
- **Reusing a number.** Check all statuses and reservations in the
  [decision index](../../../docs/decisions/README.md#authoring-an-adr).
- **Forgetting the README index.** A new ADR that isn't in
  `decisions/README.md` is effectively unfindable.
