# 05 — Database Standards

**Status:** Active
**Derives from:** [ADR-0002 Initial Architecture](../decisions/0002-initial-architecture.md)
(Amendments 1 + 2),
[ADR-0003 Tenant Isolation Defense in Depth](../decisions/0003-tenant-isolation-defense-in-depth.md)
(Amendment 1: Organization Scope; **Amendment 3: corrected RLS policy template and
database role model**; **Amendment 5: the UPDATE/DELETE guards exclude an
organization-scoped session from tenant-wide rows**; **Amendment 6: exact INSERT
scope and independently enforced parent mirrors**),
[ADR-0006 Events and Outbox](../decisions/0006-events-and-outbox.md)
(Amendment 1: Dapr pub/sub dispatch transport),
[ADR-0038 Cross-Cutting Port and Event Contracts](../decisions/0038-cross-cutting-port-and-event-contracts.md),
[ADR-0017 Tenant + Organization Hierarchy](../decisions/0017-tenant-organization-hierarchy.md),
[ADR-0031 PostgreSQL — Start on 18.x](../decisions/0031-postgresql-major-version.md)
(Amendment 1: the built-in is `uuidv7()`),
[ADR-0037 Idempotency Key Contract](../decisions/0037-idempotency-key-contract.md),
[ADR-0039 The Optimistic Concurrency Token](../decisions/0039-optimistic-concurrency-token.md),
[ADR-0040 The Ambient Unit of Work](../decisions/0040-ambient-unit-of-work.md),
[ADR-0044 The Audit Write Path](../decisions/0044-audit-write-path.md)
(§ 9 with Amendment 1: `audit_log` is tenant-owned and org-scoped, `audit_config`
tenant-owned and tenant-wide; **Amendment 3: the platform sentinel's guards sit on the
write path, not on the `tenants` CHECK**),
[ADR-0045 The Entitlement and Feature-Flag Socket](../decisions/0045-entitlement-and-feature-flag-socket.md)
(§ 5: `platform_killswitches` is the second platform-scoped table; **Amendment 1: it
ships unwritten**).
Public-read additions derive from
[ADR-0052](../decisions/0052-anonymous-public-read-boundary.md).
Tenant API authentication additions derive from
[ADR-0064](../decisions/0064-tenant-api-authentication-boundary.md).
Producer additions derive from
[ADR-0057](../decisions/0057-transactional-event-production-and-completion.md).
Delivery/recovery additions derive from
[ADR-0046](../decisions/0046-durable-event-delivery-and-recovery.md).
Ordinary-job acquisition guards derive from
[ADR-0047](../decisions/0047-transactional-background-job-runtime.md).
Vendor-maintenance configuration and source deadlines derive from
[ADR-0058](../decisions/0058-bounded-stock-hangfire-maintenance.md).
Actual runtime/source ownership additionally derives from
[ADR-0059](../decisions/0059-owned-hangfire-server-generations.md), qualified by
[ADR-0060](../decisions/0060-fatal-hangfire-startup-and-unsafe-unwind.md).
Identity storage and global audit authority additionally derive from Accepted
[ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md),
[ADR-0073](../decisions/0073-scoped-membership-and-identity-data-foundation.md) and
[ADR-0074](../decisions/0074-membership-admission-under-ordered-locks.md).

Live authorization and evidence source contracts additionally derive from Accepted
[ADR-0076](../decisions/0076-live-scoped-authorization.md) and
[ADR-0077](../decisions/0077-trusted-authorization-evidence.md).
Fixed-seed prerequisite authority and the complete tenant-bound seed-write proof
additionally derive from
[ADR-0080](../decisions/0080-fixed-seed-prerequisite-read-scope.md).

Custom-field storage, consent recovery, fencing and replay-key custody additionally
derive from Accepted
[ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md).

PostgreSQL schema, EF Core, and migration conventions.

## Database

- **PostgreSQL 18+** in all environments.
- One database per environment; single schema (`public`).
- One `DbContext` per module (not one global).
- Schema migrations live with the owning module.

Six migration chains currently exist: Tenancy, Platform, Audit, Identity,
Customization and Education. The complete applied-table census, including job
and pinned vendor storage, is checked independently from `pg_catalog` by
[`SchemaTableClasses`](../../backend/tests/LearnStack.Tests.Integration/Database/SchemaTableClasses.cs).
See the [current census](#applied-census-and-qualification) for the totals and scope.
The [Identity contract](#identity-storage-contract) owns the implemented sixth
chain and its bounded database authority.

## Naming

| Element | Convention | Example |
|---------|------------|---------|
| Tables | `snake_case`, plural | `course_versions` |
| Columns | `snake_case` | `published_at` |
| Primary keys | `id` (`uuid`) | `id` |
| Foreign keys | `<entity>_id` | `course_id` |
| Indexes | `ix_<table>_<columns>` | `ix_lessons_tenant_id_course_id` |
| Unique indexes | `ux_<table>_<columns>` | `ux_course_translations_tenant_id_locale_slug` |
| Check constraints | `ck_<table>_<rule>` | `ck_course_translations_slug_format` |
| RLS policies (tenant-owned) | `<table>_isolation` — exactly one permissive policy | `courses_isolation` |
| RLS policies (restrictive guards) | `<table>_org_write_guard` / `<table>_org_delete_guard` | `courses_org_write_guard` |
| RLS policies (platform-scoped) | `<table>_read` / `<table>_insert` / `<table>_update` / `<table>_delete` | `platform_host_to_tenant_read` |
| Triggers | `tg_<table>_<purpose>` | `tg_courses_set_updated_at` |
| Functions | `fn_<purpose>` | `fn_set_updated_at` |
| Read-model tables | `public_<module>_<concept>` | `public_education_course_summaries` |
| Outbox | `outbox_messages` (global) | |
| Shared inbox / delivery ledger | Tuple primary key; [canonical DDL](#inbox) | `inbox_messages` / `event_deliveries` |

`learnstack_` prefix reserved for system-wide objects (roles, extensions).

Two names on `audit_log` diverge, both because two Accepted records fix them, and
neither is a precedent:

- the trigger `audit_log_append_only_guard`, carried in that spelling by
  [ADR-0033](../decisions/0033-audit-durability-model.md),
  [ADR-0044 § 9](../decisions/0044-audit-write-path.md) and the DDL in
  [Audit Subsystem § 7](../architecture/31-audit-subsystem.md);
- the primary key `audit_log_pkey`, written that way in
  [ADR-0033](../decisions/0033-audit-durability-model.md) and
  [ADR-0016](../decisions/0016-audit-log-subsystem.md).

Everything else on that table takes the forms above — `ck_audit_log_outcome`,
`ix_audit_log_tenant_id_timestamp`, `fn_audit_log_append_only`,
`tg_audit_log_no_truncate` — and so does every trigger, function and constraint a
migration adds from here.

## Tenant-Owned and Organization-Scoped Tables

P02b-5's [tenant API boundary](../decisions/0064-tenant-api-authentication-boundary.md)
adds no table, role, grant or RLS exception. Its actor/scope projection is not a
persisted User/Membership model; Phase 03 owns that identity domain. AccountSite
uses the existing application-role physical ReadOnly owner and independently
checked host scope. The canonical isolation templates below remain unchanged.

Every tenant-owned table **must** carry `tenant_id` + one RLS policy + an EF filter.
Org-scoped tables additionally carry an `organization_id` column (nullable when the row
may be tenant-wide), and the organization term is `AND`-ed into that same policy per
[ADR-0017](../decisions/0017-tenant-organization-hierarchy.md) and
[ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md).

> **One permissive policy per table.** The natural instinct is to write a tenant policy
> and an organization policy. Do not. `CREATE POLICY` is permissive by default and
> PostgreSQL combines permissive policies with `OR`, so a second permissive policy
> **widens** access instead of narrowing it. This is not theoretical — it is the defect
> ADR-0003 Amendment 3 corrects, and it made every tenant-wide row visible to every
> tenant. A second policy is allowed only when it is declared `AS RESTRICTIVE`, which
> combines with `AND` and therefore cannot widen anything. The template below uses
> one permissive isolation policy and two restrictive write guards.

```sql
CREATE TABLE courses (
    id              uuid PRIMARY KEY,
    tenant_id       uuid NOT NULL,
    organization_id uuid NULL,                -- org-scoped; null = tenant-wide
    slug_key        varchar(160) NOT NULL,    -- stable authoring handle; NOT routable
    -- No title, no description, no slug: translatable columns live in
    -- course_translations per ADR-0008. See § Translation satellite tables.
    -- ... domain columns ...
    created_at      timestamptz NOT NULL,       -- supplied by MarkCreated from IClock
    created_by      uuid NOT NULL,
    -- NULL until the first update. MarkCreated stamps only created_*; a row that
    -- has never been changed has no updater, and NOT NULL here would fail every
    -- INSERT. Order by `coalesce(updated_at, created_at)` when you want
    -- last-touched.
    updated_at      timestamptz NULL,
    updated_by      uuid NULL,
    -- Unconditional, not opt-in: AuditableEntity<TId> implements ISoftDelete for
    -- every aggregate, so EF maps these on every table that derives from it. A
    -- table that omitted them would fail to materialize its own entity.
    deleted_at      timestamptz NULL,
    deleted_by      uuid NULL,
    row_version     bigint NOT NULL DEFAULT 0,
    -- Composite unique on (tenant_id, id) exists solely so child tables can
    -- carry a composite FK. See § Foreign keys between tenant-owned tables.
    -- It contains the primary key, so § Soft Delete's partial rule exempts it.
    CONSTRAINT ux_courses_tenant_id_id   UNIQUE (tenant_id, id),
    CONSTRAINT ck_courses_slug_key_format CHECK (
        slug_key ~ '^[a-z0-9]+(-[a-z0-9]+)*$'
        AND slug_key !~ '^[0-9a-f]{32}$'
        AND slug_key !~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
    )
);

-- slug_key is unique per tenant among live rows. A table with deleted_at takes a
-- partial unique INDEX: PostgreSQL has no partial UNIQUE table constraint, and a
-- table-wide one lets a deleted row hold its key forever (§ Soft Delete).
CREATE UNIQUE INDEX ux_courses_tenant_id_slug_key
    ON courses (tenant_id, slug_key) WHERE deleted_at IS NULL;

-- Enable *and* force: without FORCE, the table owner bypasses its own policies.
ALTER TABLE courses ENABLE ROW LEVEL SECURITY;
ALTER TABLE courses FORCE  ROW LEVEL SECURITY;

-- ONE permissive policy, ONE AND-ed predicate. Two permissive policies would be
-- OR-ed together and a tenant-wide row (organization_id IS NULL) would satisfy
-- the organization half on its own — visible to every tenant.
--
-- NULLIF(..., '') is not decoration. A customized (dotted) GUC becomes a session
-- placeholder the first time it is assigned, and its reset value is the empty
-- string, not "undefined". On a pooled connection whose previous transaction set
-- app.tenant_id and whose next one forgets to, current_setting(..., true) returns
-- '' and ''::uuid RAISES instead of filtering. NULLIF turns that into NULL, and a
-- NULL policy result is false for both USING and WITH CHECK — fail-closed for the
-- never-set path and the reset path alike.
CREATE POLICY courses_isolation ON courses
    USING (
        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
        AND (
            organization_id IS NULL                                                                -- tenant-wide row
            OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid    -- caller's org
            OR current_setting('app.scope', true) = 'tenant'                                       -- tenant-scope READ
        )
    )
    WITH CHECK (
        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
        AND (
            (organization_id IS NULL
             AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
            OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
        )
    );

-- The tenant-scope hatch above widens READS across organizations, which is what
-- cross-org reporting needs. It must not widen writes — but USING is also what
-- selects the rows an UPDATE may target, and for DELETE it is the ONLY gate
-- (PostgreSQL has no WITH CHECK for DELETE). Without the restrictive policy
-- below, a tenant-scope session could delete another organization's rows, or
-- reassign them to itself. Each guard's first arm is AND-ed with "the session has no
-- organization", because the bare `organization_id IS NULL` admitted the reverse: an
-- ORG-scoped session rewriting the tenant-wide fallback every other organization reads.
-- Measured on the shipped schema before the correction.
CREATE POLICY courses_org_write_guard ON courses
    AS RESTRICTIVE FOR UPDATE
    USING (
        -- A tenant-wide row (organization_id IS NULL) belongs to no organization, so a
        -- session that HAS one is writing outside its own when it touches one. The
        -- first arm therefore requires the session to be tenant-scope as well.
        (organization_id IS NULL
         AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
        OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
    );

CREATE POLICY courses_org_delete_guard ON courses
    AS RESTRICTIVE FOR DELETE
    USING (
        -- A tenant-wide row (organization_id IS NULL) belongs to no organization, so a
        -- session that HAS one is writing outside its own when it touches one. The
        -- first arm therefore requires the session to be tenant-scope as well.
        (organization_id IS NULL
         AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
        OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
    );

-- No standalone index on tenant_id: ux_courses_tenant_id_id is a b-tree with
-- tenant_id leading and serves a tenant-only lookup (the partial slug_key index
-- serves only queries that exclude deleted rows). One composite index carries the
-- organization dimension.
-- Deliberately NOT partial: the policy's `organization_id IS NULL` branch matches
-- every tenant-wide row, and a b-tree indexes NULLs, so the non-partial form serves
-- both branches of the predicate.
CREATE INDEX ix_courses_tenant_id_organization_id ON courses (tenant_id, organization_id);
```

### Foreign keys between tenant-owned tables

**Every foreign key between two tenant-owned tables is composite on `tenant_id`.**

PostgreSQL evaluates referential integrity at **runtime** as a security-restricted
operation on behalf of the table owner, and those RI triggers are **not subject to Row
Level Security** ([PostgreSQL row-security documentation](https://www.postgresql.org/docs/18/ddl-rowsecurity.html)).
Constraint validation also checks existing rows regardless of their RLS visibility:
`ALTER TABLE … ADD CONSTRAINT` checks all existing rows unless `NOT VALID` skips
that scan; `VALIDATE CONSTRAINT` performs the deferred check
([PostgreSQL ALTER TABLE documentation](https://www.postgresql.org/docs/18/sql-altertable.html)).
An ordinary `UPDATE` backfill remains subject to RLS; see [Data Migrations](#data-migrations).
A single-column `lessons.course_id → courses.id` therefore lets a row in tenant A
reference a row in tenant B: the child's own `WITH CHECK` passes because its
`tenant_id` is A's, and the FK check passes because it can see B's row. The result is a
permanent cross-tenant reference in the one system whose top-line threat is
cross-tenant leakage — and it is invisible to every policy, because no policy ran.

```sql
CREATE TABLE lessons (
    id          uuid PRIMARY KEY,
    tenant_id   uuid NOT NULL,
    course_id   uuid NOT NULL,
    -- ... domain columns ...
    CONSTRAINT fk_lessons_course
        FOREIGN KEY (tenant_id, course_id) REFERENCES courses (tenant_id, id)
        ON DELETE RESTRICT
);
-- Plus an index led by (tenant_id, course_id) — § Indexes: index every foreign key.
```

The parent therefore carries `UNIQUE (tenant_id, id)` purely to be referenceable this
way. The cost is one redundant-looking unique index per parent table; the alternative is
a class of cross-tenant corruption that no RLS policy can catch.

**One written exception: the self-keyed parent.** `tenants` has no `tenant_id`
column — its `id` *is* the tenant id — so it can carry no `UNIQUE (tenant_id, id)`
and the composite form is not expressible for the one foreign key every other
tenancy table needs. `organizations.tenant_id` and its peers therefore reference
`tenants (id)` with a **single column**, and that is safe on this rule's own
reasoning: the composite form exists because a referential-integrity check runs
with row security bypassed and a single-column child FK could point at another
tenant's row. Here the referencing column *is* `tenant_id`, so pointing
elsewhere would be pointing at a different tenant by definition, which the
child's own `WITH CHECK` already refuses. The exception is exactly one table
wide among tenant-owned parents.

**Tenant-owned to global self-identity is the third relationship shape.** Under
ADR-0072/0073, same-module `memberships.user_id` references global `users.id`,
indexed with `ON DELETE RESTRICT`, without a tenant composite: User has no tenant
key. The [Identity storage contract](#identity-storage-contract) owns its exact
admission guard, which refuses unknown/nonadmitting targets before FK diagnostics.
Audit actor columns gain no User FK. This shape is implemented;
every other tenant-owned parent retains the composite or self-keyed shape above.

**`ON DELETE RESTRICT` on every foreign key whose parent is an aggregate root,
until a phase owns deprovisioning.** A cascade from `tenants` or `organizations`
downward would be a tenant-deletion path nobody has designed — see the note in
§ GRANT matrix that tenant hard-deprovisioning has no owning phase. `RESTRICT`
makes the absence loud.

The standing exception is a **child inside an aggregate boundary**, which
cascades from its own root: it is not an independent row, and outliving its root
would leave it referring to nothing. That is deletion *within* an aggregate, not
deletion *of* one, and it is why the two fences differ. Two shapes are in the
class — **translation satellites** (`course_translations` and `lesson_translations`,
implemented in P02d-1 Step 2), and `tenant_level_taxonomy_items`, whose composite key
names the taxonomy revision it belongs to and which is meaningless without it. A cascade from anything that is *not* a
root's own child is still a decision, not a convenience, and it needs a record.

**Implemented in P02d-1 Step 2:** `Course` and `Lesson` are separate aggregate roots;
`lessons → courses` is `ON DELETE RESTRICT`. Each root contains its own translations,
whose foreign key cascades from that root. The
[Education data model](../modules/education/README.md#data-model-and-invariants)
owns this interim hierarchy and the preservation obligations for Phase 05's versioned
model. This decision does not introduce a content-deletion command.

**The circular reference, and why it is still composite.**
`tenants.default_organization_id` points at `organizations`, which points back at
`tenants`. This direction is **not** covered by the self-keyed exception above —
that exception exists only because `tenants` has no `tenant_id` column to pair
with, and here the *child* side does: `tenants.id` **is** the tenant id, and
`organizations` already carries `UNIQUE (tenant_id, id)`. So the composite form is
expressible and is required:

```sql
CONSTRAINT fk_tenants_default_organization
    FOREIGN KEY (id, default_organization_id) REFERENCES organizations (tenant_id, id)
    ON DELETE RESTRICT
```

Single-column here would be the exact hole the rule closes: referential-integrity
checks run with row security bypassed, so tenant A could commit a permanent
pointer at tenant B's organization — a row A cannot even see. Under `MATCH SIMPLE`
the check is skipped entirely while `default_organization_id` is null, which is
what makes the nullable column safe before the `UPDATE` lands.

The column is **nullable**, and the provisioning transaction inserts the tenant,
inserts its default organization, then `UPDATE`s the tenant — three statements in
one transaction rather than a `DEFERRABLE INITIALLY DEFERRED` constraint, because
a deferred constraint moves the failure to `COMMIT`, where the error names the
constraint and not the statement that broke it.

This block is the **single canonical RLS template**.
[ADR-0003 Amendment 3](../decisions/0003-tenant-isolation-defense-in-depth.md),
[Tenant Isolation](../architecture/09-tenant-isolation.md) and
[ADR-0017](../decisions/0017-tenant-organization-hierarchy.md) link here rather than
repeating it — a template copied into four documents is a template that drifts in four
directions.

Rules:
- `tenant_id` is the **first column** of every composite index unless profiling proves
  otherwise.
- Every tenant-owned table carries **exactly one** policy whose predicate `AND`s the
  tenant term with the organization term. A tenant-wide table simply omits the
  organization half. If a second policy is ever genuinely needed it must be declared
  `AS RESTRICTIVE`; a second permissive policy widens access rather than narrowing it.
- Every tenant-owned table declares both `ENABLE` and `FORCE ROW LEVEL SECURITY`.
- Every policy carries an explicit `WITH CHECK`. `USING` governs which rows are
  visible; `WITH CHECK` governs which rows may be written. The `app.scope = 'tenant'`
  escape hatch is deliberately **absent** from `WITH CHECK`: a tenant-scope reporting
  query may read across organizations, but nothing may write outside its organization.
  `WITH CHECK` does not deliver that property on its own. PostgreSQL has no `WITH CHECK`
  for `DELETE`, and `USING` is also what selects the rows an `UPDATE` may target — so
  the two `AS RESTRICTIVE` `FOR UPDATE` / `FOR DELETE` guards in the template above are
  what actually close the `USING`-only write paths. They are part of the template for
  every organization-scoped table, not an optional hardening step. `WITH CHECK`'s
  tenant-wide arm also requires an unset or empty `app.organization_id`: an
  organization-scoped session may read a tenant-wide row but may neither insert,
  update nor delete one. P02d-1 Step 1 applied this accepted
  [ADR-0003 Amendment 6](../decisions/0003-tenant-isolation-defense-in-depth.md#amendment-6--insert-scope-and-parent-mirrors-2026-09-14)
  correction to the existing `tenant_settings` and `audit_log` policies by forward
  migrations; Step 2 applies it to all four Education tables. Applied migrations
  are not rewritten.
- The session variable names `app.tenant_id`, `app.organization_id`, `app.scope`,
  `app.resolving_host`, `app.identity_authority_id` and `app.identity_subject_key`
  are canonical and the six-name set is closed; do not invent alternatives
  (`app.current_tenant_id`, `learnstack.tenant_id`, …). `app.tenant_id` and
  `app.organization_id` are set inside the ambient transaction — by
  `TransactionBehavior` in the general case, and by each of the out-of-band setters on
  the transaction it opens ([Security Standards § The out-of-band setters](11-security.md)).
  `app.scope` has an implemented operation-bound carrier under Accepted ADR-0076's
  [operation-bound read authority](#operation-bound-read-authority); it derives
  from a live eligible Tenant capability plus a declared tenant-wide operation
  and binds EF/SQL to the actual owner generation. The
  separate [fixed-seed prerequisite authority](#fixed-seed-prerequisite-read-authority)
  admits only its closed temporary verification on an existing ordinary owner.
  It adds scope-only enable/clear sites, not a Tenant setter. The
  [Phase 03 Status block](../roadmap/phase-03-identity-admin.md) owns current
  qualification and review state. The placement rule
  applies to that carrier unchanged. `app.resolving_host` is set by
  `CachedHostToTenantResolver` alone, in its own short read-only transaction, and is
  read by exactly one policy — see § Table classes. Always call `current_setting` with
  the second argument `true` (missing-OK), and always wrap the result in `NULLIF(…, '')`,
  so an unset context yields `NULL` and the predicate filters the row out rather than
  raising inside a pooled connection.
  Only the [enumerated global owners](#global-owners-and-privileges) set the last
  two, transaction-locally from verified facts. Missing/reset/malformed identity
  values fail closed; identity announcements add no tenant-context setter. Their
  implementation follows the global owner contract below.
- The application sets `app.tenant_id` and `app.organization_id` with `SET LOCAL`
  **inside the ambient transaction**, after it opens. These settings are
  transaction-local: set before the transaction begins — in a MediatR behavior that
  runs earlier, or in a connection interceptor that fires at connection open — they are
  discarded before the query they are meant to protect ever runs. See
  [Security Standards § Tenant Context](11-security.md).
- `organization_id` on a tenant-owned row is **immutable after insert**, enforced by a
  `BEFORE UPDATE` trigger. The function is declared once and the trigger once per
  org-scoped table, in the migration that creates it:

  ```sql
  CREATE FUNCTION fn_organization_id_immutable() RETURNS trigger AS $$
  BEGIN
      IF NEW.organization_id IS DISTINCT FROM OLD.organization_id THEN
          RAISE EXCEPTION
              'organization_id is immutable after insert (table %)',
              TG_TABLE_NAME
              USING ERRCODE = '23514';
      END IF;
      RETURN NEW;
  END;
  $$ LANGUAGE plpgsql;

  CREATE TRIGGER tg_courses_organization_id_immutable
      BEFORE UPDATE ON courses
      FOR EACH ROW EXECUTE FUNCTION fn_organization_id_immutable();
  ```

  `IS DISTINCT FROM` rather than `<>`, so a move to or from `NULL` — tenant-wide to
  org-scoped, or back — is caught too; `<>` is `NULL` when either side is null and the
  trigger would pass. The restrictive `UPDATE` guard does not cover this: it admits the
  row when the *new* `organization_id` is the caller's own, which is exactly the
  re-parenting move. A row does not move
  between organizations: its audit rows
  ([ADR-0044 § 9](../decisions/0044-audit-write-path.md)), its storage prefix
  `tenants/{tenant_id}/organizations/{organization_id}/…` and its cache-key prefix are
  all organization-qualified per
  [ADR-0017](../decisions/0017-tenant-organization-hierarchy.md), so re-parenting would
  orphan three subsystems at once. Moving content between organizations is a copy, not
  an update.

  The shared function names no primary-key column: translation satellites have no
  `id`, and a violation must remain `23514` rather than a missing-field error.
  Tenancy owns the function; every dependent chain installs its own table triggers
  after Tenancy has applied (§ Migrations). This obligation follows the **org-scoped
  table class**, not the mere presence of `organization_id`: the platform host map
  and tenant-wide outbox metadata are not org-scoped rows. `audit_log` satisfies it
  through its append-only guard, whose refusal of an organization change must be
  proved independently of the role's absent UPDATE privilege.

  The closed invitation SMTP control-metadata class has its own insert-only and
  scope-frozen guards under [Provider records and ordinary staging](#provider-records-and-ordinary-staging).
  Its exact bodies, role privileges and independent mutation controls participate
  in the applied-schema census; a new metadata label is not an exemption.

### Parent organization mirrors

When a child must share its parent's organization, its factory derives the scope
from that parent. The database independently enforces the same equality with a
`SECURITY INVOKER` row trigger on **both INSERT and UPDATE**, in addition to the
tenant-composite foreign key and the immutability trigger. The following is the
canonical form; substitute the owning child, parent and parent-id column:

```sql
CREATE FUNCTION public.fn_lesson_translations_parent_scope() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY INVOKER
    SET search_path = pg_catalog
AS $$
DECLARE
    parent_organization_id uuid;
BEGIN
    SELECT parent.organization_id INTO parent_organization_id
    FROM public.lessons AS parent
    WHERE parent.tenant_id = NEW.tenant_id AND parent.id = NEW.lesson_id
    FOR KEY SHARE;

    IF NOT FOUND OR parent_organization_id IS DISTINCT FROM NEW.organization_id THEN
        RAISE EXCEPTION 'parent scope is unavailable or mismatched (table %)', TG_TABLE_NAME
            USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER tg_lesson_translations_parent_scope
    BEFORE INSERT OR UPDATE ON public.lesson_translations
    FOR EACH ROW EXECUTE FUNCTION public.fn_lesson_translations_parent_scope();
```

P02d-1 Step 2 implements this control on `lessons`, `course_translations` and
`lesson_translations`. The applied schema and its planted violations are covered by
[EducationStructureTests](../../backend/tests/LearnStack.Tests.Integration/Database/EducationStructureTests.cs);
[EducationIsolationTests](../../backend/tests/LearnStack.Tests.Integration/Database/EducationIsolationTests.cs)
exercises insertion through separately authenticated `learnstack_app` connections;
[EducationParentScopeTests](../../backend/tests/LearnStack.Tests.Integration/Database/EducationParentScopeTests.cs)
exercises reparenting and the parent lock before the FK executes.
Identity's Membership profile/assignment children participate in the same
model/applied-schema census under the
[Identity storage contract](#identity-storage-contract).

The lookup carries **both** tenant and parent identity, runs under the caller's RLS,
and uses `IS DISTINCT FROM` so tenant-wide `NULL` is compared as a value. A missing,
hidden or mismatched parent produces the same `23514`, without exposing its identity
or scope. `FOR KEY SHARE` holds the parent until the transaction ends, closing the
delete/reinsert race in which the same parent id could otherwise acquire another
organization between the check and the child commit. Schema-qualified relations and
the restricted `search_path` prevent a temporary relation from shadowing the parent.

The composite foreign key remains independent: the trigger does not replace the
tenant-reference invariant. PostgreSQL runs BEFORE triggers ahead of policy and
constraint checks, so the complete stack can refuse an invalid child with `23514`
before RLS (`42501`) or the foreign key (`23503`) executes. Isolation tests exercise
the complete stack and each layer separately, with positive controls. A test-only
control removal or privilege grant must commit in a disposable database before a
separate authenticated `learnstack_app` connection tests the remaining layer; neither
an owner connection nor `SET ROLE` is an isolation proof.

### Translation satellite tables

A `<entity>_translations` table is independently protected as a tenant-owned table
and gets the full template. In the domain it is a contained entity of its parent:

```sql
CREATE TABLE course_translations (
    course_id       uuid NOT NULL,
    tenant_id       uuid NOT NULL,     -- a real column; RLS is per table, never inherited
    organization_id uuid NULL,         -- mirrors the parent; for RLS, never for uniqueness
    locale          varchar(35) NOT NULL,
    title           text NOT NULL,
    slug            varchar(160) NOT NULL,
    -- ... other translatable columns ...
    PRIMARY KEY (course_id, locale),
    CONSTRAINT ck_course_translations_slug_format CHECK (
        slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'
        AND slug !~ '^[0-9a-f]{32}$'
        AND slug !~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
    ),
    CONSTRAINT ux_course_translations_tenant_id_locale_slug
        UNIQUE (tenant_id, locale, slug),
    CONSTRAINT fk_course_translations_course
        FOREIGN KEY (tenant_id, course_id) REFERENCES courses (tenant_id, id)
        ON DELETE CASCADE
);

-- Index every foreign key (§ Indexes): neither the primary key, led by course_id,
-- nor the slug key, led by (tenant_id, locale), serves (tenant_id, course_id).
CREATE INDEX ix_course_translations_tenant_id_course_id
    ON course_translations (tenant_id, course_id);
```

It then declares `ENABLE` + `FORCE ROW LEVEL SECURITY` and the same
one-permissive-policy-plus-two-restrictive-guards set as its parent. A satellite with no
policy of its own is unprotected — a check constraint on the parent does not propagate
Row Level Security, and a table holding `title` and `slug` holds the content.

`organization_id` on a satellite carries isolation, never slug uniqueness. It mirrors
the parent through the factory and the independent
[parent-scope trigger](#parent-organization-mirrors); the immutability trigger then
refuses scope changes. Both markers and `IOrganizationScoped` make the ordinary EF
filter sweep reach the satellite even though it has no auditable base class.

For the Education shape implemented in P02d-1, `locale` is the shipped
`LocaleTag`'s canonical spelling in `varchar(35)` (`tr-TR`, `zh-Hans`).
[Localization Standards § Education slug grammar](08-localization.md#education-slug-grammar)
owns the slug grammar; the named checks above enforce its predicate independently of
application validation.

A satellite has its natural primary key and no surrogate `id`, independent audit
timestamps, `row_version` or `deleted_at`. Changes advance the owning root's token and
belong to that root's audit capture. Consequently a draft translation reserves its
slug immediately, and soft-deleting its parent **does not release the slug**. Public
read eligibility must also check the parent; the satellite has no second soft-delete
lifecycle. Phase 05 owns future deletion/release behavior with Phase 04's redirects
and slug registry. `organization_id` is deliberately **absent** from the slug unique
key — see § Constraints and [Localization Standards § Pattern A](08-localization.md).

The foreign key is composite on `tenant_id` for the reason in § Foreign keys between
tenant-owned tables. A composite key that also carried `organization_id` would not work:
the column is nullable, and under the default `MATCH SIMPLE` a foreign key with any null
column is not checked at all — which would silently re-open the cross-tenant reference
hole the composite key exists to close.

### Table classes

Not every table in the tenancy schema is tenant-owned, and applying the template above
to all of them produces a deadlock rather than isolation. Seven classes are
adopted, and every migration states which one its table is. The applied schema
contains all seven after P03-1 Step 3. Step 4 adds contextual Identity tables
under the existing tenant-wide and organization-scoped classes.

| Class | Rule | Tables |
|---|---|---|
| **Tenant-owned, org-scoped** | The full template above: `ENABLE` + `FORCE`, one permissive policy `AND`-ing the tenant term with the organization term, explicit `WITH CHECK`, **and** the two `AS RESTRICTIVE` `UPDATE` / `DELETE` guards | any domain table carrying `organization_id`, plus `tenant_settings` — the only org-scoped table in the Packet 6 set — `event_deliveries` (P02b-3 Step 1), `background_jobs`, `background_job_attempts`, `background_job_recipients` (P02b-4 Step 2), and `audit_log`, which Packet 9 added ([ADR-0044 § 9](../decisions/0044-audit-write-path.md)); P02d-1 Step 2 adds `courses`, `lessons` and both translation tables; P03-1 Step 4 adds `memberships`, `membership_profiles` and `membership_role_assignments` |
| **Tenant-owned, tenant-wide** | The same shape with the organization half of the predicate omitted, and therefore **no** restrictive guards — there is no organization to guard | `organizations`, `tenant_domains`, `tenant_locales`, `tenant_feature_flags`, `platform_entitlement_cache`, `idempotency_keys`, `outbox_messages`, `inbox_messages` (P02b-3 Step 1), `background_job_capacity`, `background_job_reservations` (P02b-4 Step 2), `tenant_content_types`, `tenant_level_taxonomies`, `tenant_level_taxonomy_items`, `customization_generations`, and `audit_config`, which Packet 9 adds ([ADR-0044 Amendment 1](../decisions/0044-audit-write-path.md)); P03-1 Step 4 adds `roles` and `role_permission_grants`; P03-8 Step 1 adds `federation_connections` ([ADR-0099](../decisions/0099-confined-tenant-federation.md)) |
| **Tenant-owned, self-keyed** | Identical, except the tenant term is `id = …` because the row's primary key *is* the tenant id | `tenants` |
| **Platform-scoped** | `ENABLE` + `FORCE`. Enumerate each permitted role, command and non-tenant predicate. Without a matching policy, roles subject to RLS receive default deny. | `platform_host_to_tenant`, `platform_killswitches`, `identity_authority`, [`identity_creation_capacity`](#creation-admission-and-confined-discovery), [`account_closure_finalization_receipts`](#grant-matrix) |
| **Infrastructure control** | `ENABLE` + `FORCE`, no app policy or privilege; enumerated confined bypass control access under ADR-0047 | `background_job_recurrences`, `background_job_occurrences` |
| **Vendor control** | Pinned stock schema with exact confined role grants and metadata guards under ADR-0047; no tenant payload or app access | The twelve Hangfire schema-23 tables; canonical vendor contract below |
| **Global self-identity** | `ENABLE` + `FORCE`, DbContext-parameterized self filter and exact role-qualified policies/guards in the [Identity storage contract](#identity-storage-contract) | `users` (P03-1 Step 3) |

The adopted contextual population adds `memberships`, `membership_profiles` and
`membership_role_assignments` to tenant-owned org-scoped, and `roles` and
`role_permission_grants` to tenant-owned tenant-wide in Step 4. `audit_log` retains
its tenant/org semantics with the [named global branch](#global-central-audit-branch).

**The EF query filter follows the class.** It is the second layer, not a restatement of
the policy: the filter is what a handler's `IQueryable` meets, the policy is what still
drops the other tenants' rows when the filter is missing.

- **Tenant-owned, org-scoped** — `e.TenantId == currentTenantId` **and**
  `e.OrganizationId == null || e.OrganizationId == currentOrgId`, the null arm being the
  tenant-wide row ([ADR-0017](../decisions/0017-tenant-organization-hierarchy.md)).
  This is the implemented narrow form; the Accepted
  [operation witness](#operation-bound-read-authority) adds only the matching
  parameterized tenant-wide read state, with no write-scope widening.
- **Tenant-owned, tenant-wide** — `e.TenantId == currentTenantId`, with no organization
  term, for the same reason the class carries no restrictive guards.
- **Tenant-owned, self-keyed** — `t.Id == currentTenantId`. `tenants` has no `TenantId`
  property, so the filter keys on the primary key exactly as the policy does.
- **Platform-scoped** — **no query filter.** `platform_host_to_tenant` is read in order
  to *determine* the tenant, so a tenant-keyed filter would return zero rows on every
  anonymous request and no host would ever resolve. `PlatformHostMapping` carries a
  `TenantId` property and still takes no filter — the property is not the test, the
  class is. `platform_killswitches` takes none either, and could not: it carries no
  tenant column for a filter to key on.
- **Global self-identity** — the immutable verified authority/subject-key filter
  specified in the [Identity contract](#global-class-and-authority-anchor), never
  a tenant predicate or UserId-only filter.

**A table is platform-scoped only when no tenant predicate can isolate it.**
Host resolution precedes tenant selection. Killswitches have no tenant owner
([ADR-0045 § 5](../decisions/0045-entitlement-and-feature-flag-socket.md)).
The Identity platform group in
[`SchemaTableClasses`](../../backend/tests/LearnStack.Tests.Integration/Database/SchemaTableClasses.cs)
covers the singleton deployment authority, its owner-only creation capacity
and closure finalization receipts. `identity_creation_capacity` forces RLS
with `identity_creation_capacity_owner` restricted to `learnstack_migration`
and no runtime grants. Closure finalization receipts have no app grant or RLS policy.
Only the platform role receives runtime SELECT and INSERT for Finalize
([account closure](#account-closure-storage)). The
[provider ingress relations](#identity-owned-relation-and-grant-classes)
have their own machine and migration-owner grants, outside this group.
Another platform-scoped table requires a decision. ADR-0047
separately accepts the infrastructure-control and vendor-control classes above;
these carry neither tenant content nor general Platform-role access.

`platform_entitlement_cache` does **not** qualify despite its name: `IFeatureFlags`
resolves the tenant from `ITenantContext` and throws `TenantContextMissingException`
when there is none, and it reaches the projection through
`IEntitlementProvider.GetAsync(TenantId)` rather than by reading the table
([ADR-0045 § 2](../decisions/0045-entitlement-and-feature-flag-socket.md)); the
provider's `RefreshAsync` is driven by `PUT /api/internal/tenants/{id}/entitlements`,
which carries the tenant id in its path. Both directions have a tenant, so the table
keeps the tenant-owned template and the application role never holds a table-wide read
of every tenant's plan.

#### `tenants` — self-keyed

`tenants` has no `tenant_id` column; its `id` **is** the tenant id, so the canonical
predicate would reference a column that does not exist. The policy keys on `id`:

```sql
ALTER TABLE tenants ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenants FORCE  ROW LEVEL SECURITY;

CREATE POLICY tenants_isolation ON tenants
    USING      (id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
```

Two consequences are binding:

- **A tenant id is never minted inside a handler.** The registry that owns the `Tenant`
  aggregate assigns it — the Hub in SaaS / Dedicated (`POST /api/internal/tenants`
  carries it), configuration in Self-Hosted, the fixture in a seed — and the
  provisioning transaction sets `app.tenant_id` to that id before the `INSERT`, so
  `WITH CHECK` passes. A handler that generated the id itself could not satisfy its own
  policy. A provisioning path that genuinely cannot supply an id ahead of the write runs
  under `EnterPlatformAdminScope("tenant-provisioning")`; that is the sanctioned escape,
  not a reason to weaken the policy.
- **Enumerating tenants requires explicit privileged authority.** `SELECT … FROM
  tenants` with no `app.tenant_id` returns zero rows. Operator list screens use
  `EnterPlatformAdminScope(reason)`. ADR-0047's confined recurrence router uses
  only its [minimal lifecycle projection](#background-jobs), with no general
  platform job or tenant-selection API. The application role cannot enumerate
  the customer list.

`tenants.slug` is globally unique, and PostgreSQL enforces unique indexes with row
security bypassed, so a duplicate-slug insert reveals that *some* tenant already holds
the slug. That is accepted here because slugs appear in hostnames and are public by
construction.

**Two public hostname columns carry that cost.** The second is `tenant_domains.host`, and for
the same reason stated the other way round: a host resolving to two tenants is
unresolvable no matter who owns it, so global uniqueness is not a convenience but the
constraint the resolver depends on. Its index is **partial** —
`UNIQUE (host) WHERE deleted_at IS NULL` — because a table-wide unique would let a
soft-deleted claim hold a hostname forever, and
[ADR-0036](../decisions/0036-tenant-resolution-trusted-inputs.md) contemplates a
released-then-re-registered domain.

ADR-0072 adds only the authority anchor's permanent `authority_id` and global
User's permanent `(authority_id, subject_key)` binding as identity uniqueness
exceptions. Their [canonical contract](#global-class-and-authority-anchor) is
implemented in Step 3 and never releases a binding through a partial index. Every other
tenant-owned natural key is `UNIQUE (tenant_id, …)`; another exception needs a decision.

#### `audit_log` and `audit_config` — one chain, two classes

`audit_log` is **tenant-owned, org-scoped**. Its ordinary tenant/org predicate
semantics, ENABLE/FORCE, explicit WITH CHECK and restrictive guards remain.
Accepted ADR-0072 adds only the [global identity policy/insertion/evidence
branch](#global-central-audit-branch); it no longer takes the template unmodified.
The reusable tenant template above is unchanged. P03-1 Step 3 installs and
qualifies the exact applied global branch and reciprocal evidence guards.

`audit_config` is **tenant-owned, tenant-wide**. It has no `organization_id` column —
its overrides are keyed `(tenant_id, module, operation)`, and nothing asks a tenant to
classify one organization's operations differently from another's — so it takes the
same shape with the organization half of the predicate omitted and, for the reason that
class gives, no restrictive write guards.
[ADR-0044 § 9](../decisions/0044-audit-write-path.md) put both tables in the org-scoped
class; its Amendment 1 corrects that, and this is the corrected reading.

The reusable class policy and the named Identity exception each have one canonical
owner in this document; neither is copied here.

`audit_log` deliberately omits the template's
`ix_<table>_tenant_id_organization_id`: its readers are tenant-scope, so the arm that
fires is `app.scope = 'tenant'`, which no index serves, and such an index on a
high-volume append-only table is a write cost paid on every row for a predicate arm
nothing shipped takes. The indexes it does carry, and the reasoning, are in
[Audit Subsystem § 7](../architecture/31-audit-subsystem.md).

They ship in a **fourth migration chain**, owned by
`LearnStack.Modules.Audit.Infrastructure`'s `AuditDbContext`, on the pattern Packet 8 set
for Customization.

`audit_log`'s class binds the audit store's own writes. A row whose `organization_id` is
non-null while `app.organization_id` is unset fails `WITH CHECK` — the unset GUC reads as
the empty string, `NULLIF` makes it `NULL`, and the comparison is `NULL`, which is false.
The two standalone writers therefore announce **both** session variables from the draft
as their first statements. The ambient transaction uses the bounded read-mode
sequence in [Security Standards § Tenant Context](11-security.md#tenant-context). Every
`denied` row for an org-scoped resource travels that path.

Two departures from what the rest of this document assumes, each for its own reason:

- **`audit_log` carries no foreign key to `tenants`.** The platform-scope row carries
  `TenantId.PlatformSentinel`, which has no `tenants` row by construction, and a foreign
  key admits no exception — not for `learnstack_platform` and not under `BYPASSRLS`,
  because it is a constraint rather than a policy. Independently: an audit log that
  cascades or restricts on tenant deletion is not an audit log, because the record of
  what happened to a tenant has to outlive the tenant. `audit_config` keeps its FK — it
  is live configuration rather than history, and its rows are meaningless without the
  tenant they configure.
- **`tenants` carries `CONSTRAINT ck_tenants_not_platform_sentinel CHECK (id <>
  '00000000-0000-7000-8000-000000000002')`** — the reserved platform tenant id, exposed
  as `TenantId.PlatformSentinel`
  ([ADR-0044 § 1](../decisions/0044-audit-write-path.md)), and the one tenant id that
  must never name a row in the table every other tenant id names. What the `CHECK` buys
  is that the sentinel never enters the registry: `platform_host_to_tenant` carries
  `fk_platform_host_to_tenant_tenant`, so no host can map to it, no request context
  resolves it, and no tenant-keyed policy matches the rows it owns.

  **The `CHECK` is the backstop, not the control.** A constraint on `tenants` cannot
  stop the sentinel from being *announced* on `app.tenant_id`, and the one announcement
  path that takes a caller-supplied id — `SetProvisioningTenantContextAsync` — passes on
  whatever it is handed. The guards therefore sit where the value enters:
  `SetProvisioningTenantContextAsync` refuses `TenantId.PlatformSentinel` exactly as it
  already refuses `Guid.Empty`, and `Tenant.Create` refuses it in the factory
  ([ADR-0044 Amendment 3](../decisions/0044-audit-write-path.md)). Neither guard stands
  in the way of the writer the sentinel exists for: `WritePlatformScopeAsync` issues
  parameterised SQL on the scope's own platform-role connection and touches neither the
  unit of work nor an aggregate factory.

#### `platform_host_to_tenant` — platform-scoped

`IHostToTenantResolver` reads this table **in order to determine the tenant**. At that
moment `app.tenant_id` is unset, so the tenant-owned template returns zero rows and no
tenant can ever resolve. The answer is not to drop row security — a table without
`ENABLE ROW LEVEL SECURITY` is indistinguishable from one nobody thought about — but to
give the read an explicitly declared key of its own. The resolver announces the host it
is about to resolve, and the policy admits exactly that row.

`host` also carries the **normalization backstop**
[ADR-0036](../decisions/0036-tenant-resolution-trusted-inputs.md) assigns to this
packet. It constrains the *output* of `EffectiveHost.Normalize`, not the
algorithm: the seven-step normalization — IDN mapping, port stripping, trailing-dot
handling, IP-literal rejection — is imperative and PostgreSQL cannot evaluate it in
a `CHECK`. What the database can guarantee is that nothing un-normalized was
inserted by a path that skipped the normalizer:

```sql
CONSTRAINT ck_platform_host_to_tenant_host_normalized CHECK (
    -- The LDH rule, stated positively: every label starts and ends alphanumeric
    -- and may carry hyphens between, labels joined by single dots. Written this
    -- way rather than as a list of prohibitions, because the prohibitions kept
    -- missing cases: measured, a `!~ '[^a-z0-9.-]'` form accepted
    -- `.example.com`, `a..b.com` and `-example.com`, none of which
    -- EffectiveHost.Normalize's own IsLdh gate can produce. Lowercase, no
    -- trailing dot and no embedded port all fall out of the pattern.
    -- `[a-z0-9]+(` rather than `[a-z0-9](`: the second spells `](`, which the CI
    -- link audit greps for as a Markdown link — it does not skip fenced code —
    -- and then fails the meta job on a target named `[a-z0-9-]*[a-z0-9]`.
    host ~ '^[a-z0-9]+([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]+([a-z0-9-]*[a-z0-9])?)*$'
    AND length(host) <= 253
)
```

`EffectiveHost.Normalize` remains the **sole** normalizer; this constraint never
normalizes anything, it only refuses. A row that violates it is a bug in a writer,
not a host to be fixed up.

```sql
ALTER TABLE platform_host_to_tenant ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform_host_to_tenant FORCE  ROW LEVEL SECURITY;

-- READ. Two deliberate branches, neither satisfiable by accident: an unset dotted GUC
-- is the empty string on a pooled connection, NULLIF turns it into NULL, and NULL is
-- false for USING.
--   app.resolving_host — the pre-context single-row lookup by IHostToTenantResolver
--   app.tenant_id      — a tenant listing its own hosts (Studio, canonical URLs)
CREATE POLICY platform_host_to_tenant_read ON platform_host_to_tenant
    FOR SELECT TO learnstack_app
    USING (
        host = NULLIF(current_setting('app.resolving_host', true), '')
        OR tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
    );

-- WRITE is never pre-context: every writer knows its tenant. Hub sync carries it in
-- PUT /api/internal/tenants/{id}/host-mappings; provisioning and Self-Hosted
-- configuration both declare it. Writes therefore stay tenant-keyed.
CREATE POLICY platform_host_to_tenant_insert ON platform_host_to_tenant
    FOR INSERT TO learnstack_app
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

CREATE POLICY platform_host_to_tenant_update ON platform_host_to_tenant
    FOR UPDATE TO learnstack_app
    USING      (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

CREATE POLICY platform_host_to_tenant_delete ON platform_host_to_tenant
    FOR DELETE TO learnstack_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
```

A wide `SELECT` policy does **not** widen `UPDATE` or `DELETE`. PostgreSQL applies the
command's own policies in addition to the `SELECT` policy, and a row must satisfy both.
A session that can see another tenant's host through `app.resolving_host` still cannot
repoint it: the `UPDATE` reports `UPDATE 0`, and an `INSERT` naming a foreign tenant
raises `new row violates row-level security policy`.

**`app.resolving_host` must be set inside an explicit transaction.** `SET LOCAL` outside
a transaction block emits `WARNING: SET LOCAL can only be used in transaction blocks`
and has no effect, and a session-level `set_config(…, false)` would survive on a pooled
connection into the next request. `CachedHostToTenantResolver` therefore opens a short
read-only transaction on a cache miss, issues
`SELECT set_config('app.resolving_host', @host, true)`, runs the single-row `SELECT`,
and commits. It must be the **function** form: `SET` takes no bind parameter —
`SET LOCAL app.resolving_host = $1` is a syntax error, measured — and interpolating
the host into a `SET` on the anonymous page-load path would be an injection site.
`set_config`'s third argument `true` is what makes it transaction-local, exactly as
`SET LOCAL` is. The failure mode of forgetting it is an empty
result and a 404 — never a wider read.

Because these policies are role-qualified `TO learnstack_app`, **no policy applies to
the owner**, so under `FORCE` every access by `learnstack_migration` to this table is
denied. Rows arrive through `learnstack_app` under tenant context (Hub sync, tenant
provisioning, Self-Hosted configuration, dev seed) or through `learnstack_platform`.
This does not generalise: the canonical tenant-owned policy carries no `TO` clause, so
it applies to the owner as well, and per-tenant data migrations under
`SET LOCAL app.tenant_id` work as § Data Migrations describes.

Rejected alternative, recorded so it is not re-derived: a `SECURITY DEFINER` function
fronting the lookup would be tighter still — `learnstack_app` would hold `EXECUTE` and
no table privilege at all — but the function needs an owner that bypasses row security,
and that would require a separately authorized database role. Additional roles
require an ADR ([ADR-0003](../decisions/0003-tenant-isolation-defense-in-depth.md)).
ADR-0097's fifth role has no bypass and only provider-intake authority; it does
not alter this host-resolution decision.

`tenant_domains` is a different table and stays tenant-owned: it holds the tenant's own
domain lifecycle and verification state, read and written under tenant context.
`platform_host_to_tenant` holds the resolution index, read before any context exists.
The two differ in *when* they are read, which is exactly why they cannot share one rule.

#### `platform_killswitches` — platform-scoped

A killswitch is one platform-wide switch per key, and it is not tenant data:
`key varchar(150) PRIMARY KEY`, `is_enabled boolean NOT NULL`, `reason text NULL`,
`toggled_at timestamptz NOT NULL`, `toggled_by uuid NULL` — no `tenant_id` and no
foreign key. It ships in the **Tenancy** migration chain
([ADR-0045 § 5](../decisions/0045-entitlement-and-feature-flag-socket.md)).

The cap on `key` is the migration's, on the precedent `platform_entitlement_cache` set:
an unbounded primary key is an unbounded index, and 150 characters holds any
`{module}.{capability}` key the registry declares. Bare `text` is what this section first
declared and is the bound it did not carry.

The table exists because the alternative cannot be written at all. A killswitch held in
`tenant_feature_flags` "for the sentinel platform tenant" fails
`fk_tenant_feature_flags_tenant REFERENCES tenants (id)`, since the sentinel has no
`tenants` row by the `CHECK` above — and a foreign key is a constraint, so no role and
no `BYPASSRLS` attribute moves it.

Policies are role-qualified in the same shape as `platform_host_to_tenant`'s, with the
read widened rather than keyed:

```sql
ALTER TABLE platform_killswitches ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform_killswitches FORCE  ROW LEVEL SECURITY;

-- READ is unconditional, and that is the point: the switch is global by construction,
-- so hiding it from the role that has to honour it would only fail open.
CREATE POLICY platform_killswitches_read ON platform_killswitches
    FOR SELECT TO learnstack_app
    USING (true);

-- No write policy for learnstack_app, and no write privilege either — see the matrix
-- below. Every toggle runs as learnstack_platform inside the admission-gated platform
-- scope, which is what gives tenancy.killswitch.toggle a MUST-class audit row that names
-- the operator. Its one writer shipped with P03-9 Step 1 — see below.
```

`USING (true)` widens nothing: there is no tenant term to widen, and the `GRANT` is what
bounds the role instead — `learnstack_app` holds `SELECT` and nothing else, so the read
policy is the only policy it can exercise. The owner is denied by the same mechanism as
on `platform_host_to_tenant`: the policy names `learnstack_app`, so under `FORCE` none
applies to `learnstack_migration`.

**This is the first table for which "no tenant context ⇒ zero rows" is deliberately
false**, and the shipped whole-schema sweep has to be taught the difference.
`platform_host_to_tenant` satisfies that property without being asked to — both arms
of its read are `NULL` when nothing is announced — so
`Unsetting_tenant_context_returns_zero_rows_through_RLS` has swept every ordinary
table in `public` with no exception at all, which is what makes it worth having. The
first killswitch row turns it red for correct behaviour. It is taught the distinction
**without** a name-based inclusion list: it keeps enumerating the catalogue, and what
changes is the expectation — every table it finds answers zero except the one declared
exception, and a second assertion pins the set of `public` policies whose predicate is
`true` to exactly that exception. A sweep over a hand-written list of names fails open,
which is how a second permissive policy on `outbox_messages` once passed the whole
suite. The positive half is worth asserting too, because nothing asserts it today: with
no context, `learnstack_app` reads **all** of `platform_killswitches`, which is what
`USING (true)` exists to guarantee.

**Packet 9 shipped the table and the read path, and no writer.** The reason is
reachability rather than scheduling: every toggle runs inside the platform scope, and no
Platform gate existed. P03-9 Step 1 ships the writer, a service entered with an operator
admission for `platform.killswitch.write`
([ADR-0101 § 13](../decisions/0101-platform-operator-authority.md),
[ADR-0045 Amendment 5](../decisions/0045-entitlement-and-feature-flag-socket.md)); an
architecture rule confines the table's write verbs to it. The `learnstack_platform`
write grant in the matrix below is that writer's.

The overlay is read through the L1 cache and invalidated on toggle, so the table itself
is touched on a cache miss rather than on every request
([Feature Flags § Killswitch Pattern](../architecture/21-feature-flags.md)).

### Database roles

The original four roles retain separate login credentials and connection strings.
[ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md)
adds only the [confined fifth machine role](#provider-event-intake-storage), and
[ADR-0104](../decisions/0104-controlled-issuer-rebind.md) adds only the
[confined sixth rebind role](#controlled-issuer-rebind-storage); the role model remains
closed.

| Role | Connection string | Present in | Used by | RLS posture |
|------|---|---|---------|-------------|
| `learnstack_migration` | `ConnectionStrings:Migration` | the deploy job / `make migrate` only — **never** in API or worker runtime configuration | `dotnet ef database update`; **owns** every table | `NOBYPASSRLS`; `FORCE ROW LEVEL SECURITY` denies ownership any bypass |
| `learnstack_app` | `ConnectionStrings:Default` | API host, worker host | every request-path and job-path `DbContext` | `NOBYPASSRLS` |
| `learnstack_platform` | `ConnectionStrings:PlatformAdmin` | API host, worker host | `EnterPlatformAdminScope(reason)` and nothing else | `BYPASSRLS` |
| `learnstack_outbox_admin` | `ConnectionStrings:OutboxDispatcher` | API host only; never Seeder or web | confined dispatcher infrastructure only | `BYPASSRLS` |
| `learnstack_identity_ingress` | `ConnectionStrings:IdentityIngress` | API provider-ingress lane only | fixed minimized intake/claim/retire and scan/problem progress; no business/Audit/outbox grants | `NOINHERIT`, `NOBYPASSRLS` |
| `learnstack_identity_rebind` | `ConnectionStrings:IdentityRebind` | the offline rebind tool's environment only — **never** an API, worker, seeder or web host | `UPDATE (issuer)` on `identity_authority`, four `users` columns read, two audit rows inserted | `NOINHERIT`, `NOBYPASSRLS` |

Migration **credentials** remain deploy-only. The
[confined owner functions](#confined-owner-functions) allow specific runtime
operations to execute under owner rights on the caller's transaction. Enforce
the exact owner, policy, guard, body, privilege and caller restrictions for
each function in the [applied census](#applied-census-and-qualification).

**Passwords arrive from the environment, through `\getenv`.** The four
`:'name'` placeholders below are **psql client variables**, and the
`docker-entrypoint-initdb.d` runner binds none of them: measured, the script as
it stood failed on its first statement with `syntax error at or near ":"`.
`\getenv` reads each one from the container environment.
[Infrastructure Standards § Local Infrastructure](12-infrastructure.md) requires
every credential to be `${VAR:-fallback}` in compose with a matching row in
`.env.example`, and Packet 6 shipped both: the four `LEARNSTACK_*_PW` rows in
`.env.example` and the matching entries on the `postgres` service in `dev.yml`.
`e2e.yml` needs none — it overlays `dev.yml` and overrides only `volumes:`, so
the `environment:` block is inherited.

**The shipped script is `infra/compose/postgres-init/02-create-roles.sql` and it
is idempotent**, which the fence below is not: `CREATE ROLE` has no
`IF NOT EXISTS`, so each statement is generated by
`SELECT format(…) WHERE NOT EXISTS (SELECT FROM pg_roles …) \gexec`. The fence
states the *model* — which roles, which attributes, which grants; the script is
the executable form.

**Idempotent is not the same as convergent, and the script is both.** The
`\gexec` creates fire only when a role is absent; the `ALTER ROLE` block that
follows runs unconditionally, re-asserting each password and each of
`NOBYPASSRLS` / `NOSUPERUSER` / `NOCREATEDB` / `NOCREATEROLE` / `NOREPLICATION`,
and then revoking every role membership the four roles hold. That is what makes
re-applying the file the documented recovery path for a drifted password, an
out-of-band `SUPERUSER`, or a `GRANT learnstack_platform TO learnstack_app` —
the last of which leaves `learnstack_app`'s own attributes reading correctly and
still puts every policy in the database one `SET ROLE` away from inert.
`TheRolesScriptIsIdempotent` proves a re-run does not error;
`TheRolesScriptTakesBackAnEscalatedAttribute` and
`TheRolesScriptRevokesAnEscalatedMembership` prove it converges. It also revokes `CONNECT, TEMPORARY` from `PUBLIC` before granting, which
the fence omits and without which the grants add nothing: measured,
`learnstack_app` could otherwise connect to every database in the cluster. Measured, it works under the entrypoint's `ON_ERROR_STOP=1`, and
an **unset** variable leaves the placeholder unbound and aborts init rather than
creating a passwordless superuser-adjacent role — failing loud is the point.

Among the login roles only the migration owner receives `TEMPORARY` for the transaction-local
Role and Tenant creation receipts. The bootstrap revokes that privilege
from the runtime roles. Before upgrading an existing database, reapply
the role script as its administrator with the deployment's current role
configuration. The creation migrations refuse a missing owner grant.
[ADR-0073](../decisions/0073-scoped-membership-and-identity-data-foundation.md)
and [ADR-0042](../decisions/0042-tenant-provisioning-cross-aggregate-transaction.md) retain their
original creation boundaries.

The shipped script also creates the two confined roles after the four, with the same
shape and `NOINHERIT NOBYPASSRLS` (`ingress_pw` and `rebind_pw`), converges their
attributes, revokes every membership either holds or is granted, and adds both to the
`CONNECT` and schema `USAGE` grants. A missing password variable aborts initdb for them
as for the others. `DatabaseRoleTests` proves both log in, hold the declared attributes
and are taken back from an escalation. The fence below is the abridged baseline.

```sql
-- One-time provisioning, run once per database before the first migration. Ships as
-- infra/compose/postgres-init/02-create-roles.sql in Phase 02a Packet 6.
\getenv migration_pw LEARNSTACK_MIGRATION_PW
\getenv app_pw       LEARNSTACK_APP_PW
\getenv platform_pw  LEARNSTACK_PLATFORM_PW
\getenv outbox_pw    LEARNSTACK_OUTBOX_PW

CREATE ROLE learnstack_migration    LOGIN PASSWORD :'migration_pw' NOBYPASSRLS;
CREATE ROLE learnstack_app          LOGIN PASSWORD :'app_pw'       NOBYPASSRLS;
CREATE ROLE learnstack_platform     LOGIN PASSWORD :'platform_pw'  BYPASSRLS;
CREATE ROLE learnstack_outbox_admin LOGIN PASSWORD :'outbox_pw'    BYPASSRLS;

-- :"db" quotes as an identifier, not a literal: the database name is POSTGRES_DB,
-- which .env.example may override, so hardcoding `learnstack` grants CONNECT on a
-- database that need not exist.
\getenv db POSTGRES_DB
GRANT CONNECT ON DATABASE :"db"
    TO learnstack_migration, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT TEMPORARY ON DATABASE :"db" TO learnstack_migration;

-- Since PostgreSQL 15 the public schema no longer grants CREATE to PUBLIC, and the
-- schema is owned by pg_database_owner. Without the CREATE grant below the first
-- migration fails with "permission denied for schema public" — and the tempting fix
-- (make the migration role a superuser or the database owner) reinstates exactly the
-- ownership arrangement FORCE ROW LEVEL SECURITY exists to defeat.
REVOKE ALL   ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO learnstack_migration;
GRANT USAGE         ON SCHEMA public
    TO learnstack_app, learnstack_platform, learnstack_outbox_admin;

-- Per-table grants are written in the migration that creates the table; see the matrix
-- below. There is deliberately no ALTER DEFAULT PRIVILEGES. No grant on a specific
-- table belongs in THIS script: it runs at initdb time, before any table exists, and
-- under ON_ERROR_STOP=1 one `relation "…" does not exist` aborts the whole init and
-- the container never becomes healthy. This fence previously ended with a grant on
-- `courses` before its owning migration; measured, it does exactly that.
```

Migrations connect **as** `learnstack_migration`, so every table it creates is already
owned by it — no `ALTER TABLE … OWNER TO` is needed, and seeing one in a migration is a
sign the migration is running as the wrong role. The connection string `dotnet ef` uses
and the one the application uses at runtime are **different roles**, and must not be
unified in any environment, local development included: one shared role makes the runtime
role the table owner, which is the arrangement `FORCE ROW LEVEL SECURITY` exists to
defeat, and every isolation test would then pass against inert policies.

`BYPASSRLS` bypasses **policies, not `GRANT`s**: a role holding the attribute with no
table privilege gets `permission denied for table`. Grant scope is therefore the only
thing that actually bounds the two bypass roles, and the matrix below is the whole of
that bound.

#### GRANT matrix

`—` means no privilege. `learnstack_migration` owns every table, which carries all
privileges implicitly. The matrix records current applied grants. Global
[Identity grants/functions](#global-owners-and-privileges) are implemented in
Step 3; contextual Membership/Role grants are implemented in Step 4.

| Table | `learnstack_app` | `learnstack_platform` | `learnstack_outbox_admin` |
|---|---|---|---|
| `identity_authority` | `SELECT` | — | — |
| `users` | `SELECT` and only the [initial INSERT columns](#global-owners-and-privileges); no UPDATE/DELETE/TRUNCATE | `SELECT` of `id`, `status`, `provider_subject` and `subject_key`; `UPDATE` of `status` and `provider_subject`, which the [closure's trigger exception](#the-users-trigger-exception) admits for two transitions only | — |
| `memberships` | `SELECT, INSERT, UPDATE`; no DELETE/TRUNCATE | `SELECT` of `id`, `tenant_id`, `organization_id`, `user_id`, `status` and `deleted_at` only ([closure participants](#the-platform-grants)) | — |
| `membership_profiles` | `SELECT, INSERT, UPDATE`; no DELETE/TRUNCATE | — | — |
| `membership_role_assignments` | `SELECT, INSERT, DELETE`; no UPDATE/TRUNCATE | `SELECT` of `tenant_id`, `membership_id` and `role_id` only ([last-administrator read](#the-platform-grants)) | — |
| `roles` | `SELECT, INSERT, UPDATE`; no DELETE/TRUNCATE | `SELECT` of `id`, `tenant_id`, `built_in_key`, `permission_scope`, `deleted_at` and `deleted_by` only ([last-administrator read](#the-platform-grants)) | — |
| `role_permission_grants` | `SELECT, INSERT, DELETE`; no UPDATE/TRUNCATE | `SELECT` of `tenant_id`, `role_id`, `permission_scope` and `permission_key` only ([last-administrator read](#the-platform-grants)) | — |
| `federation_connections` | `SELECT, INSERT, UPDATE`; no DELETE/TRUNCATE, because the row ends as a tombstone | `SELECT` of `id`, `tenant_id`, `state` and `deleted_at` only ([ADR-0099](../decisions/0099-confined-tenant-federation.md) Amendment 11); exact [projection grant](#federation-operator-projection) | — |
| `data_subject_requests` | `SELECT, INSERT`; `UPDATE` of the status, `row_version`, progress, result, refusal, failure, completion and update-stamp columns; no DELETE | `SELECT` of sixteen closed columns, no requester or actor stamp; `UPDATE` of status, `row_version`, `completed_at`, `result` and `last_refusal`, which the guard's [platform arm](#data-request-operator-storage) admits for the erasure's completion and the [closure's arrows](#the-request-guards-closure-arrows) only | — |
| `data_export_artifacts` | `SELECT, INSERT`; `UPDATE` of status, `purged_at`, `row_version` and the update stamps | `SELECT` of `id`, `tenant_id`, `request_id`, `status` and `expires_at` only ([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) § 8) | — |
| `data_export_tickets` | `SELECT, INSERT`; `UPDATE (consumed_at)` | — | — |
| `data_export_chunks` | `SELECT, INSERT, DELETE` | — | — |
| `account_closure_finalization_receipts` | — | `SELECT, INSERT` only. Finalize writes the bounded group list with its result and uses that receipt for repeats. Forced RLS uses PostgreSQL's default deny for roles subject to row policies. | — |
| `tenants` | `SELECT, INSERT, UPDATE` | `SELECT, INSERT, UPDATE, DELETE` | Lifecycle-column `SELECT` only; exact [projection grant](#job-lifecycle-projection) |
| `organizations` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT, INSERT, UPDATE, DELETE` | Lifecycle-column `SELECT` only; exact [projection grant](#job-lifecycle-projection) |
| `tenant_domains` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `tenant_locales` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `tenant_settings` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `tenant_feature_flags` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT, INSERT, UPDATE, DELETE` | — |
| `platform_entitlement_cache` | `SELECT, INSERT, UPDATE` | `SELECT, DELETE` | — |
| `platform_host_to_tenant` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT, INSERT, UPDATE, DELETE` | — |
| `platform_killswitches` | `SELECT` | `SELECT, INSERT, UPDATE, DELETE` | — |
| `idempotency_keys` | `SELECT, INSERT, UPDATE` | `SELECT, DELETE` | — |
| `inbox_messages` | `SELECT`, `INSERT (tenant_id, subscription_id, event_id)` | — | — |
| `event_deliveries` | `SELECT`, acceptance-column `INSERT`, `UPDATE (processed_at)`; exact lists [below](#inbox) | inspection-metadata column `SELECT` ([ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md)) | routing/status-column `SELECT`, scheduling/status-column `UPDATE`; exact lists [below](#inbox) |
| `outbox_messages` | `SELECT, INSERT` | `DELETE`, and `SELECT` of twelve inspection-metadata columns only ([ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md); the earlier table-wide `SELECT` is revoked) | `SELECT`, `UPDATE (processed_at, attempts, last_error, available_after, locked_by, locked_until, terminal_reason, dead_lettered_at)` (P02b-2 Step 1) |
| `background_jobs` | RLS `SELECT`; envelope `INSERT`, admission/checkpoint `UPDATE` | 27 metadata columns `SELECT`, no parameter, plan, trace, causal or capability column | Routing/status `SELECT, UPDATE` |
| `background_job_attempts` | RLS `SELECT`; receipt `INSERT`, evidence `UPDATE` | — | Enumerated metadata `SELECT`, excluding outcome DTO |
| `background_job_capacity` | RLS `SELECT, INSERT`; immutable-column `UPDATE` for row locking | — | `SELECT` |
| `background_job_reservations` | RLS `SELECT, INSERT`; positive-evidence release `UPDATE` | `SELECT` of every column, for occupancy | `SELECT` |
| `background_job_recurrences` | — | — | Manifest `INSERT`, control `SELECT, UPDATE` |
| `background_job_occurrences` | — | — | Slot `INSERT`, control `SELECT, UPDATE` |
| `background_job_recipients` | RLS `SELECT`; child receipt `UPDATE` | — | Route `INSERT`, routing `SELECT, UPDATE` |
| `job`, `jobqueue`, `server`, `lock`, `set`, `hash`, `list`, `aggregatedcounter` | — | — | `SELECT, DELETE`; exact stock-column `INSERT, UPDATE` [below](#p02b-4-stock-hangfire-control-storage) |
| `jobparameter` | — | — | `SELECT`; exact stock-column `INSERT, UPDATE` |
| `state` | — | — | `SELECT`; exact stock-column `INSERT` |
| `counter` | — | — | `SELECT, DELETE`; exact stock-column `INSERT` |
| `schema` | — | — | `SELECT` for schema-23 verification |
| `tenant_content_types` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `tenant_level_taxonomies` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `tenant_level_taxonomy_items` | `SELECT, INSERT, UPDATE, DELETE` | `SELECT` | — |
| `customization_generations` | `SELECT, INSERT, UPDATE` | `SELECT` | — |
| `audit_log` | `SELECT, INSERT` | `SELECT, INSERT, DELETE`, `UPDATE (actor_email, ip_address, user_agent, before_state, after_state, changes)` | `INSERT` only (P02b-2 Step 1) |
| `audit_config` | `SELECT` | `SELECT` | — |
| `courses` | `SELECT, INSERT, UPDATE` | `SELECT` | — |
| `lessons` | `SELECT, INSERT, UPDATE` | `SELECT` | — |
| `course_translations` | `SELECT, INSERT` | `SELECT` | — |
| `lesson_translations` | `SELECT, INSERT` | `SELECT` | — |

ADR-0046 accepts the two P02b-2 cells above. Step 1 implements their migrations
and exact-grant proofs; both independent review rounds are complete in the
[delivery record](../roadmap/phase-02b-delivery-log.md#p02b-2-step-1--decision-schema-and-confined-composition-2026-10-12).
Outbox status grants land in the Platform chain. The audit
INSERT grant lands in a new Audit-chain migration after `audit_log` exists, never
in initdb. No audit SELECT/UPDATE/DELETE, business access or role membership is
added. P02b-3 Step 1 implements the exact [Inbox/ledger grants](#inbox). The bypass
scheduler has no payload or causal-envelope SELECT and no business-completion
UPDATE; `learnstack_app` holds RLS-protected acceptance/completion permissions.
Neither store grants access to `learnstack_platform` or `PUBLIC`.

The four Education grants are **implemented in P02d-1 Step 2** and checked against
the applied schema. Root UPDATE supports publication and concurrency;
satellite UPDATE/DELETE and root DELETE have no Phase 02d command and are not
pre-granted. Their later introduction requires the owning command's decision and
coverage. No Education privilege is granted to `PUBLIC` or the outbox role.

The [subject export projection](#subject-export-projection-and-hold-ordering)
has a separate non-login role. Its only public relation grant is
column-level SELECT on `audit_log` for `id`, `timestamp`, `tenant_id`,
`organization_id`, `actor_user_id`, `module`, `operation`, `operation_type`,
`operation_class`, `entity_type`, `entity_id`, `outcome`, `ip_address`,
`user_agent`, `before_state`, `after_state`, `changes`, `metadata` and
`identity_creation_subject_key`. It cannot alter these rows. Its only
private table grant is SELECT on `audit_export_private.signing_keys`.
The projected key is a stored derivative of immutable creation evidence.
Its inputs remain under the append-only guard. Before-update comparison
excludes the generated value because PostgreSQL has yet to compute it.

**`audit_log`'s `UPDATE` is column-restricted, and the column list is the control.**
`learnstack_platform` may rewrite only the six columns a GDPR erasure touches —
`actor_email`, `ip_address`, `user_agent`, `before_state`, `after_state`, `changes`;
`outbox_messages`' dispatcher grant is the existing precedent for the form. Append-only
then holds in three layers, each stopping a different actor, measured on PostgreSQL
18.6: `learnstack_app` by the **absent privilege** (`42501`); a `learnstack_platform`
`UPDATE` touching any other column by the **column-level `GRANT`**, before the trigger
runs; and the table **owner** — which no grant bounds, because ownership carries every
privilege implicitly, and which `FORCE ROW LEVEL SECURITY` does subject to the table's
own policies, though a migration session satisfies them by announcing the row's tenant —
only by the `audit_log_append_only_guard` trigger. The trigger is not redundant with the
grant: it is the layer that still binds `learnstack_migration` once that session has a
tenant to announce ([ADR-0044 § 9](../decisions/0044-audit-write-path.md)).

Five things the matrix cannot express, and one it must not be asked to:

- **A `GRANT` names a role, not a code path.** "Reserved to the provisioning path" is
  not something PostgreSQL can enforce — every handler in the API process runs as the
  same role, so `learnstack_app` holding `INSERT` on `tenants` means any handler may
  insert a `tenants` row *that satisfies the policy*. Code-path confinement is a
  separate layer, carried by `Modules_Do_Not_Read_Entitlement_Cache_Directly`,
  `LearnStack_OutboxAdmin_Role_OnlyUsedBy_OutboxProcessor` and
  `Platform_DataSource_Resolved_Only_By_PlatformAdminScope`. State the two separately;
  conflating them produces a sentence that reads like a control and is not one.
- **No `ALTER DEFAULT PRIVILEGES` grants exist.** Every table's grants are written in
  the migration that creates it. A new table nobody granted fails loudly with
  `permission denied` instead of silently inheriting DML — and can never silently widen
  a `BYPASSRLS` role.
- **No privilege is ever granted to `PUBLIC`.** A single `GRANT … TO PUBLIC` would
  un-bound both bypass roles at once, because grant scope is the only thing bounding
  them.
- **Sequences.** A table with a generated integer key uses
  `bigint GENERATED BY DEFAULT AS IDENTITY`, not `bigserial`. An identity column's
  sequence needs no privilege of its own; a `bigserial` column's does, and forgetting
  `GRANT USAGE ON SEQUENCE` surfaces as `permission denied for sequence …` on the first
  insert.
- **Tenant hard-deprovisioning is not in the matrix** because no phase owns it yet. When
  it lands it will need `DELETE` for `learnstack_platform` across every tenant-owned
  table; that is a deliberate widening of a `BYPASSRLS` role and is recorded in the ADR
  that introduces it, not slipped into a migration.
- **`audit_config` has no writer in the matrix**, and that is deliberate rather than an
  omission. Packet 9 creates the table and both runtime roles hold `SELECT`, so the only
  role that can insert a row is the owner and the table is empty until a tenant authors
  one. The editor that authors it lands with the Studio tenant-settings screens in
  [Phase 06](../roadmap/phase-06-renderer-admin-studio.md) with the
  [audit permissions](../modules/audit/permissions.md) registered on the shared
  Phase 03 registry. The Phase 06 migration grants `INSERT, UPDATE, DELETE`
  to `learnstack_app` alongside the corresponding commands. Packet 9's
  override test seeds the row as the migration role.

#### How `EnterPlatformAdminScope(reason)` reaches `learnstack_platform`

**By a second connection, not by `SET ROLE`.** `learnstack_app` is **not** a member of
`learnstack_platform`; no `GRANT learnstack_platform TO learnstack_app` exists. The
composition root registers a keyed `PrivilegedDataSource` facade from
`ConnectionStrings:PlatformAdmin`; its only sanctioned consumer is
`LearnStack.Infrastructure.MultiTenancy.PlatformAdminScope`. The facade owns the
separately credentialed lazy Npgsql pool without exposing it. Every synchronous or
asynchronous acquisition checks the independent ordinary-job ceiling before pool
creation or reuse, under
[ADR-0047](../decisions/0047-transactional-background-job-runtime.md).
`IPlatformAdminScope.EnterAsync(admission, …)` takes the `PlatformAdmission` the
operator gate minted (there is no caller-supplied reason), opens a **connection and a
transaction** on that guarded source and returns an `IAsyncDisposable` facade over both,
which exposes neither; disposing without committing rolls back. Module code cannot
resolve the data source; `Platform_DataSource_Resolved_Only_By_PlatformAdminScope`
enforces that.

An earlier wording here — and in the glossary — said the scope opens "a DI scope whose
`DbContext` is built on that data source". A connection is what shipped, for a reason
worth keeping: every module `DbContext` is bound to `IUnitOfWork.Connection`, which comes
from the application data source the composition root guards by name to be
`learnstack_app`, so a DI-resolved context on the platform source cannot be built without
reopening that guard. Nothing is foreclosed — EF can be constructed on the handle's
connection by whoever needs it — and ADR-0003, which is the Accepted authority, says only
"a second connection".

`SET ROLE` is rejected on three grounds:

1. **Membership is a standing capability.** Once `learnstack_app` is a member of
   `learnstack_platform`, any code path that reaches raw SQL can execute
   `SET ROLE learnstack_platform` and acquire `BYPASSRLS` — the same session reads zero
   rows as `learnstack_app` and every tenant's rows after the switch. The four-role
   separation would then be a naming convention, not a boundary.
2. **A plain `SET ROLE` survives `COMMIT`.** PgBouncer runs `server_reset_query`
   (`DISCARD ALL`) only in session pooling unless `server_reset_query_always = 1`, and
   LearnStack runs **transaction** pooling, so a leaked `SET ROLE` persists on the pooled
   server connection and the next tenant's request runs with `BYPASSRLS`.
   `SET LOCAL ROLE` does reset at commit, but it makes correctness depend on remembering
   `LOCAL` on the one statement whose omission is an unbounded cross-tenant read.
3. **Per-role settings do not follow `SET ROLE`.** `ALTER ROLE … SET statement_timeout`
   is applied at login from the authenticated role: a session that logs in as
   `learnstack_app` keeps that role's value after `SET ROLE learnstack_platform`, while a
   fresh login as `learnstack_platform` gets the platform value. The per-role
   `statement_timeout` split and the per-role pool separation that
   [Phase 11](../roadmap/phase-11-production-hardening.md) builds are only implementable
   when each role logs in for itself.

The residual risk is that the platform credential exists in the API process's
configuration. It is mitigated by resolving it only through `PlatformAdminScope`; by a
separate secret path (`learnstack/{deployment}/platform/db-password`) that a deployment
needing no platform admin simply does not provision, in which case
`EnterPlatformAdminScope` throws **on entry** — on the first call, naming the missing
`ConnectionStrings:PlatformAdmin`, so a host that never enters the scope still boots,
every test fixture included — rather than degrading to `learnstack_app`; and, **since
[Packet 9](../roadmap/phase-02a-kernel-tenancy.md)**, by an audit row written on the
scope's own connection before the operation runs, in a transaction of its own that
**commits before** the transaction the caller works in begins — so an operation that later
fails, throws or is abandoned is still recorded. (The row first rode the caller's
transaction, where rolling the work back erased the only record that the access had
happened.) An entry whose row cannot be written, or whose slug the catalogue does not
declare, is **refused**: no transaction is handed out for it. The `Warning` line the scope has carried
since Packet 7 stays beside the row, now carrying the row's id — the row is the durable
record, the line is the real-time signal. That row is written as
`learnstack_platform`, through `IAuditStore`'s fourth write method
`WritePlatformScopeAsync` ([ADR-0044 § 10](../decisions/0044-audit-write-path.md)), and
carries `TenantId.PlatformSentinel` — see § `audit_log` and `audit_config` above —
because a cross-tenant operation has no tenant of its own and `audit_log` is itself
tenant-owned.

Use the [mandatory isolation-test role](06-testing.md#tenant-isolation-tests)
when verifying these policies.

## Audit Columns

Mutable tenant-owned aggregates include:

- `created_at timestamptz NOT NULL`
- `created_by uuid NOT NULL`
- `updated_at timestamptz NULL` — null until the first update
- `updated_by uuid NULL`
- `deleted_at timestamptz NULL`
- `deleted_by uuid NULL`

All six, on every table whose entity derives from `AuditableEntity<TId>`. The
`deleted_*` pair used to be listed as a soft-delete opt-in and is not one:
`AuditableEntity<TId>` implements `ISoftDelete` unconditionally, so EF maps both
columns on every such table whether the aggregate is ever soft-deleted or not.
What is opt-in is the **query filter** — see § Soft Delete.

The `updated_*` pair used to be `NOT NULL`, which no insert could satisfy:
`MarkCreated` stamps `created_*` only, so a freshly created row has no updater and
the constraint would reject it. A row that has never been changed genuinely has
none; order by `coalesce(updated_at, created_at)` where "last touched" is
wanted.

These are populated by `AuditableEntity.MarkCreated` / `MarkUpdated` /
`SoftDelete`, which aggregate methods call with the `IClock` they already
inject. **Not by an EF interceptor.** The only sanctioned `SaveChanges`
interceptor is `AuditChangeTrackerInterceptor`, and per
[ADR-0033](../decisions/0033-audit-durability-model.md) it captures a snapshot
and writes nothing — an interceptor that also stamped audit columns would be
writing on a path that ADR deliberately keeps read-only.

## Concurrency

`row_version bigint`, CLR `long`, on every entity implementing
`IOptimisticConcurrency`. Configure it with exactly these three calls
([ADR-0039 Amendment 2](../decisions/0039-optimistic-concurrency-token.md)):

```csharp
builder.Property(x => x.Version)
    .HasColumnName("row_version")
    .HasDefaultValue(0L)        // the DEFAULT 0 this template declares
    .IsConcurrencyToken()       // the token
    .ValueGeneratedNever();     // undo HasDefaultValue's OnAdd side effect
```

`HasDefaultValue` sets `ValueGenerated = OnAdd` as a side effect, so
`IsConcurrencyToken()` on its own is only correct on a column with no default —
which is not the column this standard declares.
`Aggregates_With_Optimistic_Concurrency_Map_RowVersion` asserts
`ValueGenerated == Never`, so the two-call form fails it.

Neither `.ValueGeneratedOnAddOrUpdate()` nor `IsRowVersion()` may be added, and
they are the same mistake: on a `long` property they produce byte-identical
property metadata — `ValueGenerated.OnAddOrUpdate` with
`BeforeSave`/`AfterSave` = `Ignore` — and EF then **omits the column from the
`UPDATE` statement entirely**. Measured on EF Core 10 + Npgsql 10 against
PostgreSQL 18.4, on a table declared exactly as the template declares it:

| Configuration | Emitted SQL | Persisted `row_version` |
|---|---|---|
| `IsConcurrencyToken().ValueGeneratedOnAddOrUpdate()` | `UPDATE widgets SET name = @p0` | `0` |
| `IsRowVersion()` | `UPDATE widgets SET name = @p0` | `0` |
| `IsConcurrencyToken()` | `UPDATE widgets SET name = @p0, row_version = @p1` | `1` |

Those two forms tell EF the **database** generates the value. Nothing here does:
the column's only `DEFAULT` is `0`, there is no trigger and no
`GENERATED ALWAYS`. So the token never leaves `0`, every `If-Match` compares
equal, and optimistic concurrency silently never fires — a lost update succeeds
and reports success. `IsConcurrencyToken()` alone leaves the write behaviours at
`Save`, which is what puts the incremented value in the `SET` list.

The value is incremented inside `AuditableEntity`, by the same primitive that
stamps `UpdatedAt` / `UpdatedBy`, so an audited mutation is a versioned
mutation. `SoftDelete` routes through that primitive too; stamping the fields
itself would leave a soft delete un-versioned, and a client holding the
pre-delete ETag would still satisfy `If-Match` on the row it deleted.

Education's plain translation satellites have no independent token. `AddTranslation`
advances the owning `Course` or `Lesson` token in the same save as the new member.
[EducationPersistenceTests](../../backend/tests/LearnStack.Tests.Integration/Database/EducationPersistenceTests.cs)
loads competing copies of each root, adds different locales, and proves that the
losing concurrency write leaves no satellite row. Its capture assertions keep the
satellite change inside that root's audit subject. P02d-2 Step 3 supplies the six
Education commands; [EducationWriterTests](../../backend/tests/LearnStack.Tests.Integration/Database/EducationWriterTests.cs)
proves exact versions, concurrent winners and atomic audit on the composed path.

**`xmin` is not used as a concurrency token anywhere**, and is no longer an
alternative. [ADR-0039](../decisions/0039-optimistic-concurrency-token.md)
closed the fork this line used to leave open: the token is client-visible
through ETag / `If-Match`, and a dump-restore or logical-replication cutover
changes `xmin` while leaving `row_version` intact.

## Identifiers

- `uuid` PKs, **UUIDv7**, by one of exactly two paths per
  [ADR-0023](../decisions/0023-strongly-typed-id-source-generator.md):
  - **App-side** for aggregates — `IGuidFactory.NewUuidV7()`, so a test can pin
    the value and the id exists before the row does.
  - **DB-side** `DEFAULT uuidv7()` for the high-volume append-only tables whose
    surrogate key is written by infrastructure rather than by an aggregate:
    `outbox_messages`. Its canonical fence carries the clause; a fence and this
    rule disagreeing is a defect in one of them.
    - `audit_log` is the written exception and takes **both** paths:
      `DEFAULT uuidv7()` stays on the column as a backstop, and every row
      `PostgresAuditStore` writes carries an id minted **app-side**
      ([ADR-0023 Amendment 9](../decisions/0023-strongly-typed-id-source-generator.md)).
      `AuditLogBehavior` mints the `AuditEntryId` at pipeline step 3 to declare
      the intent, and ADR-0033's `Indeterminate` pair — two rows, one id, on two
      connections — needs both inserts to carry the *same* id, which a
      server-side default cannot give them.
    - `inbox_messages` is **not** one of them despite being append-only: its key
      is `(tenant_id, subscription_id, event_id)`, and `event_id` reuses the
      producing envelope's app-minted `EventId`. `event_deliveries` uses the same
      tuple without a surrogate. Generating another event ID would defeat
      deduplication; [Inbox](#inbox) owns both canonical definitions.
    - `idempotency_keys` is not one either: it is addressed by `(tenant_id, key)`
      and has no surrogate id at all.
- **Never `gen_random_uuid()`.** It is a real function and produces a **v4**
  UUID — random, with none of the index locality UUIDv7 was adopted for. The
  built-in is `uuidv7()`; `gen_uuid_v7()` does not exist
  ([ADR-0031 Amendment 1](../decisions/0031-postgresql-major-version.md)).
- Strongly-typed ids in code via value converters.
- No surrogate `int` keys for domain entities.
- `bigint GENERATED BY DEFAULT AS IDENTITY` where a generated integer key is
  genuinely wanted — never `bigserial`, whose sequence needs a `GRANT USAGE` of
  its own that an identity column does not.

## Indexes

- Index every foreign key.
- Index `tenant_id` as the first column of composite indexes for tenant-owned tables.
- Avoid over-indexing; each index costs on every write.
- Partial indexes for highly-skewed predicates: `WHERE deleted_at IS NULL`.
- Covering indexes when a hot query reads only a few columns.

## Constraints

- `NOT NULL` aggressively; defaults only when business sense dictates.
- `CHECK` constraints for invariants the database can enforce (`status IN (...)`, `length(slug) BETWEEN 1 AND 120`).
- Uniqueness for tenant-scoped natural keys (`(tenant_id, slug_key)`): a `UNIQUE`
  constraint, or — on a table with a `deleted_at` column — a partial unique index, per
  § Soft Delete.
- **A nullable column in a `UNIQUE` constraint does not constrain the rows where it is
  null.** PostgreSQL follows the SQL standard and treats nulls as distinct for uniqueness
  purposes, so `UNIQUE (tenant_id, organization_id, key)` permits unlimited duplicates
  among tenant-wide rows (`organization_id IS NULL`) — the rows a tenant usually creates
  first, and the ones a single-organization tenant creates exclusively. Two ways out, and
  the choice is not stylistic. Ask: **does the nullable column select between rows that a
  consumer resolves by an explicit authored precedence, or does it partition a namespace
  that must resolve to exactly one row?**
  - **Authored precedence** — an organization override of a tenant-wide notification
    template, resolved by the documented org → tenant fallback chain. The column belongs
    in the key, and the constraint is declared `UNIQUE NULLS NOT DISTINCT (…)`. Available
    from PostgreSQL 15; LearnStack pins 18.x across all deployment modes
    ([ADR-0031](../decisions/0031-postgresql-major-version.md)), so partial-index
    workarounds are never needed for availability.
  - **One-row namespace** — a routable slug, where a host resolving to
    `(tenant_id, organization_id)` serves both tiers and something has to pick a winner
    at render time. The column does **not** belong in the key. Drop it and constrain the
    flat namespace. See [Localization Standards § Pattern A](08-localization.md).

  Paired partial unique indexes (`WHERE organization_id IS NULL` / `WHERE organization_id
  IS NOT NULL`) are not the house pattern: they need two names and two predicates that
  must exhaustively partition the space, PostgreSQL has no `UNIQUE (…) WHERE …` table
  constraint so they cannot be declared alongside the columns they guard, and they solve
  the same half of the problem `NULLS NOT DISTINCT` solves while leaving the cross-tier
  collision open.
- **A closed-set status column is `text NOT NULL` with a `CHECK (col IN (…))`** — not
  a PostgreSQL `enum` type and not an `int`. An `enum` type's values can only be added,
  never removed or reordered, and every change is a migration on the type rather than
  on the table; an `int` makes a dump unreadable and a mistyped value
  indistinguishable from a valid one. `idempotency_keys.state` is the worked example.
  The CLR side stays a C# `enum` and maps through a value converter.
- Foreign keys with `ON DELETE` set explicitly.

## Soft Delete

- The **columns** are not opt-in — `AuditableEntity<TId>` carries `DeletedAt` / `DeletedBy` for every aggregate, so every such table has them (§ Audit Columns). What is opt-in is whether an aggregate is ever soft-deleted and whether its query filter excludes deleted rows.
- Soft-deleted rows excluded via global EF query filter where applicable.
- **A unique index on a table with a `deleted_at` column carries
  `WHERE deleted_at IS NULL`.** A table-wide one lets a deleted row hold its key forever,
  and where soft delete is the only way to change a row — `audit_config` has no setter, so
  an override changes by deleting it and declaring a fresh one — the second write fails
  `23505` for good. The recorded exceptions are named by
  [`Unique_Indexes_On_Soft_Deletable_Tables_Exclude_Deleted_Rows`](21-architecture-tests-catalogue.md#unique_indexes_on_soft_deletable_tables_exclude_deleted_rows):
  an index containing the whole primary key, which is a foreign-key target
  rather than a natural key and can never collide with a successor; and
  `ux_tenants_slug`, held table-wide **by decision** — a tenant slug is a hostname, and
  whether a terminated tenant's slug may ever be reissued is
  [Phase 02c](../roadmap/phase-02c-hub-foundation.md)'s call.
  ADR-0072 additionally holds the global User binding permanently under its
  [Identity contract](#global-class-and-authority-anchor): closure leaves the
  inherited deletion fields NULL, and the binding index has no partial predicate.
  Its model convention and applied-schema controls are implemented in Step 3.
- Scheduled purge job removes rows past retention.

## Migrations

- EF Core migrations per module, generated from code.
- Name format: `<UTC_yyyyMMddHHmmss>_<intent>`. Intent in snake-case: `add_course_publish_at_column`.
- Every PR that changes a `*Configuration` ships the migration.
- Forward-only by default; reversal only for non-destructive changes.
- Destructive migrations (drop column, change type) require:
  1. ADR or PR description explaining the data plan.
  2. Two-step deploy: tolerant code → migration → strict code.
- **Chain application order is load-bearing, and the Tenancy chain applies first.**
  `audit_config` references `tenants`
  ([ADR-0044 § 9](../decisions/0044-audit-write-path.md)), which is the schema's only
  foreign key crossing two migration chains. P02d-1's Education triggers also depend
  on Tenancy's shared `fn_organization_id_immutable`, including its no-`id` correction
  ([ADR-0003 Amendment 6](../decisions/0003-tenant-isolation-defense-in-depth.md#amendment-6--insert-scope-and-parent-mirrors-2026-09-14)).
  P02b-3's Platform-chain ledger trigger reuses the same function, without adding
  a cross-chain foreign key. A run reaching a dependent chain first
  fails on a clean database with a missing relation or function. Alphabetical order
  produces exactly that run — `Modules/Audit` sorts before `Modules/Tenancy` — so
  `make migrate` names the Tenancy chain ahead of the glob that finds the rest. The
  ordering is held by `Migrate_Target_Applies_The_Tenancy_Chain_First`, which replays
  the recipe's project list — expanding each glob against the chains that exist, and
  skipping one already visited, exactly as the recipe does — and fails when Tenancy is
  not reached before Audit. A coverage rule cannot stand in for it:
  `Migrate_Target_Covers_Every_Migration_Chain` stays green when the Tenancy prefix is
  deleted, because the glob still reaches Tenancy, while every fresh deployment breaks
  from that commit onward. The integration fixture preserves the same dependency
  order: Tenancy precedes every dependent chain. Independent chains may differ in
  relative order: the fixture applies Customization before Audit, while the recipe
  discovers Audit first. Neither depends on the other.
  Reversal removes the dependent Platform, Education and Audit schema before reversing
  Tenancy; restoring the old shared function while a ledger or Education trigger
  still uses it is not a valid
  rollback order. Fresh application, reversed application and reapplication belong
  to the migration-chain integration proof.
- Accepted ADR-0072's sixth migration chain (Identity) additionally requires Audit before
  invoking the [central creation-witness installer](#lock-snapshot-and-adoption-conditions).
  Step 3 implements recipe/fixture ordering and applied-schema proof. Disposable
  reversal removes Identity before Audit; live recovery stays forward-only.

## Data Migrations

- Pure-SQL data migrations live in migration files when small.
- Larger deploy-time backfills use an idempotent migration-owned runner. The
  ordinary API job runtime never receives migration credentials; privileged
  scheduled maintenance remains Phase 11 under ADR-0028 and ADR-0047.
- Always re-runnable.
- Tenant-aware: per-tenant data migrations run as `learnstack_migration` and issue
  `SET LOCAL app.tenant_id = '<id>'` inside a transaction **per tenant** — and, on
  org-scoped tables, `SET LOCAL app.organization_id = '<id>'` inside a transaction
  **per organization**. Both are mandatory, not hygiene. `learnstack_migration` is
  `NOBYPASSRLS` and every tenant-owned table is `FORCE ROW LEVEL SECURITY`, so a
  backfill that skips the tenant variable matches **zero rows** and still reports
  success; and because the two `AS RESTRICTIVE` write guards deliberately ignore
  `app.scope = 'tenant'`, a tenant-scope session cannot span organizations for
  `UPDATE` or `DELETE` — it would silently touch only the tenant-wide
  (`organization_id IS NULL`) rows. Granting `BYPASSRLS` to the migration role is
  **not** the fix: it removes the third defense layer for every table in the database.

## Read Models

Every new durable asynchronous table or stored projection must be reconciled
with the [canonical copy inventory](../architecture/23-data-protection.md#durable-asynchronous-store-inventory)
and its explicit scope classifications (ADR-0046/0047/0057). Update the census
and planted controls before introducing an unsupported DDL form; inventory
coverage grants no erasure or purge authority.

Public read models consumed by other modules:

- Live in the producing module's migrations.
- Naming: `public_<module>_<concept>`.
- Populated by event handlers or projection jobs.
- Consumers read via the producer's repository contract, not raw SQL across modules.

## Outbox

**ADR-0046 schema implemented in P02b-2 Step 1; both review rounds complete.**
The canonical
DDL below includes lease/terminal/identity/descriptor changes. Step 2 implements
fenced transitions and atomic terminal auditing; both review rounds passed.
Step 3 implements hosted execution and metrics; both independent review rounds
are complete.
Step 4 enforcement and local closeout are complete; all four steps completed both
independent review rounds. The [merge closeout](../roadmap/phase-02b-delivery-log.md#p02b-2-merge-and-closeout-2026-10-13)
owns CI/merge status. Existing
migrations remain immutable; a new Platform-chain migration replaces free-form
legacy `last_error` with `migration:legacy:redacted` before its byte CHECK.
This specific ADR-0046 Platform migration temporarily uses owner-only `NO FORCE`
for that platform-wide diagnostic backfill, then restores `FORCE` before commit.
The migration is atomic: any failure rolls back both the data change and the
security setting. It widens no runtime policy, role or grant and does not change
the per-tenant data-migration rule above. Invalid legacy identities fail the whole
migration for explicit repair; facts/state are not silently rewritten. Existing
attempts above six remain representable and route
to terminalization, never another normal publication.

```sql
CREATE TABLE outbox_messages (
    id              uuid PRIMARY KEY DEFAULT uuidv7(), -- producer supplies EventId
    occurred_at     timestamptz NOT NULL DEFAULT now(),
    tenant_id       uuid NOT NULL,
    organization_id uuid NULL,             -- null = tenant-wide event; see note below
    correlation_id  text NOT NULL,         -- full W3C traceparent, per ADR-0032 § 12
    causation_id    uuid NULL,
    actor_user_id   uuid NULL,
    type            text NOT NULL,         -- assembly-qualified event type name
    topic           text NOT NULL,         -- "learnstack.{module}.{aggregate}"
    partition_key   text NOT NULL,         -- routing source: aggregate id or explicitly tenant-wide tenant_id
    payload         jsonb NOT NULL,
    metadata        jsonb NULL,            -- producer writes SQL NULL (ADR-0057)
    processed_at    timestamptz NULL,
    attempts        int NOT NULL DEFAULT 0,
    last_error      text NULL,
    available_after timestamptz NOT NULL DEFAULT now(),
    locked_by       text NULL,             -- fresh canonical UUID acquisition token
    locked_until    timestamptz NULL,
    terminal_reason text NULL,
    dead_lettered_at timestamptz NULL,
    CONSTRAINT ck_outbox_messages_identity CHECK (
        id <> '00000000-0000-0000-0000-000000000000'::uuid
        AND tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid,
                             '00000000-0000-7000-8000-000000000002'::uuid)
        AND (organization_id IS NULL OR
             organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
    CONSTRAINT ck_outbox_messages_attempts CHECK (attempts >= 0),
    CONSTRAINT ck_outbox_messages_last_error_size CHECK (
        last_error IS NULL OR octet_length(last_error) <= 256),
    CONSTRAINT ck_outbox_messages_lease CHECK (
        (locked_by IS NULL AND locked_until IS NULL) OR
        (locked_by IS NOT NULL AND length(locked_by) > 0 AND locked_until IS NOT NULL)),
    CONSTRAINT ck_outbox_messages_terminal_reason CHECK (
        terminal_reason IS NULL OR terminal_reason IN (
            'unknown_type', 'retired_type', 'invalid_envelope', 'retry_exhausted')),
    CONSTRAINT ck_outbox_messages_state CHECK (
        (processed_at IS NULL OR
            (dead_lettered_at IS NULL AND terminal_reason IS NULL AND locked_by IS NULL))
        AND (dead_lettered_at IS NULL OR
            (processed_at IS NULL AND terminal_reason IS NOT NULL AND locked_by IS NULL)))
);

CREATE INDEX ix_outbox_messages_pending
    ON outbox_messages (available_after, occurred_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND attempts < 6 AND locked_by IS NULL;
CREATE INDEX ix_outbox_messages_tenant_pending
    ON outbox_messages (tenant_id, available_after)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL;
CREATE INDEX ix_outbox_messages_recovery
    ON outbox_messages (available_after, occurred_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND (locked_by IS NOT NULL OR attempts >= 6);
CREATE INDEX ix_outbox_messages_terminal
    ON outbox_messages (available_after, occurred_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NOT NULL;
-- ADR-0103: the operator inspection's dead-lettered page, in key order.
CREATE INDEX ix_outbox_messages_dead_lettered
    ON outbox_messages (dead_lettered_at, id) WHERE dead_lettered_at IS NOT NULL;

ALTER TABLE outbox_messages ENABLE ROW LEVEL SECURITY;
ALTER TABLE outbox_messages FORCE  ROW LEVEL SECURITY;

-- Tenant-wide table: no organization term, but the same one-policy,
-- USING + WITH CHECK, FORCE-enabled shape as every other tenant-owned table.
-- NULLIF is mandatory here for the same reason as everywhere else: on a pooled
-- connection whose previous transaction set app.tenant_id and whose next one does not,
-- current_setting returns '' and ''::uuid RAISES instead of filtering.
CREATE POLICY outbox_messages_isolation ON outbox_messages
    USING      (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

-- Grants. Application code only ever enqueues, so learnstack_app gets no UPDATE and no
-- DELETE; status transitions belong to the dispatcher and purging belongs to the
-- audited platform scope.
GRANT SELECT, INSERT ON outbox_messages TO learnstack_app;
GRANT DELETE ON outbox_messages TO learnstack_platform;
GRANT SELECT (id, tenant_id, organization_id, occurred_at, type, processed_at, attempts,
              last_error, available_after, locked_until, terminal_reason, dead_lettered_at)
    ON outbox_messages TO learnstack_platform;
GRANT SELECT ON outbox_messages TO learnstack_outbox_admin;
GRANT UPDATE (processed_at, attempts, last_error, available_after,
              locked_by, locked_until, terminal_reason, dead_lettered_at)
    ON outbox_messages TO learnstack_outbox_admin;

-- The OutboxProcessor connects as learnstack_outbox_admin, which holds BYPASSRLS so it
-- can read every tenant's pending rows for dispatch. That bypass is the reason the
-- table's own policy still matters: application code writing an outbox row does so as
-- learnstack_app, inside the business transaction, and WITH CHECK pins the row to the
-- caller's tenant. BYPASSRLS bypasses policies, not GRANTs — the column list above is
-- what actually bounds the dispatcher, and SELECT ... FOR UPDATE SKIP LOCKED works with
-- a column-level UPDATE grant, so no table-wide UPDATE is needed. The P02b-2 migration
-- adds the status columns and their grants together. INSERT-only on audit_log belongs
-- in the Audit chain, not this DDL. See ADR-0046 and 15-event-and-outbox.md.
```

[ADR-0057](../decisions/0057-transactional-event-production-and-completion.md)
accepts `id = EventId`, supplied by the producer; the existing DDL default is
not the producer identity source. There is no separate `event_id` column.
Duplicate enqueue fails. `type` retains the assembly-qualified concrete name.
`IOutbox` inserts immediately on the enrolled, announced, writable ambient
`IUnitOfWork` connection/transaction as `learnstack_app`; it opens/commits
nothing and calls no transport. The immutable announcement generation and tenant
must match the producer frame, including unresolved provisioning.

The producer writes concrete-runtime JSON with frozen `PayloadJsonOptions`.
Additional payload fields are identifiers only; the complete canonical UTF-8
payload is capped at 262,144 bytes inclusive before INSERT. `metadata` is SQL
NULL with no caller extension channel. This is application admission, not a new
DDL CHECK or a claim about stored `jsonb` byte length. P02b-1 implements this
producer boundary. ADR-0046 accepts producer recovery and the shared inbox
contract; P02b-2 Step 2 implements producer transitions and terminal audit,
Step 3 implements hosted dispatch with both independent review rounds complete, and
P02b-3 owns inbox/delivery runtime.

`organization_id` is `uuid NULL` and mirrors the organization context of the transaction
that enqueued the row —
[ADR-0032 § Sub-decision 12](../decisions/0032-exception-handling-logging-and-observability.md)
makes it contractual. It is nullable because a tenant-wide event has no organization, not
because it is optional on an org-scoped one. The producer persists organization
context for the transport; the [delivery ledger](#inbox) retains it in each accepted
envelope copy. The consumer runs in a fresh scope and restores `ITenantContext`
from that envelope, so an organization that was never persisted cannot be
restored. The outbox column is deliberately **not** indexed and **not** part of
its RLS predicate — `outbox_messages` is a tenant-wide table whose policy carries no
organization term, and the dispatcher reads the column rather than filtering on it.

`correlation_id` is `text NOT NULL` (not `uuid`): it stores the **full W3C `traceparent`
string** — `00-<32-hex trace-id>-<16-hex span-id>-<2-hex flags>` — so a consumer rehydrates
the trace with `ActivityContext.TryParse(row.CorrelationId, traceState: null, out var ctx)`
rather than re-deriving it
([ADR-0032 § Sub-decision 12](../decisions/0032-exception-handling-logging-and-observability.md),
[10-observability.md § Correlation](10-observability.md)). It is `text` rather than `uuid`
because a traceparent is not a UUID. The request middleware synthesises a root traceparent
when the inbound request carries none. The outbox producer requires it before INSERT;
background jobs preserve it in their authoritative envelope, while vendor wakeups
carry no trace metadata. No producer enqueue can omit the correlation id, which
lets the
registered `Outbox_Row_Carries_Correlation_Context` assertion rest on the schema rather than
on developer discipline. The earlier justification for nullability — that APISIX's
`request-id` plugin echoes any client-supplied id — did not survive contact with
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md), which demand-gates APISIX to
[Phase 11](../roadmap/phase-11-production-hardening.md): the column exists from Phase 02a,
so its contract cannot rest on a component that is not there yet. The architecture deep dive
lives in [15-event-and-outbox.md](../architecture/15-event-and-outbox.md).


Normal publication eligibility requires no processed/dead-lettered/terminal-request
state, fewer than six attempts, due availability, no lease awaiting recovery and
manifest/local-partition admission. Required Pending contracts and aliases are
excluded before acquisition and payload validation. Every transition checks ID,
current token and database-time unexpired lease. Recovery first replaces an
expired token; attempts count committed normal claims only. Terminalization
claims without incrementing attempts or publishing, then writes terminal state
and its MUST audit atomically. See
[ADR-0046](../decisions/0046-durable-event-delivery-and-recovery.md#producer-dispatch-and-recovery).

## Inbox

**P02b-3 Steps 1–4 deliver the shared schema, durable acceptance, inbox claims,
business completion and independent subscriber scheduling.**
[ADR-0046](../decisions/0046-durable-event-delivery-and-recovery.md#subscriber-acceptance-and-inbox-ownership)
and the [accepted P02b-3 package](../roadmap/phase-02b-delivery-log.md#accepted-storage-and-authority-details)
define transport-owned deduplication and independent subscription delivery.
`event_deliveries` retains one immutable envelope copy per
`(tenant_id, subscription_id, event_id)`; `inbox_messages` retains that tuple's
immutable completion marker without a surrogate ID. Neither references the
producer or a business table. Producer deletion cannot remove pending delivery
payload or deduplication history. P02b-8 inventories these copies for erasure;
Phase 11 owns retention purge and its minimal grants. No P3 role receives purge
privileges on either table, including `learnstack_platform`.

The cross-tenant scheduler indexes intentionally begin with availability time,
then occurrence time and event ID, to support ADR-0046's global selection order.
They are the explicit exception to the ordinary tenant-first index convention;
application isolation remains enforced by the policies and grants below.

The ledger is **tenant-owned, organization-scoped** and follows the canonical
[organization policy and write guards](#tenant-owned-and-organization-scoped-tables),
including organization immutability. The inbox is **tenant-owned, tenant-wide**:
it carries identity only, without payload or organization authority. Both are
raw SQL infrastructure, without EF entities or query filters; application SQL
carries explicit tenant predicates and executes on the announced app-role
transaction. Tenancy's shared `fn_organization_id_immutable` must exist before
this Platform migration, as in the sanctioned migration sequence.

The inbox timestamp records the uncommitted claim, using database time. The
transport inserts it before handler construction; only a successful owner
transaction makes it durable alongside business effects, produced outbox, MUST
audit and fenced ledger completion. Rollback removes a new claim; targeted replay
never resets completed inbox rows. Database triggers refuse inbox UPDATE, DELETE
and TRUNCATE even as the owner; Phase 11 must explicitly decide any retention
exception. Only `learnstack_app` updates the ledger's `processed_at`.
Completion retains the paired lease token/expiry as inert provenance, because
app grants cannot clear them. Every scheduler index and selection excludes
completed rows. Terminal completion clears ownership. Replay count/timestamp
are paired, and subscription IDs follow the manifest's ASCII
`{module}.{subscription}.v{positive-version}` grammar.

Canonical DDL and exact column grants:

```sql
CREATE TABLE event_deliveries (
    tenant_id       uuid NOT NULL,
    subscription_id text NOT NULL,
    event_id        uuid NOT NULL,
    organization_id uuid NULL,
    occurred_at     timestamptz NOT NULL,
    correlation_id  text NOT NULL,
    causation_id    uuid NULL,
    actor_user_id   uuid NULL,
    type            text NOT NULL,
    topic           text NOT NULL,
    partition_key   text NOT NULL,
    payload         jsonb NOT NULL,
    processed_at    timestamptz NULL,
    attempts        int NOT NULL DEFAULT 0,
    last_error      text NULL,
    available_after timestamptz NOT NULL DEFAULT now(),
    locked_by       text NULL,
    locked_until    timestamptz NULL,
    terminal_reason text NULL,
    dead_lettered_at timestamptz NULL,
    replay_count    int NOT NULL DEFAULT 0,
    replayed_at     timestamptz NULL,
    CONSTRAINT pk_event_deliveries PRIMARY KEY (tenant_id, subscription_id, event_id),
    CONSTRAINT ck_event_deliveries_identity CHECK (
        tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid,
                         '00000000-0000-7000-8000-000000000002'::uuid)
        AND event_id <> '00000000-0000-0000-0000-000000000000'::uuid
        AND (organization_id IS NULL OR
             organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)
        AND (causation_id IS NULL OR causation_id <> '00000000-0000-0000-0000-000000000000'::uuid)
        AND (actor_user_id IS NULL OR actor_user_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
    CONSTRAINT ck_event_deliveries_subscription CHECK (
        subscription_id COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9-]*\.v[1-9][0-9]*$'),
    CONSTRAINT ck_event_deliveries_attempts CHECK (attempts >= 0),
    CONSTRAINT ck_event_deliveries_replay CHECK (
        replay_count >= 0 AND ((replay_count = 0 AND replayed_at IS NULL)
                              OR (replay_count > 0 AND replayed_at IS NOT NULL))),
    CONSTRAINT ck_event_deliveries_last_error_size CHECK (
        last_error IS NULL OR octet_length(last_error) <= 256),
    CONSTRAINT ck_event_deliveries_lease CHECK (
        (locked_by IS NULL AND locked_until IS NULL) OR
        (locked_by IS NOT NULL AND locked_until IS NOT NULL
         AND locked_by COLLATE "C" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
         AND locked_by <> '00000000-0000-0000-0000-000000000000')),
    CONSTRAINT ck_event_deliveries_terminal_reason CHECK (
        terminal_reason IS NULL OR terminal_reason IN (
            'unknown_type', 'retired_type', 'invalid_envelope',
            'invalid_subscription', 'retry_exhausted')),
    CONSTRAINT ck_event_deliveries_state CHECK (
        (processed_at IS NULL OR (dead_lettered_at IS NULL AND terminal_reason IS NULL))
        AND (dead_lettered_at IS NULL OR
             (processed_at IS NULL AND terminal_reason IS NOT NULL AND locked_by IS NULL)))
);

CREATE INDEX ix_event_deliveries_tenant_id_organization_id
    ON event_deliveries (tenant_id, organization_id);
CREATE INDEX ix_event_deliveries_pending
    ON event_deliveries (available_after, occurred_at, event_id, tenant_id, subscription_id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND attempts < 6 AND locked_by IS NULL;
CREATE INDEX ix_event_deliveries_recovery
    ON event_deliveries (available_after, occurred_at, event_id, tenant_id, subscription_id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND (locked_by IS NOT NULL OR attempts >= 6);
CREATE INDEX ix_event_deliveries_terminal
    ON event_deliveries (available_after, occurred_at, event_id, tenant_id, subscription_id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NOT NULL;
CREATE INDEX ix_event_deliveries_dead_lettered
    ON event_deliveries (dead_lettered_at, tenant_id, subscription_id, event_id)
    WHERE dead_lettered_at IS NOT NULL;

ALTER TABLE event_deliveries ENABLE ROW LEVEL SECURITY;
ALTER TABLE event_deliveries FORCE ROW LEVEL SECURITY;
CREATE POLICY event_deliveries_isolation ON event_deliveries
    USING (
        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
        AND (organization_id IS NULL
             OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
             OR current_setting('app.scope', true) = 'tenant'))
    WITH CHECK (
        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
        AND ((organization_id IS NULL
              AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
             OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid));
CREATE POLICY event_deliveries_org_write_guard ON event_deliveries
    AS RESTRICTIVE FOR UPDATE
    USING ((organization_id IS NULL
            AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
           OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
CREATE POLICY event_deliveries_org_delete_guard ON event_deliveries
    AS RESTRICTIVE FOR DELETE
    USING ((organization_id IS NULL
            AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
           OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
CREATE TRIGGER tg_event_deliveries_organization_id_immutable
    BEFORE UPDATE ON event_deliveries
    FOR EACH ROW EXECUTE FUNCTION fn_organization_id_immutable();

CREATE TABLE inbox_messages (
    tenant_id       uuid NOT NULL,
    subscription_id text NOT NULL,
    event_id        uuid NOT NULL,
    recorded_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_inbox_messages PRIMARY KEY (tenant_id, subscription_id, event_id),
    CONSTRAINT ck_inbox_messages_identity CHECK (
        tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid,
                         '00000000-0000-7000-8000-000000000002'::uuid)
        AND event_id <> '00000000-0000-0000-0000-000000000000'::uuid),
    CONSTRAINT ck_inbox_messages_subscription CHECK (
        subscription_id COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9-]*\.v[1-9][0-9]*$')
);
ALTER TABLE inbox_messages ENABLE ROW LEVEL SECURITY;
ALTER TABLE inbox_messages FORCE ROW LEVEL SECURITY;
CREATE POLICY inbox_messages_isolation ON inbox_messages
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

CREATE FUNCTION fn_inbox_messages_immutable() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'inbox_messages is immutable (attempted % as %)', TG_OP, current_user
        USING ERRCODE = 'insufficient_privilege';
END;
$$;
CREATE TRIGGER tg_inbox_messages_immutable
    BEFORE UPDATE OR DELETE ON inbox_messages
    FOR EACH ROW EXECUTE FUNCTION fn_inbox_messages_immutable();
CREATE TRIGGER tg_inbox_messages_no_truncate
    BEFORE TRUNCATE ON inbox_messages
    FOR EACH STATEMENT EXECUTE FUNCTION fn_inbox_messages_immutable();

GRANT SELECT ON event_deliveries, inbox_messages TO learnstack_app;
GRANT INSERT (tenant_id, subscription_id, event_id, organization_id, occurred_at,
              correlation_id, causation_id, actor_user_id, type, topic, partition_key, payload)
    ON event_deliveries TO learnstack_app;
GRANT UPDATE (processed_at) ON event_deliveries TO learnstack_app;
GRANT INSERT (tenant_id, subscription_id, event_id) ON inbox_messages TO learnstack_app;
GRANT SELECT (tenant_id, subscription_id, event_id, organization_id, occurred_at,
              type, topic, partition_key, processed_at, attempts, last_error,
              available_after, locked_by, locked_until, terminal_reason,
              dead_lettered_at, replay_count, replayed_at)
    ON event_deliveries TO learnstack_outbox_admin;
GRANT UPDATE (attempts, last_error, available_after, locked_by, locked_until,
              terminal_reason, dead_lettered_at, replay_count, replayed_at)
    ON event_deliveries TO learnstack_outbox_admin;
GRANT SELECT (tenant_id, subscription_id, event_id, organization_id, occurred_at,
              type, processed_at, attempts, last_error, available_after, locked_until,
              terminal_reason, dead_lettered_at, replay_count, replayed_at)
    ON event_deliveries TO learnstack_platform;
```

The app acceptance INSERT excludes all scheduling/completion/terminal columns;
inbox INSERT excludes the database-owned timestamp. The scheduler cannot read
payload, correlation, causation or original actor; it cannot insert/delete a
ledger row, access the inbox, mutate routing/envelope fields or fake business
completion. Column UPDATE permits row locking without table-wide UPDATE.
The three scheduling indexes share total order
`(available_after, occurred_at, event_id, tenant_id, subscription_id)` and their
eligibility predicates. Recovery handles expired ownership or exhausted attempts;
terminal requests remain outside normal acquisition. Runtime adds database-time
lease/due predicates and manifest/local partition admission. The primary key
covers tenant-only reads; the full tenant/organization index covers RLS branches,
including tenant-wide rows.

## Idempotency

`PostgresIdempotencyStore` reads and writes the existing tenant-wide
`idempotency_keys` table as `learnstack_app`
([ADR-0037](../decisions/0037-idempotency-key-contract.md), as extended by
[ADR-0079](../decisions/0079-bounded-identity-administration.md),
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md) and
[ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md)). The production
registration selects the durable adapter; `InMemoryIdempotencyStore` remains an
explicit component-test implementation. The
[phase Status block](../roadmap/phase-03-identity-admin.md) owns qualification and
protected-route activation.

`fingerprint` identifies the scoped request, `claim_token` fences completion and
release, and `state` distinguishes an unfinished claim from completed or
unreplayable work. The response columns preserve the whole recorded outcome.
Paired nullable replay-target fields retain a protected operation's original
resource independently of wire bytes or a later Membership successor. The
[protected durable extension](#protected-durable-idempotency) owns retained-slot
recycling and its separate owner/lock lifetime.

```sql
-- Tenant-owned, tenant-wide. Addressed by its natural key, so it generates no id.
CREATE TABLE idempotency_keys (
    tenant_id    uuid        NOT NULL,
    key          text        NOT NULL,      -- client-chosen nonce inside the tenant's key space
    fingerprint  text        NOT NULL,      -- ordinal comparison; P03-5 alone has version/key-ID metadata
    claim_token  uuid        NOT NULL,      -- the fence Complete/Abandon must present
    state        text        NOT NULL,      -- in_flight | completed | unreplayable
    status_code  int         NULL,          -- IdempotentResponse, set only when state = 'completed'
    content_type text        NULL,
    headers      jsonb       NULL,
    body         bytea       NULL,
    replay_target_kind text   NULL,
    replay_target_id uuid     NULL,
    claimed_at   timestamptz NOT NULL DEFAULT now(),
    -- ONE expiry column, deliberately. It is the 5-minute claim lease while in_flight
    -- and the 24-hour retention window once the outcome is recorded, so the claim
    -- statement's "the existing row has expired" predicate is one comparison at every
    -- stage. AbandonAsync sets it to now(), which makes the released row satisfy that
    -- same predicate — a release needs no second code path, and learnstack_app never
    -- needs DELETE.
    expires_at   timestamptz NOT NULL,
    CONSTRAINT pk_idempotency_keys PRIMARY KEY (tenant_id, key),
    CONSTRAINT ck_idempotency_keys_state
        CHECK (state IN ('in_flight', 'completed', 'unreplayable')),
    -- ADR-0037's replay cap is 256 KiB "headers included", so this is a floor
    -- under it rather than the cap itself — the database can bound the body
    -- cheaply and the store enforces the headers-inclusive total, which is where
    -- the serialized size actually lives.
    CONSTRAINT ck_idempotency_keys_body_size
        CHECK (body IS NULL OR octet_length(body) <= 262144),
    -- Matches [Idempotent]'s header bounds, so a key the API accepted always fits.
    CONSTRAINT ck_idempotency_keys_key_length
        CHECK (length(key) BETWEEN 8 AND 128),
    -- The state and the response columns are one fact, not two. ADR-0037
    -- Amendment 2's claim statement reports a `completed` row as replayable, so a
    -- `completed` row with no status code and no body makes the caller replay a
    -- response that does not exist; and the reclaim branch NULLs all four
    -- alongside `state = 'in_flight'`, so the reverse is equally a lie about what
    -- the row is. content_type stays free in the completed arm — the port defines
    -- it as null for an empty body.
    CONSTRAINT ck_idempotency_keys_outcome CHECK (
        (state =  'completed' AND status_code IS NOT NULL AND body IS NOT NULL)
     OR (state <> 'completed' AND status_code IS NULL AND content_type IS NULL
                              AND headers IS NULL AND body IS NULL)),
    CONSTRAINT ck_idempotency_keys_replay_target CHECK (
        (replay_target_kind IS NULL AND replay_target_id IS NULL)
        OR (replay_target_kind IS NOT NULL AND replay_target_id IS NOT NULL
            AND replay_target_kind IN ('Membership','Role','Organization','Tenant',
                'Invitation','TenantSetting','CustomFieldDefinition','MembershipFieldConsent')
            AND replay_target_id <> '00000000-0000-0000-0000-000000000000'::uuid
            AND state = 'completed' AND status_code BETWEEN 200 AND 299
            AND body IS NOT NULL AND octet_length(body) <= 1024))
);

-- Serves both the retention sweep and the per-tenant admission count, tenant first
-- per the composite-index rule.
CREATE INDEX ix_idempotency_keys_tenant_id_expires_at
    ON idempotency_keys (tenant_id, expires_at);

ALTER TABLE idempotency_keys ENABLE ROW LEVEL SECURITY;
ALTER TABLE idempotency_keys FORCE  ROW LEVEL SECURITY;

CREATE POLICY idempotency_keys_isolation ON idempotency_keys
    USING      (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

-- No DELETE for learnstack_app: a release is an UPDATE that backdates expires_at, and
-- withholding DELETE from the request-path role mirrors outbox_messages. Purging is the
-- audited platform scope's job.
GRANT SELECT, INSERT, UPDATE ON idempotency_keys TO learnstack_app;
GRANT SELECT, DELETE         ON idempotency_keys TO learnstack_platform;
```

Two properties are contract rather than implementation:

- **The store runs as `learnstack_app` and sets its own `app.tenant_id`.** A
  claim is taken *before* the MediatR pipeline reaches `TransactionBehavior`, so
  there is no ambient transaction yet. Each of `TryClaim`, `Complete` and
  `Abandon` opens a short transaction whose first statement is the `SET LOCAL`
  — one of the sanctioned out-of-band setters in
  [ADR-0040](../decisions/0040-ambient-unit-of-work.md). A store reaching for
  `learnstack_platform` would be invisible to the isolation suite.
- **Capacity is admission, not live eviction.** The P03-3 adapter admits at most
  1,000 retained slots per tenant, checking the requested existing key first and
  recycling only a database-expired row. With no reusable slot it answers
  `CapacityExhausted`; it never drops a live record to make room.

ADR-0079 selects the durable adapter under the existing
[ADR-0035 trigger](../decisions/0035-demand-gated-infrastructure.md); Packet 6
already supplied its one-way-door table. Claim/complete/release use short
independent owners. Outcome work follows positively observed business transaction
and connection disposal; a detached transaction or repeated no-op disposal is not
that evidence. Successful cleanup after a COMMIT exception proves ended ownership,
never rollback. No automatic mutation retry or exactly-once guarantee follows.

The retention sweep that deletes rows past `expires_at` is owned by
[Phase 11](../roadmap/phase-11-production-hardening.md), alongside the other
recurring maintenance jobs. P03-3's expired-slot UPDATE/rekey supplies ongoing
admission without waiting for that deletion job. This bounds retained physical
slots, not dead MVCC tuples, disk pages, backup size or global tenant count.

## Raw SQL

Allowed when:
- EF Core cannot express the query efficiently.
- Tenant predicate is **explicit**.
- Query is parameterized.
- Query is covered by an integration test.

Forbidden: string interpolation with non-constant values.

**A hand-written write is outside the audit capture**, which sees only what the
`ChangeTracker` holds ([ADR-0044 § 7](../decisions/0044-audit-write-path.md)). An
`INSERT`, `UPDATE` or `DELETE` on an `NpgsqlCommand` is therefore used only where the
module's audit matrix says how that write is recorded or why it is not —
`customization_generations`, bumped by one `ON CONFLICT … DO UPDATE` and deliberately
unaudited, is the shipped case — and an audited entity is written through its aggregate
and `SaveChanges`. EF Core's set-based writes — `ExecuteUpdate`, `ExecuteDelete`,
`ExecuteSql*` — are not used at all: they read as ordinary EF, which makes them the
likely accident, and they bypass the capture the same way
([`No_Set_Based_Write_Bypasses_The_Audit_Capture`](21-architecture-tests-catalogue.md#no_set_based_write_bypasses_the_audit_capture)).

## Connection Management

**P02d-4 Step 1 delivers the Accepted read mode.**
[ADR-0052](../decisions/0052-anonymous-public-read-boundary.md) adds transaction-local
ReadOnly intent on the existing ambient connection; default writers remain
ReadWrite. Follow [Security's sequencing rule](11-security.md#the-rule): setup is
complete before Begin returns, and tenant announcement precedes data/dispatch.
Mode setup alone is not tenant announcement. Same-mode nesting joins; mixed modes
refuse and poison. Failed/cancelled setup cleans up immediately. Successful mode
reset never clears sticky rollback-only state. Prove app-role EF/SQL refusal,
writable controls, successful reuse and pooled-connection reset; a poisoned unit
requires a fresh scope. No fifth role or independent public-read connection is added.

- Npgsql connection multiplexing where appropriate.
- **PgBouncer in transaction-pooling mode** for production — this is a hard
  prerequisite for RLS: `SET LOCAL app.tenant_id = ...` is transaction-scoped, so
  statement-mode pooling would reset the value between statements and silently break
  isolation. The architecture test `Db_Connection_String_Is_TransactionPooled`,
  registered for [Phase 11](../roadmap/phase-11-production-hardening.md), holds the
  deployment configuration to it once a non-development one exists to inspect;
  deviation requires an ADR.
- `app.tenant_id` (and `app.organization_id` when relevant) set **within the same
  transaction** as the work (`SET LOCAL ...`).
- A `DbCommandInterceptor` — **not** a connection-checkout interceptor — guards
  the context. **Packet 7 step 8 ships it**, as `TenantContextGuardInterceptor`: Packet 6 ships the setter and the policies it
  backs up, and the first tenant-owned read on a request path is Packet 7's, which is
  where the guard belongs. Checkout happens before `TransactionBehavior` opens the transaction that
  carries the `SET LOCAL` values, so a checkout hook would read an unset
  `app.tenant_id` on every request and throw universally; under PgBouncer transaction
  pooling it would sometimes read a *previous* transaction's leftover value, which is
  worse than throwing. The command interceptor instead checks the in-process marker
  **a sanctioned setter** stamps on the transaction it opens, once the `SET LOCAL`
  pair is issued, and throws `TenantContextMissingException` when any command a module
  `DbContext` issues runs on an unmarked transaction — no extra round trip, and keyed on
  the transaction rather than on the table, because deciding per table would mean parsing
  command text and every command from a module context belongs to a request that had a
  tenant to announce. Both arms are asserted by
  [`Tenant_Context_Guard_Fires_Only_On_An_Unmarked_Transaction`](21-architecture-tests-catalogue.md). The setters are a closed
  set, named in [Security Standards § The out-of-band setters](11-security.md), which is
  the placement authority: a guard keyed on `TransactionBehavior` alone would reject the
  writes the idempotency store and the audit store make on their own short transactions.
- The database-side guard is fail-closed independently: with `app.tenant_id` unset or
  reset the policy predicate is `NULL`, so the query returns zero rows rather than
  leaking. The interceptor makes that missing announcement explicit. For an
  operation-bound tenant-wide read it also checks the invocation's live authority:
  SQL scope can remain announced until cleanup after the invocation ends, so retained
  EF commands must refuse through the same owner/witness check. RLS continues to
  enforce the announced tenant and organization scope.

### Authorization and evidence source ledger

ADR-0076/0077 extend the
Connection Management and job-source inventories below with these confined
sources. This section is the sole detailed standards owner for their physical
capacity, configuration and lifetime; acceptance supplies no runtime proof.
The four login roles, grants and canonical RLS templates remain unchanged.
P03-2 Steps 2/4 implement both confined sources and the coupled configuration
selector. API and Seeder composition qualify their actual deployment sources;
the [phase Status block](../roadmap/phase-03-identity-admin.md)
owns current review and qualification state.

| Source / configuration | Retained-owner and connector bound per API process | Permitted work |
|---|---|---|
| Business — `ConnectionStrings:Default` | Existing application/job floor below, plus separately budgeted HTTP/delivery headroom | Ordinary business owners and existing sanctioned helpers |
| Authorization — `ConnectionStrings:IdentityAuthorization` | Four owners, at most four physical connectors; no waiting admission queue | Exact Identity coverage/grant statement and separate Tenancy lifecycle statement on one isolated READ COMMITTED, physically READ ONLY child unit |
| Evidence — `ConnectionStrings:AuthorizationEvidence` | Two owners, at most two physical connectors; at most one connector per operation including sequential verification; no unbounded admission queue | Central fixed-occurrence event INSERT and exact duplicate verification under captured tenant/org scope |

- Claim a slot before connection creation/open. Open, statements, cancellation
  and actual cleanup occupy it. Authorization has one five-second total admission
  deadline; evidence has one shared five-second I/O budget across open,
  INSERT/COMMIT and sequential verification, never a fresh verification budget.
  Elapsed time does not release a slot: unconfirmed/failed cleanup retains it,
  and source shutdown joins actual owners before disposal.
- The authorization checkout awaits the shared reachable-bypass role guard with
  that same deadline before BEGIN. Its physical driver initializer cannot carry
  the operation token, so the confined source performs this guard explicitly on
  every checkout; the ordinary business builder keeps its existing initializer.
  No candidate owner is published before guard, READ ONLY and announcement finish.
- Authorization excess admission immediately returns `503 dependency_unavailable`.
  Evidence capacity failure is audit-unavailable under the
  [pre-success/refusal rules](18-audit-coverage.md#trusted-authorization-evidence).
  These limits add at most six retained connectors, not six per job or borrower;
  tests may reduce caps, deployment settings cannot widen them. They are bounded
  local concurrency choices, not throughput or fairness guarantees.
- Neither auxiliary source takes the shared rebind lock that authority qualification
  and the User-creation admission take
  ([§ Controlled issuer rebind storage](#controlled-issuer-rebind-storage)): they run
  under the five-second startup deadline and no business advisory lock, and a start
  that straddles a rebind already fails at the locking qualification or at their own
  comparison of the stored issuer.
- Both auxiliary sources use the same guarded `learnstack_app` role, actual
  database, installed identity authority and tenant/org RLS as business work.
  Neither has a raw general-DI datasource alias, generic SQL/callback API or
  caller-selected endpoint. Neither acquires another source while held, dispatches
  a business handler or takes business advisory/row locks. Authorization performs
  only nonlocking MVCC reads and closes before audit/business continuation.
  Evidence performs only captured-scope INSERT/verification and completion.
- Resolver, HTTP, application, nested and post-lock authorization calls all use
  this source. The child binds the verified actor and exact candidate tenant/org,
  clears unrelated authority, announces only after physical READ ONLY setup and
  uses that same owner/generation for `IIdentityScopeLifecycleReader`. It never
  replaces a parent unit, installs TenantContext or reads profiles/global Users.
  A writable parent or clean ChangeTracker cannot substitute: its own uncommitted
  grant/lifecycle writes are not committed authority.
- Job callers add named tracked authorization and evidence lanes to
  `JobApplicationSourceOwner` and its actual-cleanup join. Existing main/auxiliary
  business accounting remains; these globally bounded lanes neither claim a
  second main unit nor suppress the ambient job marker. All opens, borrowers and
  retained cleanup enter the source-lifetime census before activation.

The two new configuration keys are coupled: partial input refuses. Development
alone may derive both from a direct-PostgreSQL Default string, preserving three
physically separate bounded client sources. Outside Development both guarded
strings are explicit; no silent same-endpoint fallback is admitted. All sources
qualify the same application role and installed identity authority. API/Seeder
startup also binds each used auxiliary lane to a live business-database witness:
one existing Default connector holds a READ COMMITTED, physically READ ONLY
transaction with a fresh random 64-bit two-int advisory marker. Auxiliary
qualification checks that marker's actual SQL backend PID, key and current database
in `pg_catalog.pg_locks`, before becoming qualified. Database name/authority
matching alone cannot distinguish a restored copy on another cluster.
The two-int key space (`objsubid = 2`) is separate from bigint business fences;
no business row mutation, User/tenant invariant fence, role, grant, table or
tenant announcement is added.
The SQL backend PID is used because PgBouncer's protocol client cancellation PID
is not PostgreSQL backend identity. The startup witness has one five-second total
deadline across its open/setup and the sequential lane qualifications. Actual
rollback/disposal releases its marker and connector; elapsed time does not.
Concurrent disposal joins that same completion. This is transient startup use of
the existing business source, not another runtime pool or wider four/two cap.
Production uses the witness-bearing overload; an unbound qualification cannot be
upgraded/rebound to a different witness. Direct PostgreSQL and pinned PgBouncer
aliases have positive controls; same-name/same-authority foreign clusters,
wrong roles and expired/closed/foreign witnesses have negative controls.
This verifies common database execution, not the separately required downstream
backend reserve, replica/failover routing or production topology sizing.
Credentials remain environment-only, absent from restore/build inputs; modules never choose
endpoints or branch on deployment mode.
Direct PostgreSQL is a supported-topology precondition for Development derivation,
not a fact an arbitrary endpoint string can prove. PgBouncer needs an explicit
pair and qualified backend reservation even in Development. A port heuristic or
matching alias is not topology evidence.

Through transaction-pooling PgBouncer, business, authorization and evidence use
independent backend lanes. The auxiliary database aliases are
`learnstack_identity_authorization` and `learnstack_authorization_evidence`, both
mapped to the same actual business database and app role. Alias/backend limits,
cross-alias user/database limits, PostgreSQL total capacity and deployed instance
count must reserve auxiliary headroom outside business capacity. Application
names, extra client pools and matching authority strings prove no backend reserve.
No new login role or BYPASSRLS privilege follows.

P03-2 activation requires small real-PostgreSQL pools and a pinned transaction-
pooling PgBouncer fixture: hold all business connectors/server transactions while
admitted nested/post-lock checks and ReadOnly standalone evidence complete before
parents release anything. Verify distinct backend PIDs; checked-out client
connections alone may own no PgBouncer server. A deliberately shared saturated
backend topology must fail that progress control. Separately prove auxiliary
saturation/immediate refusal, recovery only after actual cleanup, no observation
of uncommitted parent grants, cancellation/failed cleanup and tracked job shutdown.
Phase 11 owns actual production topology/instance-capacity qualification before
production activation; it cannot replace these P03-2 correctness controls.
General outage, DDL blocking and excess offered load can still refuse or time out.
[Infrastructure topology](12-infrastructure.md#authorization-and-evidence-topology)
owns operational setup and the production activation handoff; this ledger owns
the resource contract and required progress proof.

### Operation-bound read authority

**Human operation-bound read authority.** ADR-0076 supplies the
`app.scope` carrier. Only a declared Protected tenant-wide read with an eligible
Tenant capability mints an immutable witness binding actor, tenant/org, exact
request policy and invocation. Branch grants cannot mint it. Step 6 binds the
actual owner generation and announced values before data SQL; parameterized EF
filters and RLS consume the same narrow or tenant-wide read state.

The witness is neither an ITenantContext setter nor a handler-writable Boolean.
It cannot widen tenant boundaries, organization writes or the independent public/
AccountSite HostScope ceiling. Completion, failure, cancellation and pool reuse
clear it. Mixed read-scope nesting, including narrow work inside a widened owner,
refuses and poisons the unit; a join never retargets scope. Existing transaction-
mode compatibility remains mandatory. The canonical SQL templates above are
unchanged; no second RLS template or IgnoreQueryFilters exception is admitted.

`OperationReadWitness` is immutable; its exact `OperationInvocation` owner retains
one-time consumption state. The ordinary `NpgsqlUnitOfWork` validates every bound
frame and actual generation before exposing its live read view, unit access, EF
announcement or COMMIT. Open ancestors remain live during compatible nesting;
closed nodes cannot revive in inherited execution contexts. The existing setter
always sends `app.scope` as `tenant` or empty, including narrow setup on pooled
connections. The common module-context registration attaches only that unit's
read-only view; the filter reads a context-instance parameter and retains its
tenant predicate. Unattached contexts remain narrow.

A scoped Identity context can first serve an existing-binding global owner and
then a separate ordinary tenant owner on the same physical connection. The
contextual adapter re-enrolls only that already-announced live tenant transaction,
matching its dynamic tenant/organization filters and refusing pending tracked
mutations, foreign connections or a global owner. It neither carries global
authority forward nor changes the operation read witness, GUCs or setter census.

The directory's ordinary ReadWrite owner commits its MUST read evidence before
disclosure. Denial occurrences instead use the confined central store seams and
fixed `(id,timestamp)`/expected-`audit_log_pkey` verification governed by
[Standard 18](18-audit-coverage.md#trusted-authorization-evidence). Their clean
READ ONLY verification uses captured RLS scope and full null-safe draft equality;
it grants no new SELECT, global function or sentinel authority. Ordinary resource
intent reconciliation retains its different-timestamp contract.

### Fixed-seed prerequisite read authority

[ADR-0080](../decisions/0080-fixed-seed-prerequisite-read-scope.md) adds a separate
sealed `SeedPrerequisiteReadWitness` with a private constructor and exact-census
minter, derived only from the actual active Application invocation, canonical
finite Seed policy and independently captured
immutable fixed-v1 declaration. Bind the exact request reference/type/values,
manifest/root pins, announced Tenant/organization, complete lock plan, current
unit, transaction and positive generation. API composition denies its producer;
an injectable admission Boolean, SystemActor or seed-shaped context supplies no
authority. `OperationReadWitness` remains sealed, Protected-human-only and unchanged.

Exactly eight writer types consume this temporary authority; this is not the
[complete tenant-bound seed-write census](#every-tenant-bound-seed-write).

| Temporary-read consumer | Complete fences and target preparation before verification |
|---|---|
| Role initialization | Exclusive Tenant; absent-root fence and uniqueness |
| First-admin Membership creation | Target User, then exclusive Tenant; absent-root fence and uniqueness |
| Other Membership creation | Target User, then exclusive Tenant; absent-root fence and uniqueness |
| Profile initialization | Target User, exclusive Tenant, then retained Membership row lock |
| Additional Organization creation | Exclusive Tenant; absent-root fence and uniqueness |
| Original host mapping | Exclusive Tenant; absent-projection fence and uniqueness |
| Locale append | Exclusive Tenant, then existing Tenant row lock |
| Branding/theme setting creation | Exclusive Tenant, then target setting absence/row probe |

`ProvisionTenant` keeps INSERT-first without a widened pre-insert read. Ordinary
queries, human requests, jobs, events, nested dispatch, content writers and origin
adoption cannot inherit this witness. User fences apply only to the three named
admission/profile consumers and precede Tenant. Lock existing roots that will
change before verification; absent roots have no row to lock. Verification takes
no new User lock below Tenant and never reacquires a second plan.

The pristine-purpose common-owner entry remains
`VerifySeedPrerequisitesAsync(witness, cancellationToken)`: no arbitrary callback,
SQL argument, directory API or reusable scope lease. Its constructor-registered
fixed reader resolves on the same scoped owner after construction. Module-local
guards use owning Application.Contracts ports; the common Application coordinator
does not reference module request types. A closed composition service joins those
readers: Tenancy prerequisites run in narrow scope first; only the separate Identity
metadata projection runs inside the hatch. That Identity reader does not depend
on the Tenancy guard. No nested `SendAsync`, new provider scope or second physical
owner implements a prerequisite read.

Seed state is separate from human `_tenantWideRead` and per-frame human witnesses:
Narrow → Enabling → Verifying → Clearing → Narrow. Entry requires physical depth
one on a clean, announced ordinary READ COMMITTED ReadWrite owner, without human,
global or self authority or an earlier consumed witness. Every await revalidates
the captured invocation, fixed pins, exact plan, transaction and generation.
Misuse or uncertain outcomes make the complete owner sticky Faulted/rollback-only.

Dedicated transaction-local enable/clear statements change **only** `app.scope`.
They preserve the exact Tenant/organization announcement and generation; neither
the ordinary Tenant setter nor `ClearTenantContextAnnouncement` toggles this
scope. The dynamic EF read view is wide only after acknowledged enable and while
Verifying, unavailable while Enabling/Clearing and narrow after acknowledged
clear. No usable admission Boolean or opaque one-use result leaves the operation
before restoration and continuity recheck. These scope-only sites have an exact
caller census separate from the [tenant setters and context writers](#applied-census-and-qualification).

While verification is active, a common first SaveChanges interceptor refuses
synchronous/asynchronous flushes before audit/domain-event capture, including
empty and same-organization saves.
Enrolled contexts run change detection at entry/exit; pending Added, Modified or
Deleted state refuses. The EF command guard also checks verification phase and
command source without parsing SQL. Common owned raw writes, including pending
audit and outbox INSERTs, check the same write barrier. COMMIT, nested Begin,
context setters and write/constraint-validation paths refuse and poison while
verification is active. The hatch physically widens reads across the target
Tenant's organization-scoped tables; it is not a fixed-ID row-level capability.
This owner remains ReadWrite, so same-scope/Tenant-wide writes remain physically
possible. Existing WITH CHECK and restrictive UPDATE/DELETE guards still reject
cross-organization writes. These are application-owner barriers, not physical
READ ONLY or a guard against arbitrary SQL through a retained connection.

The fixed Identity projection checks declared predecessors, required absence,
retained terminal history and graph conditions across the target Tenant's
branches. Trusted per-root scopes come from the immutable declaration; ordinary
seed queries retain their current-organization predicates. Read only identifiers,
lifecycle, versions, creation/update actors, required child existence and finite
grant/assignment metadata. Do not select provider subject, email, display-name or
locale-preference values merely to establish pristine history. Admitted edits
advance versions and carry their actual actor; original seed evidence requires
SystemActor creation, expected initial versions and required update stamps.
Return no `MembershipSeedDto`, raw editor evidence or relationship metadata;
keep those facts outside diagnostics, telemetry, public DTOs, new caches and
durable receipts. Existing target-value checks remain where required.

These persisted stamps establish the closed admitted-writer boundary, not
cryptographic provenance: arbitrary SQL with application database credentials
can forge SystemActor/version/history without any owner or witness. No owner or
bypass credential is required. This adds no profile hash, HMAC key, receipt store
or database-tamper-detection claim. Owning module contracts supply other facts
without cross-module SQL joins. The result is a fenced target-Tenant prefix,
not an atomic global User/provider or two-Tenant snapshot, and grants no repair,
reactivation or recreation authority.

Mixed/nested entry, reuse, wrong generation/source, cancellation, failed enable
or clear and unknown cleanup make the owner rollback-only. Cleanup uses the
existing bounded owner policy independently of a cancelled caller. A timeout
alone neither proves restoration nor releases retained capacity. The
[phase Status block](../roadmap/phase-03-identity-admin.md) owns implementation
and behavioral proof; acceptance does not qualify this extension.

### Fixed-seed completion read authority

**Derives from:** [ADR-0081](../decisions/0081-fixed-seed-completion-before-origin-adoption.md).

This is a **separate single-consumer completion census**, not an extension of
ADR-0080's exactly eight pristine consumers/source/projection census. Reuse their
[scope transition, write barriers and cleanup](#fixed-seed-prerequisite-read-authority)
on the existing ordinary owner. No new physical owner/connector, role, definer,
Tenant setter, context writer, table or column follows.

Only `AdoptSeedAdministrationOriginCommand` for the two fixed
`SeedAdministrationOriginManifest` declarations receives a sealed
`SeedCompletionReadWitness` with private construction and one closed Seeder
minter. API composition denies that producer. Capture the actual active
Application invocation, canonical finite Seed policy by reference and descriptor
actually issued by that scoped console source; exact request reference/type/values,
independently copied immutable fixed declarations, current unit/transaction,
positive announcement generation, unchanged Tenant/NULL-org scope and one
exclusive Tenant plan with no User keys. A seed-shaped context, expected version,
submitted declaration/hash or injected Boolean is not authority.

The handler acquires the plan and locks its actual Tenant and existing management
mapping before preparing a sealed immutable target snapshot. It contains actual
Tenant ID/slug/version/marker/default-organization and nullable actual mapping
host/Tenant/organization/live flags, read under those locks. An absent mapping
uses the exclusive Tenant absence fence and host uniqueness. A marker-1 mapping
must already exist and be exact/live; a foreign/disabled/conflicting row refuses.
The minter validates the snapshot against its independent declaration and actual
unit/announcement/plan; `ExpectedVersion` only compares with the locked version.
Its constructor/caller census is closed to that handler preparation. Snapshot
possession alone does not authorize a read.

The sealed witness retains an immutable per-module declaration map whose exact
four keys/types are `SeedTenantDeclaration`, `SeedCustomizationDeclaration`,
`SeedEducationDeclaration` and `SeedIdentityCompletionDeclaration`. The sole source
captures their immutable nested values independently; typed declaration getters
have an exact owning-reader/source census. SharedKernel knows no module types;
it does not introduce a public arbitrary-reader adapter or callback. Prepared
target evidence is separately reference-bound to that witness.

A distinct typed `VerifySeedCompletionAsync(witness, cancellationToken)` entry
and constructor-registered completion operation/resolver use the same scoped
owner. Its two public typed entries adapt to one **private** transition through
exactly two private sealed typed adapters; no external implementation or witness
base class generalizes this authority. The same two scope-only SQL sites execute
once in that transition. Refactor `FixedSeedPrerequisiteConventionTests` and its
scope sanitizer to this private owner rather than duplicating SQL or exempting
a file. Preserve its exact eight pristine constructors/minter/reader/callers;
completion has a separate minter, single consumer, typed readers and hostile
controls. Human `OperationReadWitness` remains unchanged and Protected-only.

Tenancy and tenant-wide Customization completion contracts run **narrow** after
target preparation. Only the fixed Education and Identity branch contracts run
inside completion verification on the same physical owner. They return Boolean
admission only, through owning Application.Contracts; no cross-module SQL join,
nested dispatch, second provider scope or second lock plan participates.

| Owning module | Required retained/current completion facts |
|---|---|
| Tenancy | Declared Tenant/Organization identities, natural keys and recognized stamps; valid current default/locale topology, exact original public mapping, retained theme key/scope/root and valid current palette. |
| Customization | Required built-in semantic shape and authored roots/children, exact immutable definition/revision pins and declared completed publication. |
| Education | All declared organization scopes, Course/Lesson identities/parents/natural keys, immutable definition/translation pins and required completed children/publication. |
| Identity | Required Role/Membership identities/scopes/User associations; retained valid lifecycle/stamps/current finite grants/assignments; required profile child and **Membership aggregate** version greater than zero; the local admin predicate below. No profile values or global/provider state are read. |

Extra valid current administration data cannot replace missing declared roots.
Retired required roots remain history, not recreation candidates. Valid mutable
Tenancy/Identity names, profile values (including empty), Organization state,
locales, theme and nonkernel grant edits are preserved. A revoked nonadmin, or a revoked admin with
a valid replacement, is compatible with the current local graph. The local admin
predicate is an Active undeleted NULL-org Membership assigned a live Tenant-scope
TenantAdmin Role with both immutable kernel pairs. It is not a fresh globally
eligible-admin claim; existing Membership/Role mutation guards retain that full
invariant. The positive Membership version may follow a lawful nonprofile edit;
it does not attest that the original profile initializer ran. Version zero
refuses for a declared required Membership. Original SystemActor stamps and that
positive-version condition apply to required fixed roots; a valid extra local
replacement admin may have a real creator and version zero with its Profile
child/current graph intact. It cannot substitute for a missing fixed root.
Missing/conflicting pins or invalid local graphs refuse without repair.
Current Customization/Education authored checks remain exact, including their
display-name/renderer/child pins. Domain mutators alone are not admitted mutable
content writers; Phase 06 must reopen that boundary first.

No raw subject/digest, email, profile display name/preferred locale, editor-bearing
result or immutable payload escapes to diagnostics, telemetry, public DTOs,
cache or a new receipt. Internal metadata remains within the existing two-MUST
classified topology act. The hatch physically exposes more Tenant rows than the
fixed logical projection; it stays ReadWrite, not SQL READ ONLY. Arbitrary SQL
with application credentials can forge persisted stamps/history. This protects
the admitted-writer boundary, not database-credential compromise or a global/
provider/two-Tenant atomic snapshot. Phase 06 reopens content staging before
mutable administration; any later writer invalidating retained repeat premises
must reopen this contract.

All existing transition/barrier obligations apply to both typed purposes:
one-use source, depth one, READ COMMITTED ReadWrite, clean current owner, no mixed
human/global/self authority, validation after awaits, acknowledged narrow
restoration before usable evidence/mutation, sticky rollback-only on misuse,
and actual cleanup before resource release. No scalar local flag proves rollback
or connector closure. Caller cancellation/timeouts do not release uncertain
ownership; the existing bounded cleanup policy and outer disposal retain it
until restored/closed. New real owner/source/race/cleanup controls remain required
before implementation qualification.

## Background jobs

**Derives from:** [ADR-0047](../decisions/0047-transactional-background-job-runtime.md)
and [ADR-0058](../decisions/0058-bounded-stock-hangfire-maintenance.md);
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md) adds only
the closed SMTP provider metadata-read arms.

The Platform chain owns seven raw infrastructure tables. Job, attempt and recipient
rows use the org-scoped class; capacity and reservation rows use the tenant-wide
class. Recurrence and occurrence rows use the infrastructure-control class: FORCE
RLS, no application policy or privilege, and the confined dispatcher's enumerated
control access. None receives Platform or PUBLIC privileges. No runtime DELETE or
TRUNCATE is granted; ordinary owner writes also meet the immutable guards.

Parameters, plans and outcomes preserve canonical JSON text and inclusive UTF-8
byte bounds. Generic runtime control SQL never inspects their contents. The exact
[provider-custody binding](#provider-records-and-ordinary-staging) separately checks
its declared identifier tuple. Strict typed identifier
validation remains the submission/read boundary's obligation. The immutable job
plan and each attempt's write-once evidence retain history. A final outcome pointer
selects one normal attempt for all separately counted finalize admissions.

App INSERT accepts only the envelope; defaults and the initial-state guard refuse
forged starts or completions. A routing claim precedes receipt INSERT, then the
matching count/current-attempt UPDATE and optional reservation INSERT commit in
one app transaction. Deferred constraints reread final transaction state and require
summary/ledger parity and reciprocal recipient/child receipts. Capacity locking uses
UPDATE privilege on the immutable capacity-group column solely because PostgreSQL
requires an UPDATE privilege for SELECT FOR UPDATE. Release requires the exact
attempt's announced organization and positive completion/no-start/quiescence.
Grouped transactional rollback uses write-once `transactional_cleanup_at` evidence
and its matching `transactional_rollback` release in one application transaction.
The exact original invocation must join business, source and private cancellation
cleanup before this checkpoint; lease expiry alone never releases capacity.
Deferred validation requires released history before retry or terminal eligibility.
A worker without positive local cleanup parks the job for paced recovery probes.

App checkpoint transitions derive the new wake generation, immediate eligibility
and handoff repair, clearing prior bridge hints. The app has no arbitrary routing
UPDATE. Dispatcher grants expose neither DTOs nor causal facts and cannot produce
successful business completion. Schema guards enforce storage invariants; exact
caller enrollment, live token predicates and same-transaction terminal MUST audit
are runtime obligations of the typed execution and control owners. The minimal
Tenancy lifecycle inventory SELECT grants derive from ADR-0047 and are confined
to the [named projection](#job-lifecycle-projection). Step 8 implements its bounded
reader; complete caller enrollment and runtime qualification remain its closure gates.

Eligibility indexes lead with their actual clock/order for the confined global
scans; tenant and FK indexes remain complete. Clocks are runtime predicates. The
canonical SQL below describes the current additive Platform migration chain and
is compared against a separately applied database by schema proofs.

The SMTP owner-read arms name only the two fixed Identity definitions, external
profile/queue and invitation-email capacity group. Row-locking SELECT also checks
UPDATE USING, so the exact job arm occurs there too. The original job/attempt
WITH CHECK predicates and DELETE guards remain tenant/scope-bound; the owner gains
neither arbitrary job mutation nor a general reader. The
[provider contract](#invitation-smtp-provider-storage) confines the runtime caller.

The quarantine-presence index also serves a confined global status scan. One
bounded observation runs at the snapshot cadence on the existing serial control
lane. It reads no payload and publishes only after acknowledged read rollback and
actual resource cleanup. Health reads the cached observation; refresh failure
preserves its last good value while reporting unhealthy. A fresh process must
observe durable quarantine again before it can report healthy.

Candidate selection uses a stable database cutoff, such as `statement_timestamp()`
or a captured database timestamp parameter, so the clock column forms an index
range bound even for idle and partial pages. A volatile `clock_timestamp()` filter
can scan every future row despite selecting the ordered index. Authority and
expiry checks after row locking still use current database time; a selection
cutoff does not establish a live lease.

An expired external normal owner parks with a finite recovery due time and one
new wake generation. A separate seek normalizes a legacy unowned row with no
due time once; an already scheduled row keeps its cycle.
Neither operation spends admission, fabricates effect evidence or releases a
reservation. Bridge scheduling uses the recovery due time, including at normal
attempt six; acquisition requires the current generation and an actually due,
unowned row. Expired routing in either ordinary profile preserves its generation
when cleared for bridge repair. Downgrading the recovery-wake migration refuses
while any tenant retains an incomplete external Reconciling row.

```sql
CREATE TABLE background_jobs (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    organization_id uuid NULL,
    definition_key text NOT NULL,
    profile text NOT NULL,
    queue text NOT NULL,
    capacity_group text NULL,
    parameters text NOT NULL,
    original_due_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    traceparent text NOT NULL,
    causal_actor_user_id uuid NULL,
    causation_event_id uuid NULL,
    parent_job_id uuid NULL,
    recipient_id uuid NULL,
    plan text NULL,
    plan_fingerprint text NULL,
    prepared_at timestamptz NULL,
    operation_id uuid NULL,
    final_outcome_attempt_id uuid NULL,
    finalization_status text NULL,
    finalization_reason text NULL,
    business_finalization_incomplete boolean NOT NULL DEFAULT false,
    phase text NOT NULL DEFAULT 'pending',
    normal_attempts integer NOT NULL DEFAULT 0,
    finalize_attempts integer NOT NULL DEFAULT 0,
    current_attempt_id uuid NULL,
    ownership_token uuid NULL,
    ownership_kind text NULL,
    ownership_until timestamptz NULL,
    attempt_deadline timestamptz NULL,
    available_after timestamptz NOT NULL DEFAULT clock_timestamp(),
    wake_generation bigint NOT NULL DEFAULT 1,
    bridge_token uuid NULL,
    bridge_until timestamptz NULL,
    vendor_job_id text NULL,
    handoff_check_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    probe_after timestamptz NULL,
    unsuccessful_probes integer NOT NULL DEFAULT 0,
    last_error text NULL,
    quarantine_reason text NULL,
    terminal_reason text NULL,
    processed_at timestamptz NULL,
    dead_lettered_at timestamptz NULL,
    CONSTRAINT ux_background_jobs_tenant_id_id UNIQUE (tenant_id, id),
    CONSTRAINT ux_background_jobs_recipient UNIQUE (recipient_id),
    CONSTRAINT ck_background_jobs_tenant CHECK (tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid, '00000000-0000-7000-8000-000000000002'::uuid)),
CONSTRAINT fk_background_jobs_tenant FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE RESTRICT,
CONSTRAINT ck_background_jobs_organization CHECK ((organization_id IS NULL OR organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
CONSTRAINT fk_background_jobs_organization FOREIGN KEY (tenant_id, organization_id) REFERENCES organizations (tenant_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_background_jobs_parent FOREIGN KEY (tenant_id, parent_job_id)
        REFERENCES background_jobs (tenant_id, id) ON DELETE RESTRICT,
    CONSTRAINT ck_background_jobs_ids CHECK (uuid_extract_version(id) IS NOT DISTINCT FROM 7
        AND (causal_actor_user_id IS NULL OR causal_actor_user_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND (causation_event_id IS NULL OR causation_event_id <> '00000000-0000-0000-0000-000000000000'::uuid)
        AND (ownership_token IS NULL OR ownership_token <> '00000000-0000-0000-0000-000000000000'::uuid) AND (bridge_token IS NULL OR bridge_token <> '00000000-0000-0000-0000-000000000000'::uuid)
        AND (operation_id IS NULL OR operation_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND parent_job_id IS DISTINCT FROM id),
    CONSTRAINT ck_background_jobs_names CHECK ((length(definition_key) <= 150 AND definition_key COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*\.v[1-9][0-9]*$')
        AND (length(queue) <= 50 AND queue COLLATE "C" ~ '^[a-z][a-z0-9_]*$')
        AND (capacity_group IS NULL OR (length(capacity_group) <= 150 AND capacity_group COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*$'))),
    CONSTRAINT ck_background_jobs_profile CHECK (profile IN ('transactional', 'external')
        AND (profile <> 'external' OR capacity_group IS NOT NULL)),
    CONSTRAINT ck_background_jobs_parameters CHECK (
        octet_length(parameters) <= 262144 AND parameters IS JSON OBJECT WITH UNIQUE KEYS),
    CONSTRAINT ck_background_jobs_trace CHECK (
        traceparent COLLATE "C" ~ '^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$'
        AND substring(traceparent FROM 4 FOR 32) <> repeat('0', 32)
        AND substring(traceparent FROM 37 FOR 16) <> repeat('0', 16)),
    CONSTRAINT ck_background_jobs_plan CHECK (
        (plan IS NULL AND plan_fingerprint IS NULL AND prepared_at IS NULL AND operation_id IS NULL)
        OR (profile = 'external' AND plan IS NOT NULL AND plan_fingerprint IS NOT NULL
            AND prepared_at IS NOT NULL AND operation_id IS NOT NULL
            AND octet_length(plan) <= 65536 AND plan IS JSON OBJECT WITH UNIQUE KEYS
            AND plan_fingerprint COLLATE "C" ~ '^[0-9a-f]{64}$')),
    CONSTRAINT ck_background_jobs_finalization CHECK (
        (finalization_status IS NULL AND finalization_reason IS NULL AND final_outcome_attempt_id IS NULL)
        OR (profile = 'external' AND plan IS NOT NULL AND final_outcome_attempt_id IS NOT NULL
            AND finalization_status IS NOT NULL AND finalization_reason IS NOT NULL
            AND ((finalization_status = 'succeeded' AND finalization_reason = 'none')
                 OR (finalization_status = 'failed' AND finalization_reason IN
                     ('external_failed', 'external_cancelled', 'normal_attempts_exhausted', 'permanent_failure'))))),
    CONSTRAINT ck_background_jobs_phase CHECK (phase IN ('pending', 'preparing', 'prepared', 'executing',
        'reconciling', 'finalize_pending', 'finalizing', 'terminal_pending', 'completed', 'quarantined')),
    CONSTRAINT ck_background_jobs_counts CHECK (
        normal_attempts BETWEEN 0 AND 6 AND finalize_attempts BETWEEN 0 AND 6
        AND unsuccessful_probes BETWEEN 0 AND 6 AND wake_generation > 0),
    CONSTRAINT ck_background_jobs_ownership CHECK (
        (ownership_token IS NULL AND ownership_kind IS NULL AND ownership_until IS NULL)
        OR (ownership_token IS NOT NULL AND ownership_kind IS NOT NULL AND ownership_kind IN ('routing', 'execution', 'recovery')
            AND ownership_until IS NOT NULL)),
    CONSTRAINT ck_background_jobs_bridge CHECK (
        (bridge_token IS NULL AND bridge_until IS NULL) OR (bridge_token IS NOT NULL AND bridge_until IS NOT NULL)),
    CONSTRAINT ck_background_jobs_vendor CHECK (vendor_job_id IS NULL OR
        (length(vendor_job_id) <= 20 AND vendor_job_id COLLATE "C" ~ '^[1-9][0-9]*$')),
    CONSTRAINT ck_background_jobs_errors CHECK ((last_error IS NULL OR
        (octet_length(last_error) <= 256 AND last_error IN ('deployment_mismatch', 'capacity_unavailable', 'concurrency_conflict', 'rate_limited', 'dependency_unavailable', 'audit_unavailable', 'unexpected_fault', 'permanent_failure', 'lease_lost', 'deadline_exceeded', 'shutdown', 'unknown_outcome', 'invalid_control', 'finalize_refused', 'finalize_exhausted')))
        AND (quarantine_reason IS NULL OR quarantine_reason IN ('unknown_outcome', 'probe_exhausted', 'invalid_control'))
        AND (terminal_reason IS NULL OR terminal_reason IN ('retired_definition', 'invalid_envelope', 'permanent_failure', 'retry_exhausted', 'external_retry_forbidden', 'finalize_refused', 'finalize_exhausted'))),
    CONSTRAINT ck_background_jobs_state CHECK (
        (phase <> 'completed' OR processed_at IS NOT NULL)
        AND (processed_at IS NULL OR (phase = 'completed' AND dead_lettered_at IS NULL AND terminal_reason IS NULL))
        AND (dead_lettered_at IS NULL OR (phase = 'terminal_pending' AND terminal_reason IS NOT NULL AND processed_at IS NULL))
        AND ((phase = 'terminal_pending') = (terminal_reason IS NOT NULL))
        AND ((phase = 'quarantined') = (quarantine_reason IS NOT NULL))
        AND (phase NOT IN ('finalize_pending', 'finalizing') OR finalization_status IS NOT NULL)
        AND (phase NOT IN ('preparing', 'prepared') OR profile = 'external')
        AND (phase <> 'preparing' OR plan IS NULL)
        AND (phase <> 'prepared' OR plan IS NOT NULL)
        AND (phase <> 'executing' OR profile = 'transactional' OR plan IS NOT NULL)
        AND (phase NOT IN ('preparing', 'prepared', 'executing', 'finalizing')
            OR (ownership_kind = 'execution' AND ownership_token IS NOT NULL AND current_attempt_id IS NOT NULL))
        AND (phase <> 'reconciling' OR current_attempt_id IS NOT NULL)
        AND (NOT business_finalization_incomplete OR (plan IS NOT NULL AND dead_lettered_at IS NOT NULL))
        AND (processed_at IS NULL AND dead_lettered_at IS NULL OR ownership_token IS NULL)),
    CONSTRAINT ck_background_jobs_time CHECK (isfinite(original_due_at) AND isfinite(created_at)
        AND isfinite(available_after) AND isfinite(handoff_check_at)
        AND (ownership_until IS NULL OR isfinite(ownership_until))
        AND (attempt_deadline IS NULL OR isfinite(attempt_deadline))
        AND (bridge_until IS NULL OR isfinite(bridge_until))
        AND (probe_after IS NULL OR isfinite(probe_after))
        AND (prepared_at IS NULL OR isfinite(prepared_at))
        AND (processed_at IS NULL OR isfinite(processed_at))
        AND (dead_lettered_at IS NULL OR isfinite(dead_lettered_at)))
);
CREATE TABLE background_job_attempts (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    organization_id uuid NULL,
    job_id uuid NOT NULL,
    stage text NOT NULL,
    ordinal integer NOT NULL,
    admission_token uuid NOT NULL,
    admitted_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    deadline timestamptz NOT NULL,
    final_outcome_attempt_id uuid NULL,
    plan_fingerprint text NULL,
    operation_id uuid NULL,
    execute_intent_at timestamptz NULL,
    outcome text NULL,
    outcome_kind text NULL,
    outcome_at timestamptz NULL,
    quiescence_id uuid NULL,
    quiescence_kind text NULL,
    quiescent_at timestamptz NULL,
    no_start_at timestamptz NULL,
    transactional_cleanup_at timestamptz NULL,
    failure_policy text NULL,
    CONSTRAINT ux_background_job_attempts_tenant_job_id UNIQUE (tenant_id, job_id, id),
    CONSTRAINT ux_background_job_attempts_stage_ordinal UNIQUE (job_id, stage, ordinal),
    CONSTRAINT ck_background_job_attempts_tenant CHECK (tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid, '00000000-0000-7000-8000-000000000002'::uuid)),
CONSTRAINT fk_background_job_attempts_tenant FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE RESTRICT,
CONSTRAINT ck_background_job_attempts_organization CHECK ((organization_id IS NULL OR organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
CONSTRAINT fk_background_job_attempts_organization FOREIGN KEY (tenant_id, organization_id) REFERENCES organizations (tenant_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_background_job_attempts_job FOREIGN KEY (tenant_id, job_id)
        REFERENCES background_jobs (tenant_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_background_job_attempts_outcome FOREIGN KEY (tenant_id, job_id, final_outcome_attempt_id)
        REFERENCES background_job_attempts (tenant_id, job_id, id) ON DELETE RESTRICT,
    CONSTRAINT ck_background_job_attempts_identity CHECK (uuid_extract_version(id) IS NOT DISTINCT FROM 7
        AND admission_token <> '00000000-0000-0000-0000-000000000000'::uuid AND stage IN ('normal', 'finalize') AND ordinal BETWEEN 1 AND 6
        AND ((stage = 'normal' AND final_outcome_attempt_id IS NULL)
             OR (stage = 'finalize' AND final_outcome_attempt_id IS NOT NULL))),
    CONSTRAINT ck_background_job_attempts_plan CHECK (
        (plan_fingerprint IS NULL AND operation_id IS NULL)
        OR (plan_fingerprint IS NOT NULL AND operation_id IS NOT NULL AND operation_id <> '00000000-0000-0000-0000-000000000000'::uuid
            AND plan_fingerprint COLLATE "C" ~ '^[0-9a-f]{64}$')),
    CONSTRAINT ck_background_job_attempts_execute CHECK (execute_intent_at IS NULL OR
        (stage = 'normal' AND plan_fingerprint IS NOT NULL AND no_start_at IS NULL)),
    CONSTRAINT ck_background_job_attempts_outcome CHECK (
        (outcome IS NULL AND outcome_kind IS NULL AND outcome_at IS NULL)
        OR (stage = 'normal' AND outcome IS NOT NULL AND outcome_kind IS NOT NULL AND outcome_kind IN ('succeeded', 'failed', 'cancelled')
            AND outcome_at IS NOT NULL AND execute_intent_at IS NOT NULL
            AND octet_length(outcome) <= 65536 AND outcome IS JSON OBJECT WITH UNIQUE KEYS
            AND quiescent_at IS NOT NULL)),
    CONSTRAINT ck_background_job_attempts_failure_policy CHECK (((failure_policy IS NULL
        AND (outcome_kind IS NULL OR outcome_kind='succeeded'))
        OR (stage='normal' AND outcome IS NOT NULL AND outcome_at IS NOT NULL AND execute_intent_at IS NOT NULL
            AND quiescent_at IS NOT NULL AND no_start_at IS NULL AND transactional_cleanup_at IS NULL
            AND failure_policy IS NOT NULL AND ((outcome_kind='failed'
                AND failure_policy IN ('permanent','transient_repeatable','transient_not_repeatable'))
                OR (outcome_kind='cancelled' AND failure_policy IN ('transient_repeatable','transient_not_repeatable'))))) IS TRUE),
    CONSTRAINT ck_background_job_attempts_quiescence CHECK (
        (quiescence_id IS NULL AND quiescence_kind IS NULL AND quiescent_at IS NULL)
        OR (stage = 'normal' AND quiescence_id IS NOT NULL AND quiescence_id <> '00000000-0000-0000-0000-000000000000'::uuid
            AND quiescence_kind IS NOT NULL AND quiescence_kind IN ('provider_fenced', 'execution_terminated')
            AND quiescent_at IS NOT NULL AND execute_intent_at IS NOT NULL)),
    CONSTRAINT ck_background_job_attempts_no_start CHECK (no_start_at IS NULL OR
        (stage = 'normal' AND execute_intent_at IS NULL AND outcome IS NULL AND quiescent_at IS NULL)),
    CONSTRAINT ck_background_job_attempts_transactional_cleanup CHECK (
        transactional_cleanup_at IS NULL OR (stage='normal' AND isfinite(transactional_cleanup_at)
            AND transactional_cleanup_at>=admitted_at AND plan_fingerprint IS NULL AND operation_id IS NULL
            AND execute_intent_at IS NULL AND outcome IS NULL AND outcome_kind IS NULL AND outcome_at IS NULL
            AND quiescence_id IS NULL AND quiescence_kind IS NULL AND quiescent_at IS NULL AND no_start_at IS NULL)),
    CONSTRAINT ck_background_job_attempts_time CHECK (isfinite(admitted_at) AND isfinite(deadline)
        AND deadline > admitted_at AND deadline <= admitted_at + interval '24 hours'
        AND (execute_intent_at IS NULL OR isfinite(execute_intent_at))
        AND (outcome_at IS NULL OR isfinite(outcome_at))
        AND (quiescent_at IS NULL OR isfinite(quiescent_at))
        AND (no_start_at IS NULL OR isfinite(no_start_at)))
);
ALTER TABLE background_jobs ADD CONSTRAINT fk_background_jobs_current_attempt
    FOREIGN KEY (tenant_id, id, current_attempt_id)
    REFERENCES background_job_attempts (tenant_id, job_id, id) ON DELETE RESTRICT
    DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE background_jobs ADD CONSTRAINT fk_background_jobs_final_outcome
    FOREIGN KEY (tenant_id, id, final_outcome_attempt_id)
    REFERENCES background_job_attempts (tenant_id, job_id, id) ON DELETE RESTRICT
    DEFERRABLE INITIALLY DEFERRED;
CREATE TABLE background_job_capacity (
    tenant_id uuid NOT NULL,
    capacity_group text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT pk_background_job_capacity PRIMARY KEY (tenant_id, capacity_group),
    CONSTRAINT ck_background_job_capacity_tenant CHECK (tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid, '00000000-0000-7000-8000-000000000002'::uuid)),
CONSTRAINT fk_background_job_capacity_tenant FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE RESTRICT,
    CONSTRAINT ck_background_job_capacity_group CHECK ((length(capacity_group) <= 150 AND capacity_group COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*$') AND isfinite(created_at))
);
CREATE TABLE background_job_reservations (
    tenant_id uuid NOT NULL,
    capacity_group text NOT NULL,
    job_id uuid NOT NULL,
    attempt_id uuid NOT NULL,
    reserved_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    released_at timestamptz NULL,
    release_reason text NULL,
    CONSTRAINT pk_background_job_reservations PRIMARY KEY (tenant_id, job_id, attempt_id),
    CONSTRAINT fk_background_job_reservations_capacity FOREIGN KEY (tenant_id, capacity_group)
        REFERENCES background_job_capacity (tenant_id, capacity_group) ON DELETE RESTRICT,
    CONSTRAINT fk_background_job_reservations_attempt FOREIGN KEY (tenant_id, job_id, attempt_id)
        REFERENCES background_job_attempts (tenant_id, job_id, id) ON DELETE RESTRICT,
    CONSTRAINT ck_background_job_reservations_reserved CHECK (isfinite(reserved_at)),
    CONSTRAINT ck_background_job_reservations_release CHECK (
        (released_at IS NULL AND release_reason IS NULL)
        OR (released_at IS NOT NULL AND release_reason IS NOT NULL AND release_reason IN ('completed', 'never_started', 'quiescent', 'transactional_rollback')
            AND isfinite(released_at) AND released_at >= reserved_at))
);
CREATE TABLE background_job_recurrences (
    recurrence_key text NOT NULL,
    revision bigint NOT NULL,
    manifest_hash text NOT NULL,
    target_definition_key text NOT NULL,
    schedule text NOT NULL,
    activates_at timestamptz NOT NULL,
    anchor_at timestamptz NOT NULL,
    period_microseconds bigint NOT NULL,
    jitter_microseconds bigint NOT NULL,
    recipient_policy text NOT NULL,
    misfire_policy text NOT NULL DEFAULT 'coalesce_latest',
    superseded_at timestamptz NULL,
    next_scheduled_at timestamptz NOT NULL,
    available_after timestamptz NOT NULL DEFAULT clock_timestamp(),
    ownership_token uuid NULL,
    ownership_until timestamptz NULL,
    last_error text NULL,
    quarantined_at timestamptz NULL,
    CONSTRAINT pk_background_job_recurrences PRIMARY KEY (recurrence_key, revision),
    CONSTRAINT ck_background_job_recurrences_manifest CHECK (
        (length(recurrence_key) <= 150 AND recurrence_key COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*$') AND (length(target_definition_key) <= 150 AND target_definition_key COLLATE "C" ~ '^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*\.v[1-9][0-9]*$')
        AND revision > 0 AND manifest_hash COLLATE "C" ~ '^[0-9a-f]{64}$'
        AND schedule IN ('interval', 'daily') AND misfire_policy = 'coalesce_latest'
        AND period_microseconds BETWEEN 60000000 AND 31622400000000
        AND (schedule <> 'daily' OR period_microseconds = 86400000000)
        AND jitter_microseconds BETWEEN 0 AND LEAST(period_microseconds, 7200000000)
        AND recipient_policy IN ('provisioned_non_archived_tenants', 'serving_tenants', 'serving_organizations')),
    CONSTRAINT ck_background_job_recurrences_time CHECK (isfinite(activates_at) AND isfinite(anchor_at)
        AND isfinite(next_scheduled_at) AND next_scheduled_at >= activates_at AND isfinite(available_after)
        AND (superseded_at IS NULL OR (isfinite(superseded_at) AND superseded_at >= activates_at))
        AND (quarantined_at IS NULL OR isfinite(quarantined_at))),
    CONSTRAINT ck_background_job_recurrences_lease CHECK (
        (ownership_token IS NULL AND ownership_until IS NULL)
        OR (ownership_token IS NOT NULL AND ownership_token <> '00000000-0000-0000-0000-000000000000'::uuid AND ownership_until IS NOT NULL AND isfinite(ownership_until))),
    CONSTRAINT ck_background_job_recurrences_error CHECK (last_error IS NULL OR last_error IN ('deployment_mismatch', 'capacity_unavailable', 'concurrency_conflict', 'rate_limited', 'dependency_unavailable', 'audit_unavailable', 'unexpected_fault', 'permanent_failure', 'lease_lost', 'deadline_exceeded', 'shutdown', 'unknown_outcome', 'invalid_control', 'finalize_refused', 'finalize_exhausted'))
);
CREATE TABLE background_job_occurrences (
    id uuid PRIMARY KEY,
    recurrence_key text NOT NULL,
    revision bigint NOT NULL,
    manifest_hash text NOT NULL,
    target_definition_key text NOT NULL,
    recipient_policy text NOT NULL,
    scheduled_at timestamptz NOT NULL,
    jitter_microseconds bigint NOT NULL,
    skipped_slots bigint NOT NULL,
    bounds_frozen_at timestamptz NULL,
    upper_tenant_id uuid NULL,
    upper_organization_id uuid NULL,
    after_tenant_id uuid NULL,
    after_organization_id uuid NULL,
    available_after timestamptz NOT NULL DEFAULT clock_timestamp(),
    ownership_token uuid NULL,
    ownership_until timestamptz NULL,
    completed_at timestamptz NULL,
    last_error text NULL,
    quarantined_at timestamptz NULL,
    CONSTRAINT ux_background_job_occurrences_slot UNIQUE (recurrence_key, scheduled_at),
    CONSTRAINT fk_background_job_occurrences_recurrence FOREIGN KEY (recurrence_key, revision)
        REFERENCES background_job_recurrences (recurrence_key, revision) ON DELETE RESTRICT,
    CONSTRAINT ck_background_job_occurrences_identity CHECK (uuid_extract_version(id) IS NOT DISTINCT FROM 7 AND skipped_slots >= 0),
    CONSTRAINT ck_background_job_occurrences_bounds CHECK (
        (bounds_frozen_at IS NOT NULL OR (upper_tenant_id IS NULL AND upper_organization_id IS NULL
            AND after_tenant_id IS NULL AND after_organization_id IS NULL AND completed_at IS NULL))
        AND (upper_organization_id IS NULL OR upper_tenant_id IS NOT NULL)
        AND (after_organization_id IS NULL OR after_tenant_id IS NOT NULL)
        AND (after_tenant_id IS NULL OR (upper_tenant_id IS NOT NULL
            AND ROW(after_tenant_id, COALESCE(after_organization_id, '00000000-0000-0000-0000-000000000000'::uuid))
                <= ROW(upper_tenant_id, COALESCE(upper_organization_id, '00000000-0000-0000-0000-000000000000'::uuid))))
        AND (recipient_policy = 'serving_organizations' OR (upper_organization_id IS NULL AND after_organization_id IS NULL))
        AND (upper_tenant_id IS NULL OR upper_tenant_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND (upper_organization_id IS NULL OR upper_organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)
        AND (after_tenant_id IS NULL OR after_tenant_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND (after_organization_id IS NULL OR after_organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
    CONSTRAINT ck_background_job_occurrences_lease CHECK (
        (ownership_token IS NULL AND ownership_until IS NULL)
        OR (ownership_token IS NOT NULL AND ownership_token <> '00000000-0000-0000-0000-000000000000'::uuid AND ownership_until IS NOT NULL AND isfinite(ownership_until))),
    CONSTRAINT ck_background_job_occurrences_error CHECK (last_error IS NULL OR last_error IN ('deployment_mismatch', 'capacity_unavailable', 'concurrency_conflict', 'rate_limited', 'dependency_unavailable', 'audit_unavailable', 'unexpected_fault', 'permanent_failure', 'lease_lost', 'deadline_exceeded', 'shutdown', 'unknown_outcome', 'invalid_control', 'finalize_refused', 'finalize_exhausted')),
    CONSTRAINT ck_background_job_occurrences_time CHECK (isfinite(scheduled_at) AND isfinite(available_after)
        AND (bounds_frozen_at IS NULL OR isfinite(bounds_frozen_at))
        AND (completed_at IS NULL OR isfinite(completed_at))
        AND (quarantined_at IS NULL OR isfinite(quarantined_at)))
);
CREATE TABLE background_job_recipients (
    id uuid PRIMARY KEY,
    occurrence_id uuid NOT NULL,
    tenant_id uuid NOT NULL,
    organization_id uuid NULL,
    recurrence_key text NOT NULL,
    revision bigint NOT NULL,
    manifest_hash text NOT NULL,
    target_definition_key text NOT NULL,
    recipient_policy text NOT NULL,
    scheduled_at timestamptz NOT NULL,
    due_at timestamptz NOT NULL,
    available_after timestamptz NOT NULL DEFAULT clock_timestamp(),
    ownership_token uuid NULL,
    ownership_until timestamptz NULL,
    accepted_job_id uuid NULL,
    accepted_at timestamptz NULL,
    skipped_at timestamptz NULL,
    skipped_reason text NULL,
    last_error text NULL,
    quarantined_at timestamptz NULL,
    CONSTRAINT ux_background_job_recipients_tenant_id_id UNIQUE (tenant_id, id),
    CONSTRAINT ux_background_job_recipients_route UNIQUE NULLS NOT DISTINCT (occurrence_id, tenant_id, organization_id),
    CONSTRAINT ck_background_job_recipients_tenant CHECK (tenant_id NOT IN ('00000000-0000-0000-0000-000000000000'::uuid, '00000000-0000-7000-8000-000000000002'::uuid)),
CONSTRAINT fk_background_job_recipients_tenant FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE RESTRICT,
CONSTRAINT ck_background_job_recipients_organization CHECK ((organization_id IS NULL OR organization_id <> '00000000-0000-0000-0000-000000000000'::uuid)),
CONSTRAINT fk_background_job_recipients_organization FOREIGN KEY (tenant_id, organization_id) REFERENCES organizations (tenant_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_background_job_recipients_occurrence FOREIGN KEY (occurrence_id)
        REFERENCES background_job_occurrences (id) ON DELETE RESTRICT,
    CONSTRAINT fk_background_job_recipients_job FOREIGN KEY (tenant_id, accepted_job_id)
        REFERENCES background_jobs (tenant_id, id) ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED,
    CONSTRAINT ck_background_job_recipients_identity CHECK (uuid_extract_version(id) IS NOT DISTINCT FROM 7),
    CONSTRAINT ck_background_job_recipients_lease CHECK (
        (ownership_token IS NULL AND ownership_until IS NULL)
        OR (ownership_token IS NOT NULL AND ownership_token <> '00000000-0000-0000-0000-000000000000'::uuid AND ownership_until IS NOT NULL AND isfinite(ownership_until))),
    CONSTRAINT ck_background_job_recipients_receipt CHECK (
        (accepted_job_id IS NULL AND accepted_at IS NULL)
        OR (accepted_job_id IS NOT NULL AND accepted_at IS NOT NULL AND skipped_at IS NULL)),
    CONSTRAINT ck_background_job_recipients_skip CHECK (
        (skipped_at IS NULL AND skipped_reason IS NULL)
        OR (skipped_at IS NOT NULL AND skipped_reason IS NOT NULL AND skipped_reason IN ('ineligible', 'deleted') AND accepted_job_id IS NULL)),
    CONSTRAINT ck_background_job_recipients_error CHECK (last_error IS NULL OR last_error IN ('deployment_mismatch', 'capacity_unavailable', 'concurrency_conflict', 'rate_limited', 'dependency_unavailable', 'audit_unavailable', 'unexpected_fault', 'permanent_failure', 'lease_lost', 'deadline_exceeded', 'shutdown', 'unknown_outcome', 'invalid_control', 'finalize_refused', 'finalize_exhausted')),
    CONSTRAINT ck_background_job_recipients_time CHECK (isfinite(scheduled_at) AND isfinite(due_at)
        AND due_at >= scheduled_at AND isfinite(available_after)
        AND (accepted_at IS NULL OR isfinite(accepted_at))
        AND (skipped_at IS NULL OR isfinite(skipped_at))
        AND (quarantined_at IS NULL OR isfinite(quarantined_at)))
);
ALTER TABLE background_jobs ADD CONSTRAINT fk_background_jobs_recipient
    FOREIGN KEY (tenant_id, recipient_id) REFERENCES background_job_recipients (tenant_id, id)
    ON DELETE RESTRICT;

CREATE FUNCTION public.fn_background_job_no_delete() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
BEGIN
    RAISE EXCEPTION 'background job history cannot be removed (%)', TG_TABLE_NAME USING ERRCODE = '23514';
END;
$$;
CREATE FUNCTION public.fn_background_jobs_envelope() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE parent_org uuid; recipient record;
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF ROW(NEW.id, NEW.tenant_id, NEW.organization_id, NEW.definition_key, NEW.profile,
               NEW.queue, NEW.capacity_group, NEW.parameters, NEW.original_due_at, NEW.created_at,
               NEW.traceparent, NEW.causal_actor_user_id, NEW.causation_event_id, NEW.parent_job_id, NEW.recipient_id)
            IS DISTINCT FROM
           ROW(OLD.id, OLD.tenant_id, OLD.organization_id, OLD.definition_key, OLD.profile,
               OLD.queue, OLD.capacity_group, OLD.parameters, OLD.original_due_at, OLD.created_at,
               OLD.traceparent, OLD.causal_actor_user_id, OLD.causation_event_id, OLD.parent_job_id, OLD.recipient_id) THEN
            RAISE EXCEPTION 'job envelope is immutable' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;
    IF NEW.phase <> 'pending' OR NEW.normal_attempts <> 0 OR NEW.finalize_attempts <> 0
       OR NEW.wake_generation <> 1 OR NEW.current_attempt_id IS NOT NULL OR NEW.ownership_token IS NOT NULL
       OR NEW.bridge_token IS NOT NULL OR NEW.vendor_job_id IS NOT NULL OR NEW.plan IS NOT NULL
       OR NEW.finalization_status IS NOT NULL OR NEW.processed_at IS NOT NULL OR NEW.dead_lettered_at IS NOT NULL
       OR NEW.terminal_reason IS NOT NULL OR NEW.quarantine_reason IS NOT NULL OR NEW.attempt_deadline IS NOT NULL
       OR NEW.probe_after IS NOT NULL OR NEW.unsuccessful_probes <> 0 OR NEW.last_error IS NOT NULL
       OR NEW.business_finalization_incomplete THEN
        RAISE EXCEPTION 'job insert accepts only a new envelope' USING ERRCODE = '23514';
    END IF;
    NEW.created_at := clock_timestamp();
    NEW.available_after := NEW.original_due_at;
    NEW.handoff_check_at := NEW.created_at;
    IF NEW.parent_job_id IS NOT NULL THEN
        SELECT parent.organization_id INTO parent_org FROM public.background_jobs AS parent
        WHERE parent.tenant_id = NEW.tenant_id AND parent.id = NEW.parent_job_id FOR KEY SHARE;
        IF NOT FOUND OR parent_org IS DISTINCT FROM NEW.organization_id THEN
            RAISE EXCEPTION 'job parent scope is unavailable or mismatched' USING ERRCODE = '23514';
        END IF;
    END IF;
    IF NEW.recipient_id IS NOT NULL THEN
        SELECT r.organization_id, r.target_definition_key, r.due_at, r.ownership_until,
               r.accepted_job_id, r.skipped_at, r.quarantined_at
          INTO recipient FROM public.background_job_recipients r
          WHERE r.tenant_id = NEW.tenant_id AND r.id = NEW.recipient_id FOR KEY SHARE;
        IF NOT FOUND OR recipient.organization_id IS DISTINCT FROM NEW.organization_id
           OR recipient.target_definition_key <> NEW.definition_key OR recipient.due_at <> NEW.original_due_at
           OR recipient.ownership_until IS NULL OR recipient.ownership_until <= clock_timestamp()
           OR recipient.accepted_job_id IS NOT NULL OR recipient.skipped_at IS NOT NULL
           OR recipient.quarantined_at IS NOT NULL THEN
            RAISE EXCEPTION 'job recipient is unavailable or mismatched' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_jobs_transition() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE attempt record; final_attempt record; admission boolean;
    expected_status text; expected_reason text; expected_terminal text; recovery_cycle boolean := false;
BEGIN
    SELECT NULL::text AS stage, NULL::timestamptz AS execute_intent_at, NULL::timestamptz AS quiescent_at,
           NULL::timestamptz AS no_start_at, NULL::text AS outcome_kind, NULL::text AS failure_policy, NULL::text AS plan_fingerprint,
           NULL::uuid AS operation_id, NULL::integer AS ordinal, NULL::timestamptz AS deadline,
           NULL::uuid AS organization_id, NULL::uuid AS admission_token INTO attempt;
    IF OLD.processed_at IS NOT NULL OR OLD.dead_lettered_at IS NOT NULL OR OLD.phase = 'quarantined' THEN
        IF NEW IS DISTINCT FROM OLD THEN
            RAISE EXCEPTION 'completed or quarantined job is frozen' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;
    IF OLD.terminal_reason IS NOT NULL AND NEW.terminal_reason IS DISTINCT FROM OLD.terminal_reason THEN
        RAISE EXCEPTION 'a terminal request retains its original reason' USING ERRCODE='23514';
    END IF;
    IF (OLD.plan IS NOT NULL AND ROW(NEW.plan, NEW.plan_fingerprint, NEW.prepared_at, NEW.operation_id)
            IS DISTINCT FROM ROW(OLD.plan, OLD.plan_fingerprint, OLD.prepared_at, OLD.operation_id))
       OR (OLD.finalization_status IS NOT NULL AND
           ROW(NEW.final_outcome_attempt_id, NEW.finalization_status, NEW.finalization_reason)
            IS DISTINCT FROM ROW(OLD.final_outcome_attempt_id, OLD.finalization_status, OLD.finalization_reason)) THEN
        RAISE EXCEPTION 'job checkpoints are write-once' USING ERRCODE = '23514';
    END IF;
    admission := NEW.normal_attempts <> OLD.normal_attempts OR NEW.finalize_attempts <> OLD.finalize_attempts;
    IF NOT admission AND (NEW.unsuccessful_probes < OLD.unsuccessful_probes
        OR NEW.unsuccessful_probes > OLD.unsuccessful_probes + 1) THEN
        RAISE EXCEPTION 'recovery probes advance one bounded receipt at a time' USING ERRCODE = '23514';
    END IF;
    IF admission THEN
        IF current_user = 'learnstack_outbox_admin' OR OLD.ownership_kind IS DISTINCT FROM 'routing'
           OR OLD.ownership_until <= clock_timestamp() OR OLD.available_after > clock_timestamp()
           OR NEW.current_attempt_id IS NULL OR NEW.current_attempt_id IS NOT DISTINCT FROM OLD.current_attempt_id
           OR NOT ((OLD.phase = 'pending' AND NEW.normal_attempts = OLD.normal_attempts + 1
                    AND NEW.finalize_attempts = OLD.finalize_attempts
                    AND NEW.phase = (CASE WHEN NEW.profile = 'transactional' THEN 'executing'
                        WHEN NEW.plan IS NULL THEN 'preparing' ELSE 'prepared' END))
                OR (OLD.phase = 'finalize_pending' AND NEW.finalize_attempts = OLD.finalize_attempts + 1
                    AND NEW.normal_attempts = OLD.normal_attempts AND NEW.phase = 'finalizing')) THEN
            RAISE EXCEPTION 'invalid counted job admission' USING ERRCODE = '23514';
        END IF;
        SELECT a.stage, a.ordinal, a.admission_token, a.deadline INTO attempt
          FROM public.background_job_attempts a
          WHERE a.tenant_id = NEW.tenant_id AND a.job_id = NEW.id AND a.id = NEW.current_attempt_id;
        IF NOT FOUND OR attempt.admission_token <> OLD.ownership_token
           OR attempt.stage <> (CASE WHEN NEW.phase = 'finalizing' THEN 'finalize' ELSE 'normal' END)
           OR attempt.ordinal <> (CASE WHEN NEW.phase = 'finalizing' THEN NEW.finalize_attempts ELSE NEW.normal_attempts END)
           OR NEW.attempt_deadline IS DISTINCT FROM attempt.deadline THEN
            RAISE EXCEPTION 'admission requires the matching attempt receipt' USING ERRCODE = '23514';
        END IF;
        NEW.ownership_kind := 'execution';
        NEW.unsuccessful_probes := 0;
        NEW.ownership_until := LEAST(OLD.ownership_until, attempt.deadline);
    ELSIF NEW.current_attempt_id IS DISTINCT FROM OLD.current_attempt_id
          OR NEW.attempt_deadline IS DISTINCT FROM OLD.attempt_deadline THEN
        RAISE EXCEPTION 'attempt identity changes only with admission' USING ERRCODE = '23514';
    END IF;
    IF NEW.current_attempt_id IS NOT NULL THEN
        SELECT a.stage, a.execute_intent_at, a.quiescent_at, a.no_start_at, a.outcome_kind, a.failure_policy,
               a.plan_fingerprint, a.operation_id, a.ordinal, a.deadline, a.organization_id, a.admission_token INTO attempt
          FROM public.background_job_attempts a
          WHERE a.tenant_id = NEW.tenant_id AND a.job_id = NEW.id AND a.id = NEW.current_attempt_id;
        IF NOT FOUND THEN RAISE EXCEPTION 'current attempt unavailable' USING ERRCODE = '23514'; END IF;
    END IF;
    -- A parked external wake is scheduling only. Clearing an owner must
    -- independently reject a still-live lease; the non-NULL takeover guard
    -- below cannot protect a transition whose new token is NULL.
    IF NOT admission AND NEW.profile='external' AND NEW.phase='reconciling' AND NEW.ownership_token IS NULL THEN
        IF NEW.finalization_status IS NOT NULL OR NEW.final_outcome_attempt_id IS NOT NULL OR NEW.finalize_attempts<>0
           OR attempt.stage IS DISTINCT FROM 'normal' OR attempt.ordinal IS DISTINCT FROM NEW.normal_attempts
           OR attempt.deadline IS DISTINCT FROM NEW.attempt_deadline
           OR attempt.organization_id IS DISTINCT FROM NEW.organization_id
           OR NEW.normal_attempts NOT BETWEEN 1 AND 6 OR NEW.capacity_group IS NULL THEN
            RAISE EXCEPTION 'external recovery wake requires the current normal attempt' USING ERRCODE='23514';
        END IF;
        IF OLD.ownership_token IS NOT NULL AND
           (current_user<>'learnstack_outbox_admin' OR OLD.ownership_until>clock_timestamp()
            OR NEW.probe_after IS NULL OR isfinite(NEW.probe_after) IS NOT TRUE
            OR NOT ((OLD.phase IN ('preparing','prepared','executing') AND OLD.ownership_kind='execution'
                     AND OLD.ownership_token=attempt.admission_token)
                 OR (OLD.phase='reconciling' AND OLD.ownership_kind='recovery'
                     AND OLD.ownership_token<>attempt.admission_token))) THEN
            RAISE EXCEPTION 'external recovery wake cannot discard live or unrelated ownership' USING ERRCODE='23514';
        END IF;
        IF OLD.phase='reconciling' AND OLD.ownership_token IS NULL AND OLD.probe_after IS NOT NULL
           AND NEW.probe_after IS DISTINCT FROM OLD.probe_after THEN
            RAISE EXCEPTION 'an unowned recovery wake retains its scheduling cycle' USING ERRCODE='23514';
        END IF;
        recovery_cycle := current_user='learnstack_outbox_admin' AND NEW.probe_after IS NOT NULL
            AND isfinite(NEW.probe_after) AND (OLD.ownership_token IS NOT NULL
                OR (OLD.phase='reconciling' AND OLD.probe_after IS NULL));
    END IF;
    IF current_user = 'learnstack_outbox_admin' AND
       (NEW.processed_at IS DISTINCT FROM OLD.processed_at OR NEW.phase = 'completed'
        OR ROW(NEW.plan, NEW.plan_fingerprint, NEW.prepared_at, NEW.operation_id,
               NEW.final_outcome_attempt_id, NEW.finalization_status, NEW.finalization_reason)
           IS DISTINCT FROM ROW(OLD.plan, OLD.plan_fingerprint, OLD.prepared_at, OLD.operation_id,
               OLD.final_outcome_attempt_id, OLD.finalization_status, OLD.finalization_reason)) THEN
        RAISE EXCEPTION 'control role cannot complete business checkpoints' USING ERRCODE = '23514';
    END IF;
    IF current_user = 'learnstack_app' AND NOT admission THEN
        IF OLD.ownership_kind NOT IN ('execution', 'recovery') OR OLD.ownership_token IS NULL
           OR OLD.ownership_until <= clock_timestamp() THEN
            RAISE EXCEPTION 'checkpoint requires live execution or recovery ownership' USING ERRCODE = '23514';
        END IF;
        IF NEW.phase <> OLD.phase AND NOT
           ((OLD.phase = 'preparing' AND NEW.phase = 'prepared')
            OR (OLD.phase = 'prepared' AND NEW.phase = 'executing')
            OR (OLD.phase IN ('prepared', 'executing', 'reconciling') AND NEW.phase = 'finalize_pending')
            OR (OLD.phase = 'executing' AND OLD.profile = 'transactional' AND NEW.phase = 'completed')
            OR (OLD.phase = 'finalizing' AND NEW.phase IN ('completed', 'terminal_pending'))) THEN
            RAISE EXCEPTION 'invalid app checkpoint transition' USING ERRCODE = '23514';
        END IF;
    ELSIF current_user <> 'learnstack_app' AND NOT admission AND NEW.phase <> OLD.phase THEN
        IF NOT ((NEW.phase = 'reconciling' AND OLD.phase IN ('preparing', 'prepared', 'executing', 'finalizing')
                    AND OLD.ownership_until <= clock_timestamp())
             OR (OLD.phase = 'reconciling' AND NEW.phase IN ('pending', 'finalize_pending'))
             OR (OLD.phase IN ('pending', 'preparing', 'prepared', 'executing', 'reconciling', 'finalize_pending', 'finalizing')
                    AND NEW.phase IN ('terminal_pending', 'quarantined'))) THEN
            RAISE EXCEPTION 'invalid control transition' USING ERRCODE = '23514';
        END IF;
    END IF;
    IF NEW.plan IS NOT NULL AND OLD.plan IS NULL AND
       (OLD.phase <> 'preparing' OR NEW.phase <> 'prepared' OR NEW.prepared_at > clock_timestamp()) THEN
        RAISE EXCEPTION 'plan requires the prepare checkpoint' USING ERRCODE = '23514';
    END IF;
    IF NEW.phase = 'executing' AND OLD.phase = 'prepared' AND
       (OLD.ownership_kind <> 'execution' OR attempt.execute_intent_at IS NULL
        OR attempt.plan_fingerprint IS DISTINCT FROM NEW.plan_fingerprint
        OR attempt.operation_id IS DISTINCT FROM NEW.operation_id) THEN
        RAISE EXCEPTION 'external execute requires durable matching intent' USING ERRCODE = '23514';
    END IF;
    IF NEW.phase IN ('pending', 'finalize_pending', 'terminal_pending') AND OLD.phase <> NEW.phase AND NEW.profile = 'external'
       AND EXISTS (SELECT 1 FROM public.background_job_attempts a WHERE a.tenant_id = NEW.tenant_id
           AND a.job_id = NEW.id AND a.execute_intent_at IS NOT NULL
           AND (a.quiescent_at IS NULL OR a.outcome_kind IS NULL)) THEN
        RAISE EXCEPTION 'unresolved external effects cannot retry or terminalize' USING ERRCODE = '23514';
    END IF;
    IF NEW.finalization_status IS NOT NULL AND OLD.finalization_status IS NULL THEN
        SELECT a.stage, a.ordinal, a.organization_id, a.outcome_kind, a.failure_policy,
               a.quiescent_at, a.no_start_at, a.plan_fingerprint, a.operation_id INTO final_attempt
          FROM public.background_job_attempts a
          WHERE a.tenant_id = NEW.tenant_id AND a.job_id = NEW.id AND a.id = NEW.final_outcome_attempt_id;
        IF NOT FOUND OR NEW.final_outcome_attempt_id IS DISTINCT FROM NEW.current_attempt_id
           OR final_attempt.stage <> 'normal' OR final_attempt.ordinal<>NEW.normal_attempts
           OR final_attempt.organization_id IS DISTINCT FROM NEW.organization_id
           OR final_attempt.plan_fingerprint IS DISTINCT FROM NEW.plan_fingerprint
           OR final_attempt.operation_id IS DISTINCT FROM NEW.operation_id
           OR (final_attempt.quiescent_at IS NULL AND final_attempt.no_start_at IS NULL)
           OR (NEW.finalization_status = 'succeeded' AND final_attempt.outcome_kind IS DISTINCT FROM 'succeeded')
           OR (NEW.finalization_reason = 'external_failed' AND final_attempt.outcome_kind IS DISTINCT FROM 'failed')
           OR (NEW.finalization_reason = 'external_cancelled' AND final_attempt.outcome_kind IS DISTINCT FROM 'cancelled')
           OR NEW.phase <> 'finalize_pending' THEN
            RAISE EXCEPTION 'finalization requires positive selected-attempt evidence' USING ERRCODE = '23514';
        END IF;
        IF final_attempt.outcome_kind='succeeded' THEN
            expected_status:='succeeded'; expected_reason:='none';
        ELSIF final_attempt.outcome_kind='failed' AND final_attempt.failure_policy='permanent' THEN
            expected_status:='failed'; expected_reason:='external_failed';
        ELSIF final_attempt.outcome_kind IN ('failed','cancelled') AND final_attempt.failure_policy='transient_not_repeatable' THEN
            expected_status:='failed';
            expected_reason:=CASE WHEN final_attempt.outcome_kind='failed' THEN 'external_failed' ELSE 'external_cancelled' END;
        ELSIF final_attempt.outcome_kind IN ('failed','cancelled') AND final_attempt.failure_policy='transient_repeatable'
              AND NEW.normal_attempts=6 THEN
            expected_status:='failed'; expected_reason:='normal_attempts_exhausted';
        ELSIF final_attempt.outcome_kind IS NULL AND final_attempt.no_start_at IS NOT NULL
              AND NEW.finalization_status='failed' AND
              (NEW.finalization_reason='permanent_failure' OR (NEW.finalization_reason='normal_attempts_exhausted'
                  AND NEW.normal_attempts=6)) THEN
            expected_status:='failed'; expected_reason:=NEW.finalization_reason;
        ELSE
            RAISE EXCEPTION 'finalization does not match deterministic attempt policy' USING ERRCODE='23514';
        END IF;
        IF ROW(NEW.finalization_status,NEW.finalization_reason) IS DISTINCT FROM ROW(expected_status,expected_reason) THEN
            RAISE EXCEPTION 'finalization status and reason contradict attempt policy' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.profile = 'external'
       AND (NEW.phase = 'pending' OR (admission AND NEW.normal_attempts <> OLD.normal_attempts))
       AND (NEW.finalization_status IS NOT NULL OR EXISTS (
           SELECT 1 FROM public.background_job_attempts a WHERE a.tenant_id = NEW.tenant_id
               AND a.job_id = NEW.id AND a.stage = 'normal' AND a.outcome_kind = 'succeeded')) THEN
        RAISE EXCEPTION 'known final outcome cannot reopen normal execution' USING ERRCODE = '23514';
    END IF;
    IF NEW.profile = 'external'
       AND (NEW.phase = 'pending' OR (admission AND NEW.normal_attempts <> OLD.normal_attempts))
       AND EXISTS (SELECT 1 FROM public.background_job_attempts a WHERE a.tenant_id = NEW.tenant_id
           AND a.job_id = NEW.id AND a.stage = 'normal'
           AND (NOT admission OR a.id IS DISTINCT FROM NEW.current_attempt_id)
           AND a.no_start_at IS NULL AND (a.quiescent_at IS NULL OR a.outcome_kind NOT IN ('failed','cancelled')
               OR a.failure_policy IS DISTINCT FROM 'transient_repeatable')) THEN
        RAISE EXCEPTION 'external retry requires positive prior-attempt evidence' USING ERRCODE = '23514';
    END IF;
    IF NEW.phase = 'completed' AND (NEW.processed_at IS NULL
       OR (NEW.profile = 'external' AND (OLD.phase <> 'finalizing' OR NEW.finalization_status <> 'succeeded'))) THEN
        RAISE EXCEPTION 'successful completion requires its business stage' USING ERRCODE = '23514';
    END IF;
    IF NEW.profile='external' AND NEW.phase='terminal_pending' THEN
        IF NEW.finalization_status IS NOT NULL THEN
            SELECT a.stage,a.ordinal,a.organization_id,a.outcome_kind,a.failure_policy,a.quiescent_at,a.no_start_at,
                   a.plan_fingerprint,a.operation_id INTO final_attempt
              FROM public.background_job_attempts a
              WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id AND a.id=NEW.final_outcome_attempt_id;
            IF NOT FOUND OR final_attempt.stage<>'normal' OR final_attempt.ordinal<>NEW.normal_attempts
               OR final_attempt.organization_id IS DISTINCT FROM NEW.organization_id
               OR final_attempt.plan_fingerprint IS DISTINCT FROM NEW.plan_fingerprint
               OR final_attempt.operation_id IS DISTINCT FROM NEW.operation_id THEN
                RAISE EXCEPTION 'terminal policy requires the exact selected normal attempt' USING ERRCODE='23514';
            END IF;
            expected_terminal:=NULL;
            IF final_attempt.outcome_kind='failed' AND final_attempt.failure_policy='permanent'
               AND NEW.finalization_status='failed' AND NEW.finalization_reason='external_failed' THEN
                expected_terminal:='permanent_failure';
            ELSIF final_attempt.outcome_kind IN ('failed','cancelled')
                  AND final_attempt.failure_policy='transient_not_repeatable' AND NEW.finalization_status='failed'
                  AND NEW.finalization_reason=(CASE WHEN final_attempt.outcome_kind='failed'
                      THEN 'external_failed' ELSE 'external_cancelled' END) THEN
                expected_terminal:='external_retry_forbidden';
            ELSIF final_attempt.outcome_kind IN ('failed','cancelled') AND final_attempt.failure_policy='transient_repeatable'
                  AND NEW.normal_attempts=6 AND NEW.finalization_status='failed'
                  AND NEW.finalization_reason='normal_attempts_exhausted' THEN
                expected_terminal:='retry_exhausted';
            ELSIF final_attempt.outcome_kind IS NULL AND final_attempt.no_start_at IS NOT NULL
                  AND NEW.finalization_status='failed' THEN
                IF NEW.finalization_reason='permanent_failure' THEN expected_terminal:='permanent_failure';
                ELSIF NEW.finalization_reason='normal_attempts_exhausted' AND NEW.normal_attempts=6 THEN
                    expected_terminal:='retry_exhausted';
                END IF;
            ELSIF final_attempt.outcome_kind='succeeded' AND NEW.finalization_status='succeeded'
                  AND NEW.finalization_reason='none' THEN
                expected_terminal:=NULL;
            ELSE
                RAISE EXCEPTION 'terminal selected facts contradict deterministic policy' USING ERRCODE='23514';
            END IF;
            IF NEW.terminal_reason IN ('finalize_refused','finalize_exhausted') THEN
                IF current_user<>'learnstack_outbox_admin' OR NEW.finalize_attempts<1
                   OR (NEW.terminal_reason='finalize_exhausted' AND NEW.finalize_attempts<>6)
                   OR attempt.stage IS DISTINCT FROM 'finalize' THEN
                    RAISE EXCEPTION 'finalizer terminal route requires its separate counted finalization budget' USING ERRCODE='23514';
                END IF;
            ELSIF NEW.terminal_reason IN ('retired_definition','invalid_envelope') THEN
                IF current_user<>'learnstack_outbox_admin' THEN
                    RAISE EXCEPTION 'uninvokable terminal route belongs only to control' USING ERRCODE='23514';
                END IF;
            ELSE
                IF expected_terminal IS NULL OR NEW.terminal_reason IS DISTINCT FROM expected_terminal
                   OR current_user<>'learnstack_app' OR OLD.phase<>'finalizing' OR NEW.dead_lettered_at IS NULL
                   OR NEW.business_finalization_incomplete OR OLD.ownership_kind IS DISTINCT FROM 'execution'
                   OR OLD.ownership_until<=clock_timestamp() OR OLD.attempt_deadline<=clock_timestamp()
                   OR NOT EXISTS (SELECT 1 FROM public.background_job_attempts a
                       WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id AND a.id=NEW.current_attempt_id
                         AND a.organization_id IS NOT DISTINCT FROM NEW.organization_id AND a.stage='finalize'
                         AND a.ordinal=NEW.finalize_attempts AND a.admission_token=OLD.ownership_token
                         AND a.final_outcome_attempt_id=NEW.final_outcome_attempt_id AND a.deadline=OLD.attempt_deadline) THEN
                    RAISE EXCEPTION 'ordinary terminal policy requires live app failure finalization' USING ERRCODE='23514';
                END IF;
            END IF;
        ELSIF NEW.plan IS NOT NULL THEN
            IF current_user<>'learnstack_outbox_admin' OR NEW.terminal_reason NOT IN ('retired_definition','invalid_envelope') THEN
                RAISE EXCEPTION 'prepared work cannot bypass its domain finalizer' USING ERRCODE='23514';
            END IF;
        ELSIF NEW.terminal_reason='external_retry_forbidden' OR NEW.terminal_reason IN ('finalize_refused','finalize_exhausted') THEN
            RAISE EXCEPTION 'terminal policy is missing its selected outcome' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.dead_lettered_at IS NOT NULL AND OLD.dead_lettered_at IS NULL THEN
        -- The request may precede NoStart. Only its first durable completion
        -- requires complete positive no-effect and released-capacity history.
        IF NEW.profile='external' AND NEW.plan IS NULL THEN
            IF (current_user='learnstack_outbox_admin' AND OLD.phase='terminal_pending'
                AND NEW.phase='terminal_pending' AND OLD.terminal_reason IS NOT NULL
                AND OLD.ownership_kind='recovery' AND OLD.ownership_token IS NOT NULL
                AND OLD.ownership_until>clock_timestamp()
                AND NEW.ownership_token=OLD.ownership_token AND NEW.ownership_kind='recovery'
                AND NEW.processed_at IS NULL AND NEW.plan_fingerprint IS NULL
                AND NEW.prepared_at IS NULL AND NEW.operation_id IS NULL
                AND NEW.finalization_status IS NULL AND NEW.finalization_reason IS NULL
                AND NEW.final_outcome_attempt_id IS NULL AND NEW.finalize_attempts=0
                AND NOT NEW.business_finalization_incomplete) IS NOT TRUE THEN
                RAISE EXCEPTION 'no-plan terminal completion requires its exact live control owner' USING ERRCODE='23514';
            END IF;
            IF NEW.normal_attempts=0 THEN
                IF NEW.terminal_reason NOT IN ('retired_definition','invalid_envelope')
                   OR NEW.current_attempt_id IS NOT NULL OR NEW.attempt_deadline IS NOT NULL
                   OR EXISTS (SELECT 1 FROM public.background_job_attempts a
                       WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id)
                   OR EXISTS (SELECT 1 FROM public.background_job_reservations r
                       WHERE r.tenant_id=NEW.tenant_id AND r.job_id=NEW.id) THEN
                    RAISE EXCEPTION 'unadmitted terminal completion cannot invent attempt history' USING ERRCODE='23514';
                END IF;
            ELSE
                IF (NEW.normal_attempts BETWEEN 1 AND 6 AND NEW.capacity_group IS NOT NULL
                    AND (NEW.terminal_reason IN ('permanent_failure','retired_definition','invalid_envelope')
                        OR NEW.terminal_reason='retry_exhausted' AND NEW.normal_attempts=6)
                    AND NEW.current_attempt_id IS NOT NULL AND NEW.attempt_deadline IS NOT NULL) IS NOT TRUE
                   OR (SELECT count(*) FROM public.background_job_attempts a
                       WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id)<>NEW.normal_attempts
                   OR (SELECT count(*) FROM public.background_job_reservations r
                       WHERE r.tenant_id=NEW.tenant_id AND r.job_id=NEW.id)<>NEW.normal_attempts
                   OR EXISTS (SELECT 1 FROM public.background_job_attempts a
                       LEFT JOIN public.background_job_reservations r ON r.tenant_id=a.tenant_id
                           AND r.job_id=a.job_id AND r.attempt_id=a.id AND r.capacity_group=NEW.capacity_group
                       WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id AND (
                           a.organization_id IS DISTINCT FROM NEW.organization_id OR a.stage<>'normal'
                           OR a.ordinal NOT BETWEEN 1 AND NEW.normal_attempts
                           OR a.final_outcome_attempt_id IS NOT NULL OR a.plan_fingerprint IS NOT NULL
                           OR a.operation_id IS NOT NULL OR a.execute_intent_at IS NOT NULL
                           OR a.outcome_kind IS NOT NULL OR a.outcome_at IS NOT NULL
                           OR a.failure_policy IS NOT NULL OR a.quiescence_id IS NOT NULL
                           OR a.quiescence_kind IS NOT NULL OR a.quiescent_at IS NOT NULL
                           OR a.transactional_cleanup_at IS NOT NULL
                           OR a.no_start_at IS NULL OR isfinite(a.no_start_at) IS NOT TRUE
                           OR a.no_start_at<a.admitted_at OR a.no_start_at>clock_timestamp()
                           OR a.ordinal=NEW.normal_attempts AND (a.id<>NEW.current_attempt_id
                               OR a.deadline IS DISTINCT FROM NEW.attempt_deadline)
                           OR r.attempt_id IS NULL OR r.released_at IS NULL OR isfinite(r.released_at) IS NOT TRUE
                           OR r.released_at<a.no_start_at OR r.released_at>clock_timestamp()
                           OR r.release_reason IS DISTINCT FROM 'never_started')) THEN
                    RAISE EXCEPTION 'no-plan terminal completion requires complete positive no-start history' USING ERRCODE='23514';
                END IF;
            END IF;
        END IF;
        IF current_user = 'learnstack_app' AND
            (OLD.phase <> 'finalizing' OR NEW.finalization_status IS DISTINCT FROM 'failed' OR NEW.plan IS NULL) THEN
            RAISE EXCEPTION 'app terminal completion requires failure finalization' USING ERRCODE = '23514';
        END IF;
        IF current_user = 'learnstack_outbox_admin' AND NEW.plan IS NOT NULL THEN
            IF (OLD.phase='terminal_pending' AND NEW.phase='terminal_pending'
                AND OLD.terminal_reason IS NOT NULL AND NEW.terminal_reason=OLD.terminal_reason
                AND OLD.ownership_kind='recovery' AND OLD.ownership_token IS NOT NULL
                AND OLD.ownership_until>clock_timestamp()
                AND NEW.ownership_token=OLD.ownership_token AND NEW.ownership_kind='recovery'
                AND NOT OLD.business_finalization_incomplete AND NOT NEW.business_finalization_incomplete
                AND isfinite(NEW.dead_lettered_at) AND NEW.dead_lettered_at>=NEW.prepared_at
                AND NEW.dead_lettered_at<=clock_timestamp()
                AND NOT EXISTS (SELECT 1 FROM public.background_job_attempts a WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id
                    AND a.admitted_at>NEW.dead_lettered_at)
                AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r WHERE r.tenant_id=NEW.tenant_id AND r.job_id=NEW.id
                    AND r.released_at>NEW.dead_lettered_at)
                AND (
                    NEW.profile='external' AND NEW.phase='terminal_pending' AND NEW.processed_at IS NULL
                    AND NEW.capacity_group IS NOT NULL AND NEW.normal_attempts BETWEEN 1 AND 6 AND NEW.finalize_attempts BETWEEN 0 AND 6
                    AND NEW.plan_fingerprint IS NOT NULL AND NEW.plan_fingerprint COLLATE "C" ~ '^[0-9a-f]{64}$'
                    AND NEW.operation_id IS NOT NULL AND NEW.operation_id<>'00000000-0000-0000-0000-000000000000'::uuid
                    AND NEW.prepared_at IS NOT NULL AND isfinite(NEW.prepared_at) AND NEW.prepared_at<=clock_timestamp()
                    AND NEW.current_attempt_id IS NOT NULL AND NEW.attempt_deadline IS NOT NULL
                    AND (NEW.terminal_reason IN ('retired_definition','invalid_envelope')
                        OR NEW.terminal_reason='finalize_refused' AND NEW.finalize_attempts BETWEEN 1 AND 6
                        OR NEW.terminal_reason='finalize_exhausted' AND NEW.finalize_attempts=6)
                    AND (SELECT count(*) FROM public.background_job_attempts a WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id)=NEW.normal_attempts+NEW.finalize_attempts
                    AND (SELECT count(*) FROM public.background_job_attempts a WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id AND a.stage='normal')=NEW.normal_attempts
                    AND (SELECT count(*) FROM public.background_job_reservations r WHERE r.tenant_id=NEW.tenant_id AND r.job_id=NEW.id)=NEW.normal_attempts
                    AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r
                        WHERE r.tenant_id=NEW.tenant_id AND r.job_id=NEW.id AND r.released_at IS NULL)
                    AND NOT EXISTS (SELECT 1 FROM public.background_job_attempts a LEFT JOIN public.background_job_reservations r
                        ON r.tenant_id=a.tenant_id AND r.job_id=a.job_id AND r.attempt_id=a.id AND r.capacity_group=NEW.capacity_group
                        WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.id AND (
                            a.organization_id IS DISTINCT FROM NEW.organization_id
                            OR a.admission_token='00000000-0000-0000-0000-000000000000'::uuid
                            OR isfinite(a.admitted_at) IS NOT TRUE OR a.admitted_at>clock_timestamp()
                            OR isfinite(a.deadline) IS NOT TRUE OR a.deadline<=a.admitted_at OR a.deadline>a.admitted_at+interval '24 hours'
                            OR a.transactional_cleanup_at IS NOT NULL
                            OR (a.stage='normal' AND (
                                a.ordinal NOT BETWEEN 1 AND NEW.normal_attempts OR a.final_outcome_attempt_id IS NOT NULL
                                OR ((a.plan_fingerprint IS NULL AND a.operation_id IS NULL)
                                    OR (a.plan_fingerprint=NEW.plan_fingerprint AND a.operation_id=NEW.operation_id)) IS NOT TRUE
                                OR (a.ordinal<NEW.normal_attempts AND a.no_start_at IS NULL
                                    AND (a.outcome_kind IN ('failed','cancelled') AND a.failure_policy='transient_repeatable') IS NOT TRUE)
                                OR ((a.no_start_at IS NOT NULL AND isfinite(a.no_start_at) AND a.no_start_at>=a.admitted_at
                                        AND a.no_start_at<=clock_timestamp() AND a.execute_intent_at IS NULL
                                        AND a.outcome_kind IS NULL AND a.outcome_at IS NULL AND a.failure_policy IS NULL
                                        AND a.quiescence_id IS NULL AND a.quiescence_kind IS NULL AND a.quiescent_at IS NULL
                                        AND r.attempt_id IS NOT NULL AND r.released_at IS NOT NULL AND isfinite(r.released_at)
                                        AND r.released_at>=a.no_start_at AND r.released_at<=clock_timestamp() AND r.release_reason='never_started')
                                    OR (a.no_start_at IS NULL AND a.plan_fingerprint=NEW.plan_fingerprint AND a.operation_id=NEW.operation_id
                                        AND a.execute_intent_at IS NOT NULL AND isfinite(a.execute_intent_at)
                                        AND a.execute_intent_at>=a.admitted_at AND a.execute_intent_at<=a.deadline
                                        AND a.outcome_at IS NOT NULL AND isfinite(a.outcome_at)
                                        AND a.outcome_at>=a.execute_intent_at AND a.outcome_at<=clock_timestamp()
                                        AND ((a.outcome_kind='succeeded' AND a.failure_policy IS NULL)
                                            OR (a.outcome_kind='failed' AND a.failure_policy='permanent')
                                            OR (a.outcome_kind IN ('failed','cancelled') AND a.failure_policy IN ('transient_repeatable','transient_not_repeatable')))
                                        AND a.quiescence_id IS NOT NULL AND a.quiescence_id<>'00000000-0000-0000-0000-000000000000'::uuid
                                        AND a.quiescence_kind IN ('provider_fenced','execution_terminated')
                                        AND a.quiescent_at IS NOT NULL AND isfinite(a.quiescent_at)
                                        AND a.quiescent_at>=a.execute_intent_at AND a.quiescent_at<=clock_timestamp()
                                        AND r.attempt_id IS NOT NULL AND r.released_at IS NOT NULL AND isfinite(r.released_at)
                                        AND r.released_at>=a.quiescent_at AND r.released_at>=a.outcome_at
                                        AND r.released_at<=clock_timestamp() AND r.release_reason='quiescent')) IS NOT TRUE))
                            OR (a.stage='finalize' AND (
                                a.ordinal NOT BETWEEN 1 AND NEW.finalize_attempts OR NEW.final_outcome_attempt_id IS NULL
                                OR a.final_outcome_attempt_id IS DISTINCT FROM NEW.final_outcome_attempt_id
                                OR a.plan_fingerprint IS NOT NULL OR a.operation_id IS NOT NULL OR a.execute_intent_at IS NOT NULL
                                OR a.outcome_kind IS NOT NULL OR a.outcome_at IS NOT NULL OR a.failure_policy IS NOT NULL
                                OR a.quiescence_id IS NOT NULL OR a.quiescence_kind IS NOT NULL OR a.quiescent_at IS NOT NULL
                                OR a.no_start_at IS NOT NULL OR r.attempt_id IS NOT NULL))
                            OR a.stage NOT IN ('normal','finalize')))
                    AND EXISTS (SELECT 1 FROM public.background_job_attempts current_attempt
                        WHERE current_attempt.tenant_id=NEW.tenant_id AND current_attempt.job_id=NEW.id AND current_attempt.id=NEW.current_attempt_id
                            AND current_attempt.organization_id IS NOT DISTINCT FROM NEW.organization_id
                            AND current_attempt.deadline=NEW.attempt_deadline
                            AND ((NEW.finalize_attempts=0 AND current_attempt.stage='normal' AND current_attempt.ordinal=NEW.normal_attempts)
                                OR (NEW.finalize_attempts>0 AND current_attempt.stage='finalize' AND current_attempt.ordinal=NEW.finalize_attempts
                                    AND current_attempt.final_outcome_attempt_id=NEW.final_outcome_attempt_id)))
                    AND ((NEW.final_outcome_attempt_id IS NULL AND NEW.finalization_status IS NULL AND NEW.finalization_reason IS NULL
                            AND NEW.finalize_attempts=0 AND NEW.terminal_reason IN ('retired_definition','invalid_envelope'))
                        OR (NEW.final_outcome_attempt_id IS NOT NULL AND EXISTS (SELECT 1 FROM public.background_job_attempts selected
                            WHERE selected.tenant_id=NEW.tenant_id AND selected.job_id=NEW.id AND selected.id=NEW.final_outcome_attempt_id
                                AND selected.organization_id IS NOT DISTINCT FROM NEW.organization_id AND selected.stage='normal'
                                AND selected.ordinal=NEW.normal_attempts AND selected.plan_fingerprint=NEW.plan_fingerprint AND selected.operation_id=NEW.operation_id
                                AND ((selected.outcome_kind='succeeded' AND selected.failure_policy IS NULL
                                        AND NEW.finalization_status='succeeded' AND NEW.finalization_reason='none')
                                    OR (selected.outcome_kind='failed' AND selected.failure_policy='permanent'
                                        AND NEW.finalization_status='failed' AND NEW.finalization_reason='external_failed')
                                    OR (selected.outcome_kind IN ('failed','cancelled') AND selected.failure_policy='transient_not_repeatable'
                                        AND NEW.finalization_status='failed' AND NEW.finalization_reason=CASE selected.outcome_kind
                                            WHEN 'failed' THEN 'external_failed' ELSE 'external_cancelled' END)
                                    OR (selected.outcome_kind IN ('failed','cancelled') AND selected.failure_policy='transient_repeatable'
                                        AND NEW.normal_attempts=6 AND NEW.finalization_status='failed' AND NEW.finalization_reason='normal_attempts_exhausted')
                                    OR (selected.outcome_kind IS NULL AND selected.no_start_at IS NOT NULL AND NEW.finalization_status='failed'
                                        AND (NEW.finalization_reason='permanent_failure' OR NEW.finalization_reason='normal_attempts_exhausted' AND NEW.normal_attempts=6))))))
                )) IS NOT TRUE THEN
                RAISE EXCEPTION 'prepared terminal completion requires exact live control and positive history' USING ERRCODE='23514';
            END IF;
            -- Recheck after the bounded history reads, not only before their work.
            IF OLD.ownership_until<=clock_timestamp() THEN
                RAISE EXCEPTION 'prepared terminal completion lost its live control owner' USING ERRCODE='23514';
            END IF;
            NEW.business_finalization_incomplete := true;
        END IF;
    END IF;
    IF NEW.ownership_until > clock_timestamp() + interval '10 minutes' THEN
        RAISE EXCEPTION 'job ownership exceeds its lease bound' USING ERRCODE = '23514';
    END IF;
    IF NEW.bridge_token IS NOT NULL THEN
        IF (NEW.bridge_token IS DISTINCT FROM OLD.bridge_token AND
                ((NEW.phase NOT IN ('pending', 'finalize_pending') AND NOT (NEW.profile='external'
                    AND NEW.phase='reconciling' AND NEW.probe_after IS NOT NULL AND isfinite(NEW.probe_after)
                    AND NEW.normal_attempts BETWEEN 1 AND 6 AND NEW.finalize_attempts=0
                    AND NEW.finalization_status IS NULL AND NEW.final_outcome_attempt_id IS NULL))
                OR NEW.ownership_token IS NOT NULL))
           OR NEW.bridge_until > clock_timestamp() + interval '10 minutes'
           OR (NEW.bridge_token = OLD.bridge_token AND NEW.bridge_until > OLD.bridge_until
               AND OLD.bridge_until <= clock_timestamp())
           OR (NEW.bridge_token IS DISTINCT FROM OLD.bridge_token AND OLD.bridge_token IS NOT NULL
               AND OLD.bridge_until > clock_timestamp()) THEN
            RAISE EXCEPTION 'bridge requires bounded available ownership' USING ERRCODE = '23514';
        END IF;
    END IF;
    IF NOT admission AND NEW.ownership_kind = 'execution' AND
       (OLD.ownership_kind IS DISTINCT FROM 'execution' OR NEW.ownership_token IS DISTINCT FROM OLD.ownership_token) THEN
        RAISE EXCEPTION 'execution authority is minted only by counted admission' USING ERRCODE = '23514';
    END IF;
    -- The checked app finalization selection below becomes a new
    -- eligibility cycle and clears all recovery ownership before RETURN.
    IF NOT admission AND NEW.ownership_kind = 'recovery' AND
       ((NEW.phase NOT IN ('reconciling', 'terminal_pending')
         AND NOT (current_user='learnstack_app' AND OLD.phase='reconciling'
             AND NEW.phase='finalize_pending' AND NEW.finalization_status IS NOT NULL))
        OR (OLD.ownership_kind IS DISTINCT FROM 'recovery' AND NEW.ownership_token IS NOT DISTINCT FROM OLD.ownership_token)) THEN
        RAISE EXCEPTION 'recovery requires a separate non-executing token' USING ERRCODE = '23514';
    END IF;
    IF NOT admission AND OLD.ownership_kind = 'execution' AND NEW.ownership_token IS NULL
       AND NEW.phase = OLD.phase THEN
        RAISE EXCEPTION 'execution authority cannot be silently discarded' USING ERRCODE = '23514';
    END IF;
    IF NEW.ownership_token IS NOT NULL AND NOT admission THEN
        IF NEW.ownership_kind = 'routing' AND (NEW.phase NOT IN ('pending', 'finalize_pending')
            OR NEW.available_after > clock_timestamp() OR NEW.original_due_at > clock_timestamp()
            OR OLD.ownership_kind IN ('execution', 'recovery')) THEN
            RAISE EXCEPTION 'routing cannot replace execution authority' USING ERRCODE = '23514';
        END IF;
        IF NEW.ownership_token = OLD.ownership_token AND NEW.ownership_until > OLD.ownership_until
           AND OLD.ownership_until <= clock_timestamp() THEN
            RAISE EXCEPTION 'expired ownership cannot be renewed' USING ERRCODE = '23514';
        END IF;
        IF NEW.ownership_kind = 'execution' AND NEW.ownership_until > NEW.attempt_deadline THEN
            RAISE EXCEPTION 'execution lease exceeds immutable deadline' USING ERRCODE = '23514';
        END IF;
        IF NEW.ownership_token IS DISTINCT FROM OLD.ownership_token AND OLD.ownership_token IS NOT NULL
           AND OLD.ownership_until > clock_timestamp() THEN
            RAISE EXCEPTION 'live ownership cannot be replaced' USING ERRCODE = '23514';
        END IF;
    END IF;
    IF (NEW.phase IN ('pending', 'finalize_pending') AND NEW.phase <> OLD.phase) OR recovery_cycle THEN
        NEW.wake_generation := OLD.wake_generation + 1;
        IF current_user = 'learnstack_app' THEN NEW.available_after := clock_timestamp(); END IF;
        NEW.handoff_check_at := clock_timestamp();
        NEW.bridge_token := NULL; NEW.bridge_until := NULL; NEW.vendor_job_id := NULL;
        NEW.ownership_token := NULL; NEW.ownership_kind := NULL; NEW.ownership_until := NULL;
    ELSIF NEW.wake_generation <> OLD.wake_generation THEN
        RAISE EXCEPTION 'wake generation changes only with a new eligibility cycle' USING ERRCODE = '23514';
    END IF;
    IF NEW.phase IN ('completed', 'quarantined') OR NEW.dead_lettered_at IS NOT NULL
       OR (NEW.phase = 'terminal_pending' AND OLD.phase <> 'terminal_pending') THEN
        NEW.bridge_token := NULL; NEW.bridge_until := NULL; NEW.vendor_job_id := NULL;
        NEW.ownership_token := NULL; NEW.ownership_kind := NULL; NEW.ownership_until := NULL;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_attempts_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE job record;
BEGIN
    SELECT j.organization_id, j.phase, j.profile, j.normal_attempts, j.finalize_attempts,
           j.ownership_token, j.ownership_kind, j.ownership_until, j.current_attempt_id,
           j.final_outcome_attempt_id, j.finalization_status, j.plan_fingerprint, j.operation_id, j.capacity_group,
           j.attempt_deadline, j.processed_at, j.dead_lettered_at, j.terminal_reason
      INTO job FROM public.background_jobs j
      WHERE j.tenant_id = NEW.tenant_id AND j.id = NEW.job_id FOR KEY SHARE;
    IF NOT FOUND OR job.organization_id IS DISTINCT FROM NEW.organization_id THEN
        RAISE EXCEPTION 'attempt parent scope is unavailable or mismatched' USING ERRCODE = '23514';
    END IF;
    IF TG_OP = 'INSERT' THEN
        IF job.ownership_kind IS DISTINCT FROM 'routing' OR job.ownership_until <= clock_timestamp()
           OR NEW.admission_token <> job.ownership_token
           OR (NEW.stage = 'normal' AND (job.phase <> 'pending' OR NEW.ordinal <> job.normal_attempts + 1))
           OR (NEW.stage = 'finalize' AND (job.phase <> 'finalize_pending' OR NEW.ordinal <> job.finalize_attempts + 1
               OR NEW.final_outcome_attempt_id IS DISTINCT FROM job.final_outcome_attempt_id))
           OR NEW.plan_fingerprint IS NOT NULL OR NEW.operation_id IS NOT NULL
           OR NEW.execute_intent_at IS NOT NULL OR NEW.outcome IS NOT NULL
           OR NEW.quiescent_at IS NOT NULL OR NEW.no_start_at IS NOT NULL
           OR NEW.transactional_cleanup_at IS NOT NULL OR NEW.failure_policy IS NOT NULL THEN
            RAISE EXCEPTION 'attempt insert requires a fresh routing receipt' USING ERRCODE = '23514';
        END IF;
        IF job.profile='external' AND NEW.stage='normal' AND
           (job.finalization_status IS NOT NULL OR EXISTS (
               SELECT 1 FROM public.background_job_attempts a
               WHERE a.tenant_id=NEW.tenant_id AND a.job_id=NEW.job_id AND a.stage='normal'
                 AND a.no_start_at IS NULL AND (a.quiescent_at IS NULL
                     OR a.outcome_kind NOT IN ('failed','cancelled')
                     OR a.failure_policy IS DISTINCT FROM 'transient_repeatable'))) THEN
            RAISE EXCEPTION 'external admission requires resolved repeatable history' USING ERRCODE='23514';
        END IF;
        NEW.admitted_at := clock_timestamp();
        IF (job.profile = 'transactional' OR NEW.stage = 'finalize')
           AND NEW.deadline > NEW.admitted_at + interval '5 minutes' THEN
            RAISE EXCEPTION 'short stage deadline exceeds its bound' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;
    IF ROW(NEW.id, NEW.tenant_id, NEW.organization_id, NEW.job_id, NEW.stage, NEW.ordinal,
           NEW.admission_token, NEW.admitted_at, NEW.deadline, NEW.final_outcome_attempt_id)
       IS DISTINCT FROM ROW(OLD.id, OLD.tenant_id, OLD.organization_id, OLD.job_id, OLD.stage, OLD.ordinal,
           OLD.admission_token, OLD.admitted_at, OLD.deadline, OLD.final_outcome_attempt_id)
       OR (OLD.plan_fingerprint IS NOT NULL AND ROW(NEW.plan_fingerprint, NEW.operation_id)
            IS DISTINCT FROM ROW(OLD.plan_fingerprint, OLD.operation_id))
       OR (OLD.execute_intent_at IS NOT NULL AND NEW.execute_intent_at IS DISTINCT FROM OLD.execute_intent_at)
       OR (OLD.outcome IS NOT NULL AND ROW(NEW.outcome, NEW.outcome_kind, NEW.outcome_at, NEW.failure_policy)
            IS DISTINCT FROM ROW(OLD.outcome, OLD.outcome_kind, OLD.outcome_at, OLD.failure_policy))
       OR (OLD.quiescent_at IS NOT NULL AND ROW(NEW.quiescence_id, NEW.quiescence_kind, NEW.quiescent_at)
            IS DISTINCT FROM ROW(OLD.quiescence_id, OLD.quiescence_kind, OLD.quiescent_at))
       OR (OLD.no_start_at IS NOT NULL AND NEW.no_start_at IS DISTINCT FROM OLD.no_start_at)
       OR (OLD.transactional_cleanup_at IS NOT NULL AND NEW.transactional_cleanup_at IS DISTINCT FROM OLD.transactional_cleanup_at) THEN
        RAISE EXCEPTION 'attempt identity and recorded evidence are immutable' USING ERRCODE = '23514';
    END IF;
    IF job.current_attempt_id IS DISTINCT FROM NEW.id OR job.ownership_kind NOT IN ('execution', 'recovery')
       OR job.ownership_token IS NULL OR job.ownership_until <= clock_timestamp() THEN
        RAISE EXCEPTION 'attempt checkpoint requires current live ownership' USING ERRCODE = '23514';
    END IF;
    IF NEW.plan_fingerprint IS NOT NULL AND
        (NEW.plan_fingerprint IS DISTINCT FROM job.plan_fingerprint OR NEW.operation_id IS DISTINCT FROM job.operation_id) THEN
        RAISE EXCEPTION 'attempt plan does not match the immutable job plan' USING ERRCODE = '23514';
    END IF;
    IF NEW.execute_intent_at IS NOT NULL AND OLD.execute_intent_at IS NULL AND
       (job.phase <> 'prepared' OR job.ownership_kind <> 'execution' OR job.ownership_token <> NEW.admission_token
        OR NEW.execute_intent_at > clock_timestamp() OR NEW.execute_intent_at >= NEW.deadline) THEN
        RAISE EXCEPTION 'execute intent requires original prepared execution authority' USING ERRCODE = '23514';
    END IF;
    IF NEW.no_start_at IS NOT NULL AND OLD.no_start_at IS NULL AND
       (job.ownership_kind <> 'recovery' OR job.ownership_token = NEW.admission_token) THEN
        RAISE EXCEPTION 'no-start proof requires revoked original authority' USING ERRCODE = '23514';
    END IF;
    IF NEW.transactional_cleanup_at IS NOT NULL AND OLD.transactional_cleanup_at IS NULL THEN
        IF job.profile <> 'transactional' OR job.capacity_group IS NULL OR NEW.stage <> 'normal'
           OR job.phase <> 'reconciling' OR job.ownership_kind <> 'recovery'
           OR job.ownership_token = NEW.admission_token OR job.normal_attempts <> NEW.ordinal
           OR job.attempt_deadline IS DISTINCT FROM NEW.deadline
           OR job.processed_at IS NOT NULL OR job.dead_lettered_at IS NOT NULL OR job.terminal_reason IS NOT NULL
           OR NOT isfinite(NEW.transactional_cleanup_at) OR NEW.transactional_cleanup_at > clock_timestamp() THEN
            RAISE EXCEPTION 'transactional cleanup requires exact live revoked recovery authority' USING ERRCODE = '23514';
        END IF;
        NEW.transactional_cleanup_at := clock_timestamp();
    END IF;
    IF NEW.outcome IS NOT NULL AND OLD.outcome IS NULL THEN
        IF (job.profile='external' AND NEW.stage='normal' AND job.phase IN ('executing','reconciling')
            AND OLD.execute_intent_at IS NOT NULL AND NEW.plan_fingerprint=job.plan_fingerprint
            AND NEW.operation_id=job.operation_id AND isfinite(NEW.outcome_at) AND isfinite(NEW.quiescent_at)
            AND NEW.outcome_at>=NEW.execute_intent_at AND NEW.quiescent_at>=NEW.execute_intent_at
            AND NEW.outcome_at<=clock_timestamp() AND NEW.quiescent_at<=clock_timestamp()) IS NOT TRUE THEN
            RAISE EXCEPTION 'outcome requires its armed external attempt and bounded evidence times' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_attempt_counts() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE target_tenant uuid; target_job uuid; job record; normal_count bigint; finalize_count bigint;
BEGIN
    target_tenant := NEW.tenant_id;
    IF TG_TABLE_NAME = 'background_jobs' THEN target_job := NEW.id; ELSE target_job := NEW.job_id; END IF;
    SELECT j.normal_attempts, j.finalize_attempts, j.current_attempt_id, j.capacity_group, j.profile, j.phase, j.processed_at INTO job
      FROM public.background_jobs j WHERE j.tenant_id = target_tenant AND j.id = target_job FOR NO KEY UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'attempt job unavailable' USING ERRCODE = '23514'; END IF;
    SELECT count(*) FILTER (WHERE a.stage = 'normal'), count(*) FILTER (WHERE a.stage = 'finalize')
      INTO normal_count, finalize_count FROM public.background_job_attempts a
      WHERE a.tenant_id = target_tenant AND a.job_id = target_job;
    IF job.normal_attempts <> normal_count OR job.finalize_attempts <> finalize_count
       OR ((normal_count + finalize_count = 0) <> (job.current_attempt_id IS NULL))
       OR EXISTS (SELECT 1 FROM public.background_job_attempts a
           WHERE a.tenant_id = target_tenant AND a.job_id = target_job
             AND a.ordinal > CASE WHEN a.stage = 'normal' THEN normal_count ELSE finalize_count END) THEN
        RAISE EXCEPTION 'job counts and durable attempt receipts must commit together' USING ERRCODE = '23514';
    END IF;
    IF job.capacity_group IS NOT NULL AND EXISTS (
        SELECT 1 FROM public.background_job_attempts a
        WHERE a.tenant_id = target_tenant AND a.job_id = target_job AND a.stage = 'normal'
          AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r
              WHERE r.tenant_id = a.tenant_id AND r.job_id = a.job_id AND r.attempt_id = a.id
                AND r.capacity_group = job.capacity_group)) THEN
        RAISE EXCEPTION 'counted capacity admission requires its durable reservation' USING ERRCODE = '23514';
    END IF;
    IF job.capacity_group IS NOT NULL AND job.profile='external' AND EXISTS (
        SELECT 1 FROM public.background_job_attempts a
        WHERE a.tenant_id=target_tenant AND a.job_id=target_job AND a.stage='normal'
          AND (a.outcome_kind IS NOT NULL OR a.no_start_at IS NOT NULL)
          AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r
              WHERE r.tenant_id=a.tenant_id AND r.capacity_group=job.capacity_group AND r.job_id=a.job_id
                AND r.attempt_id=a.id AND r.released_at IS NOT NULL
                AND ((a.outcome_kind IS NOT NULL AND a.quiescent_at IS NOT NULL AND r.release_reason='quiescent')
                    OR (a.no_start_at IS NOT NULL AND a.execute_intent_at IS NULL AND r.release_reason='never_started')))) THEN
        RAISE EXCEPTION 'external evidence and exact reservation release must commit together' USING ERRCODE='23514';
    END IF;
    IF job.capacity_group IS NOT NULL AND job.profile = 'transactional' THEN
        IF EXISTS (SELECT 1 FROM public.background_job_attempts a
            WHERE a.tenant_id=target_tenant AND a.job_id=target_job AND a.transactional_cleanup_at IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r
                  WHERE r.tenant_id=a.tenant_id AND r.job_id=a.job_id AND r.attempt_id=a.id
                    AND r.capacity_group=job.capacity_group AND r.released_at IS NOT NULL
                    AND r.release_reason='transactional_rollback')) THEN
            RAISE EXCEPTION 'transactional cleanup and reservation release must commit together' USING ERRCODE='23514';
        END IF;
        IF EXISTS (SELECT 1 FROM public.background_job_attempts a
            WHERE a.tenant_id=target_tenant AND a.job_id=target_job AND a.stage='normal'
              AND (a.id IS DISTINCT FROM job.current_attempt_id OR job.phase IN ('pending','terminal_pending','completed'))
              AND NOT EXISTS (SELECT 1 FROM public.background_job_reservations r
                  WHERE r.tenant_id=a.tenant_id AND r.job_id=a.job_id AND r.attempt_id=a.id
                    AND r.capacity_group=job.capacity_group AND r.released_at IS NOT NULL
                    AND ((r.release_reason='transactional_rollback' AND a.transactional_cleanup_at IS NOT NULL
                            AND NOT (job.phase='completed' AND a.id=job.current_attempt_id))
                        OR (r.release_reason='never_started' AND a.no_start_at IS NOT NULL
                            AND NOT (job.phase='completed' AND a.id=job.current_attempt_id))
                        OR (r.release_reason='completed' AND job.processed_at IS NOT NULL AND a.id=job.current_attempt_id)))) THEN
            RAISE EXCEPTION 'grouped transactional eligibility requires positive released history' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NULL;
END;
$$;
CREATE FUNCTION public.fn_background_job_capacity_immutable() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
BEGIN
    IF NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION 'capacity mutex facts are immutable' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_reservations_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE attempt record;
BEGIN
    SELECT a.organization_id, a.stage, a.no_start_at, a.quiescent_at, a.outcome_kind, a.transactional_cleanup_at, j.profile, j.capacity_group,
           j.current_attempt_id, j.processed_at INTO attempt
      FROM public.background_job_attempts a JOIN public.background_jobs j
        ON j.tenant_id = a.tenant_id AND j.id = a.job_id
      WHERE a.tenant_id = NEW.tenant_id AND a.job_id = NEW.job_id AND a.id = NEW.attempt_id
      FOR KEY SHARE OF a, j;
    IF NOT FOUND OR attempt.organization_id IS DISTINCT FROM
           NULLIF(current_setting('app.organization_id', true), '')::uuid
       OR attempt.capacity_group IS DISTINCT FROM NEW.capacity_group OR attempt.stage <> 'normal' THEN
        RAISE EXCEPTION 'reservation attempt scope is unavailable or mismatched' USING ERRCODE = '23514';
    END IF;
    IF TG_OP = 'INSERT' THEN
        IF NEW.released_at IS NOT NULL OR NEW.release_reason IS NOT NULL
           OR attempt.current_attempt_id IS DISTINCT FROM NEW.attempt_id THEN
            RAISE EXCEPTION 'reservation requires a current unreleased admission' USING ERRCODE = '23514';
        END IF;
        PERFORM 1 FROM public.background_job_capacity c
          WHERE c.tenant_id = NEW.tenant_id AND c.capacity_group = NEW.capacity_group FOR UPDATE;
        IF NOT FOUND THEN RAISE EXCEPTION 'capacity mutex unavailable' USING ERRCODE = '23514'; END IF;
        NEW.reserved_at := clock_timestamp();
    ELSE
        IF ROW(NEW.tenant_id, NEW.capacity_group, NEW.job_id, NEW.attempt_id, NEW.reserved_at)
            IS DISTINCT FROM ROW(OLD.tenant_id, OLD.capacity_group, OLD.job_id, OLD.attempt_id, OLD.reserved_at)
           OR (OLD.released_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
            RAISE EXCEPTION 'reservation identity and release are immutable' USING ERRCODE = '23514';
        END IF;
        IF NEW.released_at IS NOT NULL AND OLD.released_at IS NULL AND NOT
           ((NEW.release_reason = 'completed' AND attempt.processed_at IS NOT NULL)
            OR (NEW.release_reason = 'never_started' AND attempt.no_start_at IS NOT NULL)
            OR (NEW.release_reason = 'quiescent' AND attempt.quiescent_at IS NOT NULL AND attempt.outcome_kind IS NOT NULL)
            OR (NEW.release_reason = 'transactional_rollback' AND attempt.profile = 'transactional'
                AND attempt.transactional_cleanup_at IS NOT NULL)) THEN
            RAISE EXCEPTION 'reservation release requires positive completion or quiescence' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.fn_background_job_control_lease() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
BEGIN
    IF NEW.ownership_token IS NOT NULL THEN
        IF NEW.ownership_until > clock_timestamp() + interval '10 minutes' THEN
            RAISE EXCEPTION 'control lease exceeds its bound' USING ERRCODE = '23514';
        END IF;
        IF TG_OP = 'UPDATE' THEN
            IF NEW.ownership_token = OLD.ownership_token AND NEW.ownership_until > OLD.ownership_until
               AND OLD.ownership_until <= clock_timestamp() THEN
                RAISE EXCEPTION 'expired control lease cannot renew' USING ERRCODE = '23514';
            END IF;
            IF NEW.ownership_token IS DISTINCT FROM OLD.ownership_token AND OLD.ownership_token IS NOT NULL
               AND OLD.ownership_until > clock_timestamp() THEN
                RAISE EXCEPTION 'live control lease cannot be replaced' USING ERRCODE = '23514';
            END IF;
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_recurrences_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE previous record;
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM pg_advisory_xact_lock(hashtextextended(NEW.recurrence_key, 0));
        SELECT r.revision, r.activates_at, r.superseded_at INTO previous
          FROM public.background_job_recurrences r WHERE r.recurrence_key = NEW.recurrence_key
          ORDER BY r.revision DESC LIMIT 1 FOR UPDATE;
        IF FOUND THEN
            IF NEW.revision <= previous.revision OR NEW.activates_at < previous.activates_at THEN
                RAISE EXCEPTION 'recurrence revision and activation cannot move backward' USING ERRCODE = '23514';
            END IF;
            UPDATE public.background_job_recurrences SET superseded_at = NEW.activates_at
              WHERE recurrence_key = NEW.recurrence_key AND revision = previous.revision;
        END IF;
        IF NEW.superseded_at IS NOT NULL OR NEW.ownership_token IS NOT NULL
           OR NEW.quarantined_at IS NOT NULL OR NEW.last_error IS NOT NULL THEN
            RAISE EXCEPTION 'recurrence insert accepts only a new manifest' USING ERRCODE = '23514';
        END IF;
    ELSE
        IF ROW(NEW.recurrence_key, NEW.revision, NEW.manifest_hash, NEW.target_definition_key,
               NEW.schedule, NEW.activates_at, NEW.anchor_at, NEW.period_microseconds,
               NEW.jitter_microseconds, NEW.recipient_policy, NEW.misfire_policy)
           IS DISTINCT FROM ROW(OLD.recurrence_key, OLD.revision, OLD.manifest_hash, OLD.target_definition_key,
               OLD.schedule, OLD.activates_at, OLD.anchor_at, OLD.period_microseconds,
               OLD.jitter_microseconds, OLD.recipient_policy, OLD.misfire_policy)
           OR (OLD.superseded_at IS NOT NULL AND NEW.superseded_at IS DISTINCT FROM OLD.superseded_at)
           OR NEW.next_scheduled_at < OLD.next_scheduled_at
           OR (OLD.quarantined_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
            RAISE EXCEPTION 'recurrence manifest and progress are immutable or monotonic' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_occurrences_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE manifest record;
BEGIN
    IF TG_OP = 'INSERT' THEN
        SELECT r.manifest_hash, r.target_definition_key, r.recipient_policy, r.jitter_microseconds,
               r.activates_at, r.superseded_at, r.anchor_at, r.period_microseconds INTO manifest
          FROM public.background_job_recurrences r
          WHERE r.recurrence_key = NEW.recurrence_key AND r.revision = NEW.revision FOR KEY SHARE;
        IF NOT FOUND OR ROW(NEW.manifest_hash, NEW.target_definition_key, NEW.recipient_policy, NEW.jitter_microseconds)
           IS DISTINCT FROM ROW(manifest.manifest_hash, manifest.target_definition_key, manifest.recipient_policy, manifest.jitter_microseconds)
           OR NEW.scheduled_at < manifest.activates_at
           OR (manifest.superseded_at IS NOT NULL AND NEW.scheduled_at >= manifest.superseded_at)
           OR mod(extract(epoch FROM NEW.scheduled_at - manifest.anchor_at) * 1000000, manifest.period_microseconds) <> 0
           OR NEW.scheduled_at > clock_timestamp() OR NEW.bounds_frozen_at IS NOT NULL
           OR NEW.ownership_token IS NOT NULL OR NEW.completed_at IS NOT NULL
           OR NEW.quarantined_at IS NOT NULL OR NEW.last_error IS NOT NULL THEN
            RAISE EXCEPTION 'occurrence does not match its eligible frozen manifest' USING ERRCODE = '23514';
        END IF;
    ELSE
        IF ROW(NEW.id, NEW.recurrence_key, NEW.revision, NEW.manifest_hash, NEW.target_definition_key,
               NEW.recipient_policy, NEW.scheduled_at, NEW.jitter_microseconds, NEW.skipped_slots)
           IS DISTINCT FROM ROW(OLD.id, OLD.recurrence_key, OLD.revision, OLD.manifest_hash, OLD.target_definition_key,
               OLD.recipient_policy, OLD.scheduled_at, OLD.jitter_microseconds, OLD.skipped_slots)
           OR (OLD.bounds_frozen_at IS NOT NULL AND ROW(NEW.bounds_frozen_at, NEW.upper_tenant_id, NEW.upper_organization_id)
               IS DISTINCT FROM ROW(OLD.bounds_frozen_at, OLD.upper_tenant_id, OLD.upper_organization_id))
           OR (OLD.after_tenant_id IS NOT NULL AND (NEW.after_tenant_id IS NULL
               OR ROW(NEW.after_tenant_id, COALESCE(NEW.after_organization_id, '00000000-0000-0000-0000-000000000000'::uuid))
                < ROW(OLD.after_tenant_id, COALESCE(OLD.after_organization_id, '00000000-0000-0000-0000-000000000000'::uuid))))
           OR ((OLD.completed_at IS NOT NULL OR OLD.quarantined_at IS NOT NULL) AND NEW IS DISTINCT FROM OLD) THEN
            RAISE EXCEPTION 'occurrence facts and progress are immutable or monotonic' USING ERRCODE = '23514';
        END IF;
        IF ROW(NEW.bounds_frozen_at, NEW.after_tenant_id, NEW.after_organization_id, NEW.completed_at)
             IS DISTINCT FROM ROW(OLD.bounds_frozen_at, OLD.after_tenant_id, OLD.after_organization_id, OLD.completed_at)
           AND (OLD.ownership_token IS NULL OR OLD.ownership_until <= clock_timestamp()) THEN
            RAISE EXCEPTION 'occurrence checkpoint requires live ownership' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_recipients_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE occurrence record; child record;
BEGIN
    IF TG_OP = 'INSERT' THEN
        SELECT o.recurrence_key, o.revision, o.manifest_hash, o.target_definition_key, o.recipient_policy,
               o.scheduled_at, o.jitter_microseconds, o.bounds_frozen_at, o.ownership_until,
               o.completed_at, o.quarantined_at, o.upper_tenant_id, o.upper_organization_id,
               o.after_tenant_id, o.after_organization_id INTO occurrence
          FROM public.background_job_occurrences o WHERE o.id = NEW.occurrence_id FOR KEY SHARE;
        IF NOT FOUND OR ROW(NEW.recurrence_key, NEW.revision, NEW.manifest_hash, NEW.target_definition_key,
               NEW.recipient_policy, NEW.scheduled_at)
            IS DISTINCT FROM ROW(occurrence.recurrence_key, occurrence.revision, occurrence.manifest_hash,
               occurrence.target_definition_key, occurrence.recipient_policy, occurrence.scheduled_at)
           OR occurrence.bounds_frozen_at IS NULL OR occurrence.ownership_until IS NULL
           OR occurrence.ownership_until <= clock_timestamp() OR occurrence.completed_at IS NOT NULL
           OR occurrence.quarantined_at IS NOT NULL OR occurrence.upper_tenant_id IS NULL
           OR ROW(NEW.tenant_id, COALESCE(NEW.organization_id, '00000000-0000-0000-0000-000000000000'::uuid))
               > ROW(occurrence.upper_tenant_id, COALESCE(occurrence.upper_organization_id, '00000000-0000-0000-0000-000000000000'::uuid))
           OR (occurrence.after_tenant_id IS NOT NULL AND
               ROW(NEW.tenant_id, COALESCE(NEW.organization_id, '00000000-0000-0000-0000-000000000000'::uuid))
                   <= ROW(occurrence.after_tenant_id, COALESCE(occurrence.after_organization_id, '00000000-0000-0000-0000-000000000000'::uuid)))
           OR NEW.due_at > NEW.scheduled_at + occurrence.jitter_microseconds * interval '1 microsecond'
           OR ((NEW.organization_id IS NOT NULL) <> (NEW.recipient_policy = 'serving_organizations'))
           OR NEW.accepted_job_id IS NOT NULL OR NEW.skipped_at IS NOT NULL
           OR NEW.ownership_token IS NOT NULL OR NEW.quarantined_at IS NOT NULL OR NEW.last_error IS NOT NULL THEN
            RAISE EXCEPTION 'recipient does not match its claimed occurrence route' USING ERRCODE = '23514';
        END IF;
        NEW.available_after := NEW.due_at;
    ELSE
        IF ROW(NEW.id, NEW.occurrence_id, NEW.tenant_id, NEW.organization_id, NEW.recurrence_key,
               NEW.revision, NEW.manifest_hash, NEW.target_definition_key, NEW.recipient_policy, NEW.scheduled_at, NEW.due_at)
           IS DISTINCT FROM ROW(OLD.id, OLD.occurrence_id, OLD.tenant_id, OLD.organization_id, OLD.recurrence_key,
               OLD.revision, OLD.manifest_hash, OLD.target_definition_key, OLD.recipient_policy, OLD.scheduled_at, OLD.due_at)
           OR ((OLD.accepted_job_id IS NOT NULL OR OLD.skipped_at IS NOT NULL OR OLD.quarantined_at IS NOT NULL)
               AND NEW IS DISTINCT FROM OLD) THEN
            RAISE EXCEPTION 'recipient route and final receipt are immutable' USING ERRCODE = '23514';
        END IF;
        IF NEW.skipped_at IS NOT NULL AND OLD.skipped_at IS NULL AND
           (OLD.ownership_token IS NULL OR OLD.ownership_until <= clock_timestamp()) THEN
            RAISE EXCEPTION 'recipient skip requires live claim' USING ERRCODE = '23514';
        END IF;
        IF NEW.accepted_job_id IS NOT NULL AND OLD.accepted_job_id IS NULL THEN
            IF current_user = 'learnstack_outbox_admin' OR OLD.ownership_token IS NULL
               OR OLD.ownership_until <= clock_timestamp() THEN
                RAISE EXCEPTION 'recipient acceptance requires app role and live claim' USING ERRCODE = '23514';
            END IF;
            SELECT j.organization_id, j.recipient_id, j.definition_key, j.original_due_at INTO child
              FROM public.background_jobs j WHERE j.tenant_id = NEW.tenant_id AND j.id = NEW.accepted_job_id FOR KEY SHARE;
            IF NOT FOUND OR ROW(child.organization_id, child.recipient_id, child.definition_key, child.original_due_at)
                IS DISTINCT FROM ROW(NEW.organization_id, NEW.id, NEW.target_definition_key, NEW.due_at) THEN
                RAISE EXCEPTION 'recipient child receipt is mismatched' USING ERRCODE = '23514';
            END IF;
            NEW.accepted_at := clock_timestamp();
            NEW.ownership_token := NULL; NEW.ownership_until := NULL;
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE FUNCTION public.fn_background_job_recipient_receipt() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $$
DECLARE target_tenant uuid; target_recipient uuid; recipient record; child record;
BEGIN
    target_tenant := NEW.tenant_id;
    IF TG_TABLE_NAME = 'background_jobs' THEN target_recipient := NEW.recipient_id;
    ELSE target_recipient := NEW.id; END IF;
    IF target_recipient IS NULL THEN RETURN NULL; END IF;
    SELECT r.organization_id, r.accepted_job_id, r.target_definition_key, r.due_at INTO recipient
      FROM public.background_job_recipients r
      WHERE r.tenant_id = target_tenant AND r.id = target_recipient FOR KEY SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'recipient receipt unavailable' USING ERRCODE = '23514'; END IF;
    SELECT j.id, j.organization_id, j.definition_key, j.original_due_at INTO child
      FROM public.background_jobs j WHERE j.tenant_id = target_tenant AND j.recipient_id = target_recipient FOR KEY SHARE;
    IF (FOUND AND (recipient.accepted_job_id IS DISTINCT FROM child.id
                  OR ROW(recipient.organization_id, recipient.target_definition_key, recipient.due_at)
                     IS DISTINCT FROM ROW(child.organization_id, child.definition_key, child.original_due_at)))
       OR (NOT FOUND AND recipient.accepted_job_id IS NOT NULL) THEN
        RAISE EXCEPTION 'child insertion and reciprocal recipient receipt must commit together' USING ERRCODE = '23514';
    END IF;
    RETURN NULL;
END;
$$;

CREATE INDEX ix_background_jobs_tenant_id_organization_id ON background_jobs (tenant_id, organization_id);

CREATE INDEX ix_background_job_attempts_tenant_id_organization_id ON background_job_attempts (tenant_id, organization_id);

CREATE INDEX ix_background_job_recipients_tenant_id_organization_id ON background_job_recipients (tenant_id, organization_id);

CREATE INDEX ix_background_jobs_parent ON background_jobs (tenant_id, parent_job_id);
CREATE INDEX ix_background_jobs_recipient ON background_jobs (tenant_id, recipient_id);
CREATE INDEX ix_background_jobs_current_attempt ON background_jobs (tenant_id, id, current_attempt_id);
CREATE INDEX ix_background_jobs_final_outcome ON background_jobs (tenant_id, id, final_outcome_attempt_id);
CREATE INDEX ix_background_jobs_definition ON background_jobs (tenant_id, definition_key, organization_id);
CREATE INDEX ix_background_job_attempts_outcome ON background_job_attempts (tenant_id, job_id, final_outcome_attempt_id);
CREATE INDEX ix_background_job_reservations_capacity ON background_job_reservations (tenant_id, capacity_group);
CREATE INDEX ix_background_job_recipients_job ON background_job_recipients (tenant_id, accepted_job_id);
CREATE INDEX ix_background_job_occurrences_recurrence ON background_job_occurrences (recurrence_key, revision);
CREATE INDEX ix_background_jobs_pending ON background_jobs (available_after, created_at, id)
    WHERE phase = 'pending' AND processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND normal_attempts < 6 AND ownership_token IS NULL;
CREATE INDEX ix_background_jobs_retirement ON background_jobs (available_after, created_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NULL;
CREATE INDEX ix_background_jobs_finalize ON background_jobs (available_after, created_at, id)
    WHERE phase = 'finalize_pending' AND processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND finalize_attempts < 6 AND ownership_token IS NULL;
CREATE INDEX ix_background_jobs_recovery ON background_jobs (ownership_until, created_at, id)
    WHERE ownership_token IS NOT NULL AND processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND phase <> 'quarantined';
CREATE INDEX ix_background_jobs_exhausted ON background_jobs (available_after, created_at, id)
    WHERE ownership_token IS NULL AND processed_at IS NULL AND dead_lettered_at IS NULL
      AND terminal_reason IS NULL AND ((phase = 'pending' AND normal_attempts = 6)
          OR (phase = 'finalize_pending' AND finalize_attempts = 6));
CREATE INDEX ix_background_jobs_terminal ON background_jobs (available_after, created_at, id)
    WHERE phase = 'terminal_pending' AND terminal_reason IS NOT NULL
      AND processed_at IS NULL AND dead_lettered_at IS NULL;
CREATE INDEX ix_background_jobs_quarantined ON background_jobs (id)
    WHERE phase = 'quarantined';
CREATE INDEX ix_background_jobs_bridge ON background_jobs (handoff_check_at, created_at, id)
    WHERE (phase IN ('pending', 'finalize_pending') OR (profile='external' AND phase='reconciling'
        AND probe_after IS NOT NULL AND normal_attempts BETWEEN 1 AND 6 AND finalize_attempts=0
        AND finalization_status IS NULL AND final_outcome_attempt_id IS NULL))
      AND processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NULL AND ownership_token IS NULL;
CREATE INDEX ix_background_jobs_external_unarmed ON background_jobs (created_at, id)
    WHERE profile='external' AND phase='reconciling' AND ownership_token IS NULL AND probe_after IS NULL
      AND current_attempt_id IS NOT NULL AND normal_attempts BETWEEN 1 AND 6 AND finalize_attempts=0
      AND finalization_status IS NULL AND final_outcome_attempt_id IS NULL
      AND processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NULL;
CREATE INDEX ix_background_jobs_probes ON background_jobs (probe_after, created_at, id)
    WHERE phase = 'reconciling' AND ownership_token IS NULL AND probe_after IS NOT NULL
      AND processed_at IS NULL AND dead_lettered_at IS NULL AND terminal_reason IS NULL;
CREATE INDEX ix_background_job_reservations_occupied ON background_job_reservations (tenant_id, capacity_group)
    WHERE released_at IS NULL;
CREATE INDEX ix_background_job_recurrences_pending ON background_job_recurrences (available_after, recurrence_key, revision)
    WHERE quarantined_at IS NULL AND (superseded_at IS NULL OR next_scheduled_at < superseded_at);
CREATE INDEX ix_background_job_occurrences_pending ON background_job_occurrences (available_after, scheduled_at, id)
    WHERE completed_at IS NULL AND quarantined_at IS NULL;
CREATE INDEX ix_background_job_recipients_pending ON background_job_recipients (available_after, id)
    WHERE accepted_job_id IS NULL AND skipped_at IS NULL AND quarantined_at IS NULL;
CREATE INDEX ix_background_job_recurrences_quarantined ON background_job_recurrences (recurrence_key, revision)
    WHERE quarantined_at IS NOT NULL;
CREATE INDEX ix_background_job_occurrences_quarantined ON background_job_occurrences (id)
    WHERE quarantined_at IS NOT NULL;
CREATE INDEX ix_background_job_recipients_quarantined ON background_job_recipients (id)
    WHERE quarantined_at IS NOT NULL;

ALTER TABLE background_jobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_jobs FORCE ROW LEVEL SECURITY;

CREATE POLICY background_jobs_isolation ON background_jobs
            USING ((current_user = 'learnstack_migration'
                    AND definition_key IN ('identity.invitation_email_tenant.v1', 'identity.invitation_email_organization.v1')
                    AND profile = 'external' AND capacity_group = 'identity.invitation_email' AND queue = 'external')
                OR (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND (organization_id IS NULL
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
                    OR current_setting('app.scope', true) = 'tenant')))
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid));
        CREATE POLICY background_jobs_org_write_guard ON background_jobs AS RESTRICTIVE FOR UPDATE
            USING ((current_user = 'learnstack_migration'
                    AND definition_key IN ('identity.invitation_email_tenant.v1', 'identity.invitation_email_organization.v1')
                    AND profile = 'external' AND capacity_group = 'identity.invitation_email' AND queue = 'external')
                OR ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid));
        CREATE POLICY background_jobs_org_delete_guard ON background_jobs AS RESTRICTIVE FOR DELETE
            USING ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
        CREATE TRIGGER tg_background_jobs_organization_id_immutable BEFORE UPDATE ON background_jobs
            FOR EACH ROW EXECUTE FUNCTION fn_organization_id_immutable();

ALTER TABLE background_job_attempts ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_attempts FORCE ROW LEVEL SECURITY;

CREATE POLICY background_job_attempts_isolation ON background_job_attempts
            USING ((current_user = 'learnstack_migration' AND EXISTS (
                    SELECT 1 FROM public.background_jobs j
                    WHERE j.id = job_id AND j.tenant_id = background_job_attempts.tenant_id
                        AND j.definition_key IN ('identity.invitation_email_tenant.v1', 'identity.invitation_email_organization.v1')
                        AND j.profile = 'external' AND j.capacity_group = 'identity.invitation_email' AND j.queue = 'external'))
                OR (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND (organization_id IS NULL
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
                    OR current_setting('app.scope', true) = 'tenant')))
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid));
        CREATE POLICY background_job_attempts_org_write_guard ON background_job_attempts AS RESTRICTIVE FOR UPDATE
            USING ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
        CREATE POLICY background_job_attempts_org_delete_guard ON background_job_attempts AS RESTRICTIVE FOR DELETE
            USING ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
        CREATE TRIGGER tg_background_job_attempts_organization_id_immutable BEFORE UPDATE ON background_job_attempts
            FOR EACH ROW EXECUTE FUNCTION fn_organization_id_immutable();

ALTER TABLE background_job_capacity ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_capacity FORCE ROW LEVEL SECURITY;

CREATE POLICY background_job_capacity_isolation ON background_job_capacity
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

ALTER TABLE background_job_reservations ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_reservations FORCE ROW LEVEL SECURITY;

CREATE POLICY background_job_reservations_isolation ON background_job_reservations
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

ALTER TABLE background_job_recurrences ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_recurrences FORCE ROW LEVEL SECURITY;

ALTER TABLE background_job_occurrences ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_occurrences FORCE ROW LEVEL SECURITY;

ALTER TABLE background_job_recipients ENABLE ROW LEVEL SECURITY;
ALTER TABLE background_job_recipients FORCE ROW LEVEL SECURITY;

CREATE POLICY background_job_recipients_isolation ON background_job_recipients
            USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND (organization_id IS NULL
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
                    OR current_setting('app.scope', true) = 'tenant'))
            WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                AND ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                    OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid));
        CREATE POLICY background_job_recipients_org_write_guard ON background_job_recipients AS RESTRICTIVE FOR UPDATE
            USING ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
        CREATE POLICY background_job_recipients_org_delete_guard ON background_job_recipients AS RESTRICTIVE FOR DELETE
            USING ((organization_id IS NULL AND NULLIF(current_setting('app.organization_id', true), '') IS NULL)
                OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid);
        CREATE TRIGGER tg_background_job_recipients_organization_id_immutable BEFORE UPDATE ON background_job_recipients
            FOR EACH ROW EXECUTE FUNCTION fn_organization_id_immutable();

CREATE TRIGGER tg_background_jobs_no_delete BEFORE DELETE ON background_jobs
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_jobs_no_truncate BEFORE TRUNCATE ON background_jobs
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_attempts_no_delete BEFORE DELETE ON background_job_attempts
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_attempts_no_truncate BEFORE TRUNCATE ON background_job_attempts
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_capacity_no_delete BEFORE DELETE ON background_job_capacity
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_capacity_no_truncate BEFORE TRUNCATE ON background_job_capacity
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_reservations_no_delete BEFORE DELETE ON background_job_reservations
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_reservations_no_truncate BEFORE TRUNCATE ON background_job_reservations
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_recurrences_no_delete BEFORE DELETE ON background_job_recurrences
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_recurrences_no_truncate BEFORE TRUNCATE ON background_job_recurrences
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_occurrences_no_delete BEFORE DELETE ON background_job_occurrences
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_occurrences_no_truncate BEFORE TRUNCATE ON background_job_occurrences
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_job_recipients_no_delete BEFORE DELETE ON background_job_recipients
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_no_delete();
    CREATE TRIGGER tg_background_job_recipients_no_truncate BEFORE TRUNCATE ON background_job_recipients
        FOR EACH STATEMENT EXECUTE FUNCTION public.fn_background_job_no_delete();

CREATE TRIGGER tg_background_jobs_envelope BEFORE INSERT OR UPDATE ON background_jobs
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_jobs_envelope();
CREATE TRIGGER tg_background_jobs_transition BEFORE UPDATE ON background_jobs
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_jobs_transition();
CREATE TRIGGER tg_background_job_attempts_guard BEFORE INSERT OR UPDATE ON background_job_attempts
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_attempts_guard();
CREATE TRIGGER tg_background_job_capacity_immutable BEFORE UPDATE ON background_job_capacity
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_capacity_immutable();
CREATE TRIGGER tg_background_job_reservations_guard BEFORE INSERT OR UPDATE ON background_job_reservations
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_reservations_guard();
CREATE TRIGGER tg_background_job_recurrences_guard BEFORE INSERT OR UPDATE ON background_job_recurrences
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_recurrences_guard();
CREATE TRIGGER tg_background_job_occurrences_guard BEFORE INSERT OR UPDATE ON background_job_occurrences
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_occurrences_guard();
CREATE TRIGGER tg_background_job_recipients_guard BEFORE INSERT OR UPDATE ON background_job_recipients
    FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_recipients_guard();
CREATE CONSTRAINT TRIGGER ct_background_jobs_attempt_counts AFTER INSERT OR UPDATE ON background_jobs
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_attempt_counts();
CREATE CONSTRAINT TRIGGER ct_background_job_attempts_counts AFTER INSERT OR UPDATE ON background_job_attempts
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_attempt_counts();
CREATE CONSTRAINT TRIGGER ct_background_jobs_recipient AFTER INSERT OR UPDATE ON background_jobs
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_recipient_receipt();
CREATE CONSTRAINT TRIGGER ct_background_job_recipients_receipt AFTER INSERT OR UPDATE ON background_job_recipients
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_recipient_receipt();

CREATE TRIGGER tg_background_job_recurrences_lease BEFORE INSERT OR UPDATE ON background_job_recurrences
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_control_lease();

CREATE TRIGGER tg_background_job_occurrences_lease BEFORE INSERT OR UPDATE ON background_job_occurrences
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_control_lease();

CREATE TRIGGER tg_background_job_recipients_lease BEFORE INSERT OR UPDATE ON background_job_recipients
        FOR EACH ROW EXECUTE FUNCTION public.fn_background_job_control_lease();

GRANT SELECT ON background_jobs, background_job_attempts, background_job_capacity,
    background_job_reservations, background_job_recipients TO learnstack_app;
GRANT INSERT (id, tenant_id, organization_id, definition_key, profile, queue, capacity_group,
    parameters, original_due_at, traceparent, causal_actor_user_id, causation_event_id, parent_job_id, recipient_id)
    ON background_jobs TO learnstack_app;
GRANT UPDATE (phase, normal_attempts, finalize_attempts, current_attempt_id, attempt_deadline,
    plan, plan_fingerprint, prepared_at, operation_id, final_outcome_attempt_id, finalization_status,
    finalization_reason, processed_at, terminal_reason, dead_lettered_at)
    ON background_jobs TO learnstack_app;
GRANT INSERT (id, tenant_id, organization_id, job_id, stage, ordinal, admission_token, deadline, final_outcome_attempt_id)
    ON background_job_attempts TO learnstack_app;
GRANT UPDATE (plan_fingerprint, operation_id, execute_intent_at, outcome, outcome_kind, outcome_at,
    quiescence_id, quiescence_kind, quiescent_at, no_start_at, transactional_cleanup_at, failure_policy)
    ON background_job_attempts TO learnstack_app;
GRANT INSERT (tenant_id, capacity_group) ON background_job_capacity TO learnstack_app;
-- PostgreSQL row locking requires an UPDATE privilege. The column is immutable;
-- this narrow grant permits SELECT FOR UPDATE, never a mutex identity mutation.
GRANT UPDATE (capacity_group) ON background_job_capacity TO learnstack_app;
GRANT INSERT (tenant_id, capacity_group, job_id, attempt_id) ON background_job_reservations TO learnstack_app;
GRANT UPDATE (released_at, release_reason) ON background_job_reservations TO learnstack_app;
GRANT UPDATE (accepted_job_id, accepted_at) ON background_job_recipients TO learnstack_app;
GRANT SELECT (id, tenant_id, organization_id, definition_key, profile, queue, capacity_group,
    original_due_at, created_at, recipient_id, plan_fingerprint, prepared_at, operation_id,
    final_outcome_attempt_id, finalization_status, finalization_reason, business_finalization_incomplete,
    phase, normal_attempts, finalize_attempts, current_attempt_id, ownership_token, ownership_kind,
    ownership_until, attempt_deadline, available_after, wake_generation, bridge_token, bridge_until,
    vendor_job_id, handoff_check_at, probe_after, unsuccessful_probes, last_error, quarantine_reason,
    terminal_reason, processed_at, dead_lettered_at) ON background_jobs TO learnstack_outbox_admin;
GRANT UPDATE (phase, ownership_token, ownership_kind, ownership_until, available_after,
    wake_generation, bridge_token, bridge_until, vendor_job_id, handoff_check_at, probe_after,
    unsuccessful_probes, last_error, quarantine_reason, terminal_reason, dead_lettered_at,
    business_finalization_incomplete) ON background_jobs TO learnstack_outbox_admin;
GRANT SELECT (id, tenant_id, organization_id, job_id, stage, ordinal, admission_token, admitted_at,
    deadline, final_outcome_attempt_id, plan_fingerprint, operation_id, execute_intent_at, outcome_kind,
    outcome_at, quiescence_id, quiescence_kind, quiescent_at, no_start_at, transactional_cleanup_at, failure_policy)
    ON background_job_attempts TO learnstack_outbox_admin;
GRANT SELECT ON background_job_capacity, background_job_reservations,
    background_job_recurrences, background_job_occurrences, background_job_recipients TO learnstack_outbox_admin;
GRANT INSERT (recurrence_key, revision, manifest_hash, target_definition_key, schedule, activates_at,
    anchor_at, period_microseconds, jitter_microseconds, recipient_policy, misfire_policy, next_scheduled_at)
    ON background_job_recurrences TO learnstack_outbox_admin;
GRANT UPDATE (superseded_at, next_scheduled_at, available_after, ownership_token, ownership_until,
    last_error, quarantined_at) ON background_job_recurrences TO learnstack_outbox_admin;
GRANT INSERT (id, recurrence_key, revision, manifest_hash, target_definition_key, recipient_policy,
    scheduled_at, jitter_microseconds, skipped_slots) ON background_job_occurrences TO learnstack_outbox_admin;
GRANT UPDATE (bounds_frozen_at, upper_tenant_id, upper_organization_id, after_tenant_id,
    after_organization_id, available_after, ownership_token, ownership_until, completed_at,
    last_error, quarantined_at) ON background_job_occurrences TO learnstack_outbox_admin;
GRANT INSERT (id, occurrence_id, tenant_id, organization_id, recurrence_key, revision,
    manifest_hash, target_definition_key, recipient_policy, scheduled_at, due_at)
    ON background_job_recipients TO learnstack_outbox_admin;
GRANT UPDATE (available_after, ownership_token, ownership_until, skipped_at, skipped_reason,
    last_error, quarantined_at) ON background_job_recipients TO learnstack_outbox_admin;
-- ADR-0103: the platform role reads job metadata for operator inspection through named columns only.
GRANT SELECT (id, tenant_id, organization_id, definition_key, profile, queue, capacity_group,
    original_due_at, created_at, phase, normal_attempts, finalize_attempts, available_after,
    ownership_kind, ownership_until, attempt_deadline, probe_after, unsuccessful_probes, last_error,
    quarantine_reason, terminal_reason, processed_at, dead_lettered_at, finalization_status,
    finalization_reason, business_finalization_incomplete, wake_generation)
    ON background_jobs TO learnstack_platform;
GRANT SELECT (tenant_id, capacity_group, job_id, attempt_id, reserved_at, released_at, release_reason)
    ON background_job_reservations TO learnstack_platform;

REVOKE ALL ON FUNCTION public.fn_background_job_no_delete() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_jobs_envelope() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_jobs_transition() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_attempts_guard() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_attempt_counts() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_capacity_immutable() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_reservations_guard() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_control_lease() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_recurrences_guard() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_occurrences_guard() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_recipients_guard() FROM PUBLIC;

REVOKE ALL ON FUNCTION public.fn_background_job_recipient_receipt() FROM PUBLIC;
```

### Job lifecycle projection

Tenancy declares the status meanings as closed metadata; the job framework owns
the exact minimal reads. No module service, query factory, delegate or arbitrary
tenant selector is constructed by tenantless orchestration. Raw key pages contain
at most 100 routes before eligibility filtering; their frozen upper bounds and
last examined key belong to the same transaction as recipient INSERTs. This is
an eligibility sweep, not a historical MVCC cohort. Recipient submission rechecks
the exact admitted route under application-role scope.

The additive Tenancy migration owns the projection grant. No table-level SELECT,
name/content/entitlement access or tenancy mutation is granted to the dispatcher:

```sql
GRANT SELECT (id,status,deleted_at,default_organization_id) ON public.tenants TO learnstack_outbox_admin;
GRANT SELECT (tenant_id,id,status,deleted_at) ON public.organizations TO learnstack_outbox_admin;
```

### P02b-4 stock Hangfire control storage

The migration owner applies the unmodified Hangfire.PostgreSql 1.21.1
Install.v3–v23 resources from
`backend/src/LearnStack.Infrastructure/Jobs/HangfireSql/`, using only the pinned
installer's `public` schema substitution and version bookkeeping. The resulting
version is exactly 23, with the ADR-0047 twelve-table/nine-sequence inventory. No
runtime DDL or degraded preparation is permitted.

Tables: `aggregatedcounter`, `counter`, `hash`, `job`, `jobparameter`, `jobqueue`,
`list`, `lock`, `schema`, `server`, `set`, `state`.
Sequences: `aggregatedcounter_id_seq`, `counter_id_seq`, `hash_id_seq`, `job_id_seq`,
`jobparameter_id_seq`, `jobqueue_id_seq`, `list_id_seq`, `set_id_seq`, `state_id_seq`.

The grant list below is exhaustive. Runtime SELECT/DELETE are table grants;
INSERT/UPDATE name every accepted stock column. `state` and `jobparameter` deletion
is only through the job cascade. Vendor objects have no tenant RLS: isolation is
exact ACL denial to app, platform and PUBLIC, and the confined dispatcher path. No
schema-wide grant is added.

Actual recurring `Job` hash writes lock their exact unsuperseded manifest with
`FOR SHARE` inside the stock vendor transaction. The trigger is `VOLATILE`, so
its activation query takes a fresh snapshot after any earlier row-lock wait.
`FOR KEY SHARE` does not exclude a non-key supersession UPDATE. Startup verifies
the function's volatility together with its body, owner, language and ACL.
Retained older hints remain valid finite metadata until repair; unchanged stock
updates may omit `Job` and are not claimed to pass through this replacement gate.

```sql
REVOKE ALL ON TABLE public."schema" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT ON TABLE public."schema" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."counter" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."counter" TO learnstack_outbox_admin;
GRANT INSERT ("id","key","value","expireat") ON TABLE public."counter" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."aggregatedcounter" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."aggregatedcounter" TO learnstack_outbox_admin;
GRANT INSERT ("id","key","value","expireat") ON TABLE public."aggregatedcounter" TO learnstack_outbox_admin;
GRANT UPDATE ("id","key","value","expireat") ON TABLE public."aggregatedcounter" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."hash" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."hash" TO learnstack_outbox_admin;
GRANT INSERT ("id","key","field","value","expireat","updatecount") ON TABLE public."hash" TO learnstack_outbox_admin;
GRANT UPDATE ("id","key","field","value","expireat","updatecount") ON TABLE public."hash" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."job" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."job" TO learnstack_outbox_admin;
GRANT INSERT ("id","stateid","statename","invocationdata","arguments","createdat","expireat","updatecount") ON TABLE public."job" TO learnstack_outbox_admin;
GRANT UPDATE ("id","stateid","statename","invocationdata","arguments","createdat","expireat","updatecount") ON TABLE public."job" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."state" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT ON TABLE public."state" TO learnstack_outbox_admin;
GRANT INSERT ("id","jobid","name","reason","createdat","data","updatecount") ON TABLE public."state" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."jobqueue" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."jobqueue" TO learnstack_outbox_admin;
GRANT INSERT ("id","jobid","queue","fetchedat","updatecount") ON TABLE public."jobqueue" TO learnstack_outbox_admin;
GRANT UPDATE ("id","jobid","queue","fetchedat","updatecount") ON TABLE public."jobqueue" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."list" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."list" TO learnstack_outbox_admin;
GRANT INSERT ("id","key","value","expireat","updatecount") ON TABLE public."list" TO learnstack_outbox_admin;
GRANT UPDATE ("id","key","value","expireat","updatecount") ON TABLE public."list" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."server" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."server" TO learnstack_outbox_admin;
GRANT INSERT ("id","data","lastheartbeat","updatecount") ON TABLE public."server" TO learnstack_outbox_admin;
GRANT UPDATE ("id","data","lastheartbeat","updatecount") ON TABLE public."server" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."set" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."set" TO learnstack_outbox_admin;
GRANT INSERT ("id","key","score","value","expireat","updatecount") ON TABLE public."set" TO learnstack_outbox_admin;
GRANT UPDATE ("id","key","score","value","expireat","updatecount") ON TABLE public."set" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."jobparameter" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT ON TABLE public."jobparameter" TO learnstack_outbox_admin;
GRANT INSERT ("id","jobid","name","value","updatecount") ON TABLE public."jobparameter" TO learnstack_outbox_admin;
GRANT UPDATE ("id","jobid","name","value","updatecount") ON TABLE public."jobparameter" TO learnstack_outbox_admin;
REVOKE ALL ON TABLE public."lock" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT SELECT, DELETE ON TABLE public."lock" TO learnstack_outbox_admin;
GRANT INSERT ("resource","updatecount","acquired") ON TABLE public."lock" TO learnstack_outbox_admin;
GRANT UPDATE ("resource","updatecount","acquired") ON TABLE public."lock" TO learnstack_outbox_admin;
REVOKE ALL ON SEQUENCE public."counter_id_seq",public."hash_id_seq",public."job_id_seq",public."state_id_seq",public."jobqueue_id_seq",public."list_id_seq",public."set_id_seq",public."jobparameter_id_seq",public."aggregatedcounter_id_seq" FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT USAGE ON SEQUENCE public."counter_id_seq",public."hash_id_seq",public."job_id_seq",public."state_id_seq",public."jobqueue_id_seq",public."list_id_seq",public."set_id_seq",public."jobparameter_id_seq",public."aggregatedcounter_id_seq" TO learnstack_outbox_admin;
```

The following first-party invoker guards belong to this migration, separately
from the unchanged provider scripts. `fn_` functions use a fixed search path and
migration ownership; `tg_` triggers remain ALWAYS enabled. Bootstrap verifies
exact source bodies, owners, settings, trigger shape and ACLs before constructing
actual stock storage. Queue and server pool tokens use bounded grammar, while
this binary's client/performer selects only its frozen finite queues; valid newer
capability queues do not refuse an older binary's startup. Invocation targets,
signatures and operational keys are closed; UUID/generation references remain
opaque and are not business admission.
Stock delayed scheduling retains either a numeric vendor ID or its explicit
`queue:id` form under the `schedule` key only. Both parts are bounded; this is
transport routing metadata, never tenant authority. An additive Platform-chain
migration upgrades already-installed guards and can restore the prior predicate.

```sql
-- ADR-0047: below-filter transport containment. No business payload or authority.
-- Functions are invoker-rights, migration-owned and have a fixed search path.
CREATE FUNCTION public.fn_hangfire_queue(value text) RETURNS boolean
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog
AS $$ SELECT value ~ '^[a-z][a-z0-9_]{0,49}$' $$;

CREATE FUNCTION public.fn_hangfire_server(value text) RETURNS boolean
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog
AS $$ SELECT value ~ '^learnstack-[a-z][a-z0-9_]{0,49}:[1-9][0-9]{0,9}:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$' $$;

CREATE FUNCTION public.fn_hangfire_recurrence(value text) RETURNS boolean
LANGUAGE sql STABLE SET search_path = pg_catalog, public
AS $$ SELECT EXISTS (SELECT FROM public.background_job_recurrences WHERE recurrence_key = value) $$;

CREATE FUNCTION public.fn_hangfire_invocation(data jsonb, args jsonb) RETURNS boolean
LANGUAGE plpgsql STABLE SET search_path = pg_catalog, public
AS $$
DECLARE parameter_types jsonb; argument0 jsonb; argument1 bigint; type_name text;
BEGIN
    IF jsonb_typeof(data) <> 'object' OR jsonb_typeof(args) <> 'array'
       OR octet_length(data::text) > 2048 OR octet_length(args::text) > 512
       OR jsonb_array_length(args) <> 2
       OR NOT data ?& ARRAY['Type','Method','ParameterTypes','Arguments']
       OR EXISTS (SELECT FROM jsonb_object_keys(data) key WHERE key NOT IN ('Type','Method','ParameterTypes','Arguments','Queue'))
       OR (data->>'Method') IS DISTINCT FROM 'RunAsync' OR (data ? 'Queue' AND data->>'Queue' IS NOT NULL AND NOT public.fn_hangfire_queue(data->>'Queue'))
       OR jsonb_typeof(data->'Type') <> 'string' OR jsonb_typeof(data->'ParameterTypes') <> 'string'
       OR jsonb_typeof(data->'Arguments') <> 'string'
       OR (data->>'Arguments')::jsonb <> args
       OR jsonb_typeof(args->0) <> 'string' OR jsonb_typeof(args->1) <> 'string'
    THEN RETURN false; END IF;
    parameter_types := (data->>'ParameterTypes')::jsonb;
    argument0 := (args->>0)::jsonb;
    IF (args->>1) !~ '^[1-9][0-9]{0,18}$' THEN RETURN false; END IF;
    argument1 := (args->>1)::bigint;
    type_name := data->>'Type';
    IF type_name = 'LearnStack.Infrastructure.Jobs.HangfireJobWakeup, LearnStack.Infrastructure' THEN
        RETURN parameter_types = '["LearnStack.SharedKernel.Jobs.BackgroundJobId, LearnStack.SharedKernel","System.Int64"]'::jsonb
          AND jsonb_typeof(argument0) = 'string'
          AND argument0 #>> '{}' ~ '^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$';
    ELSIF type_name = 'LearnStack.Infrastructure.Jobs.HangfireRecurrenceTick, LearnStack.Infrastructure' THEN
        RETURN parameter_types = '["System.String","System.Int64"]'::jsonb
          AND jsonb_typeof(argument0) = 'string'
          AND EXISTS (SELECT FROM public.background_job_recurrences WHERE recurrence_key = argument0 #>> '{}' AND revision = argument1);
    END IF;
    RETURN false;
EXCEPTION WHEN OTHERS THEN RETURN false;
END $$;

CREATE FUNCTION public.fn_hangfire_job_guard() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, public
AS $$
BEGIN
    IF public.fn_hangfire_invocation(NEW.invocationdata,NEW.arguments) IS DISTINCT FROM true
       OR (NEW.statename IS NOT NULL AND NEW.statename NOT IN ('Enqueued','Scheduled','Processing','Succeeded','Failed','Deleted'))
       OR (TG_OP = 'UPDATE' AND (NEW.id,NEW.invocationdata,NEW.arguments,NEW.createdat) IS DISTINCT FROM (OLD.id,OLD.invocationdata,OLD.arguments,OLD.createdat))
    THEN RAISE EXCEPTION 'hangfire_metadata_refused' USING ERRCODE = '23514'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tg_hangfire_job_guard BEFORE INSERT OR UPDATE ON public.job FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_job_guard();

CREATE FUNCTION public.fn_hangfire_state_valid(state_name text, state_reason text, state_data jsonb) RETURNS boolean
LANGUAGE plpgsql IMMUTABLE SET search_path = pg_catalog, public
AS $$
DECLARE pair record; allowed text[];
BEGIN
    allowed := CASE state_name
      WHEN 'Enqueued' THEN ARRAY['EnqueuedAt','Queue']
      WHEN 'Scheduled' THEN ARRAY['EnqueueAt','ScheduledAt']
      WHEN 'Processing' THEN ARRAY['StartedAt','ServerId','WorkerId']
      WHEN 'Succeeded' THEN ARRAY['SucceededAt','PerformanceDuration','Latency','Result']
      WHEN 'Failed' THEN ARRAY['FailedAt','ExceptionType','ExceptionMessage','ExceptionDetails','ServerId']
      WHEN 'Deleted' THEN ARRAY['DeletedAt','Exception'] ELSE NULL END;
    IF allowed IS NULL OR (state_data IS NOT NULL AND jsonb_typeof(state_data) <> 'object')
    THEN RETURN false; END IF;
    IF state_reason IS NOT NULL AND state_reason <> 'transport_redacted' THEN RETURN false; END IF;
    FOR pair IN SELECT * FROM jsonb_each(COALESCE(state_data,'{}'::jsonb)) LOOP
      IF NOT pair.key = ANY(allowed) THEN RETURN false; END IF;
      IF pair.key IN ('ExceptionType','ExceptionMessage','ExceptionDetails','Exception','Result') THEN
        IF pair.value IS DISTINCT FROM '"transport_redacted"'::jsonb THEN RETURN false; END IF;
      ELSIF jsonb_typeof(pair.value) <> 'string'
        OR (pair.key = 'Queue' AND NOT public.fn_hangfire_queue(pair.value #>> '{}'))
        OR (pair.key = 'ServerId' AND NOT public.fn_hangfire_server(pair.value #>> '{}'))
        OR (pair.key = 'WorkerId' AND pair.value #>> '{}' !~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$')
        OR (pair.key IN ('PerformanceDuration','Latency') AND pair.value #>> '{}' !~ '^[0-9]{1,15}$')
        OR (pair.key IN ('EnqueuedAt','EnqueueAt','ScheduledAt','StartedAt','SucceededAt','FailedAt','DeletedAt') AND pair.value #>> '{}' !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|\+00:00)$')
      THEN RETURN false; END IF;
    END LOOP;
    IF octet_length(COALESCE(state_data::text,'')) > 1024 THEN RETURN false; END IF;
    RETURN true;
EXCEPTION WHEN OTHERS THEN RETURN false;
END $$;
CREATE FUNCTION public.fn_hangfire_state_guard() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, public
AS $$
DECLARE field text;
BEGIN
    -- Redact before validating shape/size, including the stock disabled-filter fallback.
    IF NEW.reason IS NOT NULL THEN NEW.reason := 'transport_redacted'; END IF;
    IF jsonb_typeof(NEW.data) = 'object' THEN
      FOREACH field IN ARRAY ARRAY['ExceptionType','ExceptionMessage','ExceptionDetails','Exception','Result'] LOOP
        IF NEW.data ? field THEN NEW.data := jsonb_set(NEW.data,ARRAY[field],'"transport_redacted"'::jsonb); END IF;
      END LOOP;
    END IF;
    IF public.fn_hangfire_state_valid(NEW.name,NEW.reason,NEW.data) IS DISTINCT FROM true
    THEN RAISE EXCEPTION 'hangfire_metadata_refused' USING ERRCODE = '23514'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tg_hangfire_state_guard BEFORE INSERT OR UPDATE ON public.state FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_state_guard();

CREATE FUNCTION public.fn_hangfire_parameter_valid(parameter_name text, parameter_value text) RETURNS boolean
LANGUAGE plpgsql STABLE SET search_path = pg_catalog, public
AS $$
DECLARE value jsonb;
BEGIN
    value := parameter_value::jsonb;
    IF ((parameter_name IN ('CurrentCulture','CurrentUICulture') AND value = '""'::jsonb)
       OR (parameter_name = 'RetryCount' AND parameter_value = '0')
       OR (parameter_name = 'Time' AND parameter_value ~ '^[0-9]{1,15}$')
       OR (parameter_name = 'RecurringJobId' AND jsonb_typeof(value) = 'string' AND public.fn_hangfire_recurrence(value #>> '{}'))) IS DISTINCT FROM true
       OR octet_length(parameter_value) > 256
    THEN RETURN false; END IF;
    RETURN true;
EXCEPTION WHEN OTHERS THEN RETURN false;
END $$;
CREATE FUNCTION public.fn_hangfire_parameter_guard() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, public
AS $$
BEGIN
    IF public.fn_hangfire_parameter_valid(NEW.name,NEW.value) IS DISTINCT FROM true
       OR (TG_OP = 'UPDATE' AND (NEW.id,NEW.jobid,NEW.name) IS DISTINCT FROM (OLD.id,OLD.jobid,OLD.name))
    THEN RAISE EXCEPTION 'hangfire_metadata_refused' USING ERRCODE = '23514'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tg_hangfire_parameter_guard BEFORE INSERT OR UPDATE ON public.jobparameter FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_parameter_guard();

CREATE FUNCTION public.fn_hangfire_metadata_valid(table_name text, row_data jsonb) RETURNS boolean
LANGUAGE plpgsql STABLE SET search_path = pg_catalog, public
AS $$
DECLARE valid boolean := false; payload jsonb;
BEGIN
    CASE table_name
    WHEN 'jobqueue' THEN valid := public.fn_hangfire_queue((row_data->>'queue')) AND (row_data->>'jobid')::bigint > 0;
    WHEN 'server' THEN
      valid := public.fn_hangfire_server((row_data->>'id')) AND jsonb_typeof((row_data->'data')) = 'object'
        AND (row_data->'data') ?& ARRAY['WorkerCount','Queues','StartedAt']
        AND (SELECT count(*) FROM jsonb_object_keys((row_data->'data'))) = 3
        AND (row_data->'data')->>'WorkerCount' ~ '^([1-9]|1[0-6])$'
        AND jsonb_typeof((row_data->'data')->'WorkerCount') = 'number'
        AND jsonb_typeof((row_data->'data')->'Queues') = 'array' AND jsonb_array_length((row_data->'data')->'Queues') BETWEEN 1 AND 64
        AND NOT EXISTS (SELECT FROM jsonb_array_elements((row_data->'data')->'Queues') queue WHERE jsonb_typeof(queue) <> 'string' OR public.fn_hangfire_queue(queue #>> '{}') IS DISTINCT FROM true)
        AND (row_data->'data')->>'StartedAt' ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|\+00:00)$';
    WHEN 'counter','aggregatedcounter' THEN valid := (row_data->>'key') IN ('stats:succeeded','stats:deleted') OR (row_data->>'key') ~ '^stats:(succeeded|failed|deleted):[0-9]{4}-[0-9]{2}-[0-9]{2}(-[0-9]{2})?$';
    WHEN 'lock' THEN valid := (row_data->>'resource') IN ('locks:expirationmanager','public:locks:schedulepoller','public:recurring-jobs:lock')
        OR (row_data->>'resource') ~ '^public:job:[1-9][0-9]{0,18}:state-lock$'
        OR ((row_data->>'resource') LIKE 'public:lock:recurring-job:%' AND public.fn_hangfire_recurrence(substr((row_data->>'resource'),27)));
    WHEN 'set' THEN valid := (row_data->>'score')::float8 NOT IN ('Infinity'::float8,'-Infinity'::float8,'NaN'::float8)
        AND (((row_data->>'key') IN ('schedule','failed','succeeded','deleted','processing') AND (row_data->>'value') ~ '^[1-9][0-9]{0,18}$')
        OR ((row_data->>'key') = 'schedule' AND (row_data->>'value') ~ '^[a-z][a-z0-9_]{0,49}:[1-9][0-9]{0,18}$')
        OR ((row_data->>'key') = 'recurring-jobs' AND public.fn_hangfire_recurrence((row_data->>'value'))));
    WHEN 'list' THEN valid := (row_data->>'key') IN ('failed','succeeded','deleted') AND (row_data->>'value') ~ '^[1-9][0-9]{0,18}$';
    WHEN 'hash' THEN
      IF (row_data->>'key') LIKE 'recurring-job:%' AND public.fn_hangfire_recurrence(substr((row_data->>'key'),15)) THEN
        CASE (row_data->>'field')
        WHEN 'Job' THEN
          payload := (row_data->>'value')::jsonb;
          valid := public.fn_hangfire_invocation(payload,(payload->>'Arguments')::jsonb)
            AND payload->>'Type' = 'LearnStack.Infrastructure.Jobs.HangfireRecurrenceTick, LearnStack.Infrastructure'
            AND ((payload->>'Arguments')::jsonb->>0)::jsonb #>> '{}' = substr((row_data->>'key'),15);
        WHEN 'Queue' THEN valid := public.fn_hangfire_queue((row_data->>'value'));
        WHEN 'TimeZoneId' THEN valid := (row_data->>'value') = 'UTC';
        WHEN 'Cron' THEN valid := (row_data->>'value') = '* * * * *';
        WHEN 'V' THEN valid := (row_data->>'value') = '2';
        WHEN 'Misfire' THEN valid := (row_data->>'value') = '0';
        WHEN 'RetryAttempt' THEN valid := (row_data->>'value') ~ '^[0-6]$';
        WHEN 'LastJobId' THEN valid := (row_data->>'value') = '' OR (row_data->>'value') ~ '^[1-9][0-9]{0,18}$';
        WHEN 'CreatedAt','LastExecution','NextExecution' THEN valid := (row_data->>'value') = '' OR (row_data->>'value') ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|\+00:00)$';
        WHEN 'Error' THEN valid := (row_data->>'value') = 'transport_redacted';
        ELSE valid := false; END CASE;
      END IF;
      valid := valid AND octet_length(COALESCE((row_data->>'value'),'')) <= 2048;
    ELSE valid := false; END CASE;
    RETURN valid IS TRUE;
EXCEPTION WHEN OTHERS THEN RETURN false;
END $$;
CREATE FUNCTION public.fn_hangfire_metadata_guard() RETURNS trigger
LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, public
AS $$
DECLARE payload jsonb;
BEGIN
    IF TG_TABLE_NAME = 'hash' THEN
      IF NEW.field = 'Error' THEN NEW.value := 'transport_redacted'; END IF;
    END IF;
    IF public.fn_hangfire_metadata_valid(TG_TABLE_NAME,to_jsonb(NEW)) IS DISTINCT FROM true
    THEN RAISE EXCEPTION 'hangfire_metadata_refused' USING ERRCODE = '23514'; END IF;
    IF TG_TABLE_NAME = 'hash' THEN
      IF NEW.field = 'Job' THEN
        payload := NEW.value::jsonb;
        -- A fresh trigger query and SHARE lock serialize the actual vendor write
        -- with supersession, including waits before this trigger is entered.
        PERFORM 1 FROM public.background_job_recurrences
          WHERE recurrence_key = substr(NEW.key,15)
            AND revision = ((payload->>'Arguments')::jsonb->>1)::bigint
            AND superseded_at IS NULL
          FOR SHARE;
        IF NOT FOUND THEN
          RAISE EXCEPTION 'hangfire_metadata_refused' USING ERRCODE = '23514';
        END IF;
      END IF;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.jobqueue FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.server FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.counter FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.aggregatedcounter FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.lock FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.set FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.list FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();
CREATE TRIGGER tg_hangfire_metadata_guard BEFORE INSERT OR UPDATE ON public.hash FOR EACH ROW EXECUTE FUNCTION public.fn_hangfire_metadata_guard();

ALTER TABLE public."job" ENABLE ALWAYS TRIGGER tg_hangfire_job_guard;
ALTER TABLE public."state" ENABLE ALWAYS TRIGGER tg_hangfire_state_guard;
ALTER TABLE public."jobparameter" ENABLE ALWAYS TRIGGER tg_hangfire_parameter_guard;
ALTER TABLE public."jobqueue" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."server" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."counter" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."aggregatedcounter" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."lock" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."set" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."list" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
ALTER TABLE public."hash" ENABLE ALWAYS TRIGGER tg_hangfire_metadata_guard;
REVOKE ALL ON FUNCTION public.fn_hangfire_state_valid(text,text,jsonb), public.fn_hangfire_parameter_valid(text,text), public.fn_hangfire_metadata_valid(text,jsonb), public.fn_hangfire_queue(text), public.fn_hangfire_server(text), public.fn_hangfire_recurrence(text), public.fn_hangfire_invocation(jsonb,jsonb), public.fn_hangfire_job_guard(), public.fn_hangfire_state_guard(), public.fn_hangfire_parameter_guard(), public.fn_hangfire_metadata_guard() FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
GRANT EXECUTE ON FUNCTION public.fn_hangfire_state_valid(text,text,jsonb), public.fn_hangfire_parameter_valid(text,text), public.fn_hangfire_metadata_valid(text,jsonb), public.fn_hangfire_queue(text), public.fn_hangfire_server(text), public.fn_hangfire_recurrence(text), public.fn_hangfire_invocation(jsonb,jsonb), public.fn_hangfire_job_guard(), public.fn_hangfire_state_guard(), public.fn_hangfire_parameter_guard(), public.fn_hangfire_metadata_guard() TO learnstack_outbox_admin;

```

The shared source requires reset-safe PostgreSQL startup defaults
`statement_timeout=5000`, `lock_timeout=5000` and
`idle_in_transaction_session_timeout=5000`, driver connect/command defaults of
5 seconds plus cancellation cleanup of 1 second, `Enlist=false`, pool reset enabled
and raw error-detail/parameter logging disabled. No shared `transaction_timeout`
is introduced. Statement/lock deadlines apply per statement/acquisition; idle
cleanup terminates idle/aborted backend sessions, not client sockets. Warm reset,
successful outbox/delivery transactions and real aborted-idle cleanup require
production-source controls.

Wire serialization pins `CompatibilityLevel.Version_110`, simple assembly type
names and `TypeNameHandling.None`; the two instance `Task RunAsync` targets accept
`BackgroundJobId,long` and `string,long`, with no serialized cancellation token.
Provider preparation/degraded startup/enlistment/long polling are false; native
queue transactions and sliding invisibility are true. Accepted
[ADR-0058](../decisions/0058-bounded-stock-hangfire-maintenance.md) suppresses only
the exact stock counter aggregator and statistics-history filter through public
hooks, retaining stock expiration/heartbeat and required admission/retry filters.
Every enabled command retains finite driver read/write I/O bounds; server SQL
tests alone do not prove them. Exact component/filter inventories and the positive
one-millisecond internal expiration interval must be verified before workers start.

Version/guard/ACL failure refuses the explicit storage bootstrap before worker
construction. Contract-only registration remains lazy and activates no worker.
The [Step 2 record](../roadmap/phase-02b-delivery-log.md#p02b-4-step-2--storage-and-guarded-vendor-bootstrap-2026-10-16)
owns delivery status: Step 2 implements idle-session settings and source/reset
qualification. The [Step 4 continuation](../roadmap/phase-02b-delivery-log.md#source-lifetime-and-facade-continuation-2026-10-16)
owns current runtime/source qualification and full-step review dispositions.
Step 4 is locally complete after both full review rounds and verified corrections.
Later SQL lanes require fresh capacity qualification; Step 9 owns full
observation/enforcement.

#### Shared dispatcher source lifetime and capacity

The shared `PrivilegedDataSource` treats container disposal as a request. Actual
source disposal waits for positive completion of `BackgroundJobRuntime` and both
actual messaging processors' startup/main-loop source use. A finite `StopAsync`
return, timeout, fault or cancellation supplies no positive completion witness.
Already-owned completion/removal SQL retains access during ordinary host stop.
Failed actual source disposal remains recorded; repeated disposal cannot turn the
driver's later no-op into cleanup evidence.

The dispatch and bridge stores retain concrete connections and disposal tasks on
connection-cleanup failure and seal later acquisitions. Each messaging store has
two fixed ownership slots for terminal-COMMIT reconciliation and a third, reserved
for the operator recovery owner of [ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md),
so an operator's reset can never take the slot the dispatcher's own reconciliation
needs and a second concurrent operator call is refused as unavailable; the bridge
has one serialized SQL slot. These witnesses concern physical-source release, not all
application callbacks or private driver tasks. Failed opens rely on the pinned
driver's qualified ordinary unwind; an arbitrary driver-cleanup fault is not a
release guarantee.

`BackgroundJobPhysicalCapacity` calculates the current Step 8 floor as
`W + 4P + 2C + 20 + U = 2W + 8P + 2C + 20`, where `W` is total workers, `P` is
pools, `C` is control pools and `U = W + 4P` is retained invocation owners.
Each invocation issues at most one privileged routing, recovery acquisition,
confirmation or checkpoint-history SQL operation at a time, including actual
cleanup. A clean unavailable history retry follows cleanup in that same slot;
it does not add another simultaneous checkout.
The original eleven covers two shared components, four bridge calls, one bridge
SQL lane and two depth-two messaging lanes; the operator recovery owner adds one
lane in each messaging store, which makes thirteen. Step 5 adds one batch-renewal slot,
one recovery slot plus its fresh-probe slot, and one terminal slot plus its
fresh-probe slot. Step 8 adds one serialized recurrence SQL lane and one separately
owned native recurring-manager call. The latter reuses its dedicated provider
connection for its stock lock and write transaction. A held native call cannot
consume another recurrence SQL slot. Failed cleanup retains the concrete owner
and seals that lane;
probes do not recursively acquire another probe. The default topology requires
**54**; the maximum valid topology requires **160**. Pooled startup refuses a
lower `MaxPoolSize` before bootstrap, using settings captured from the same
immutable configuration as the source. Nonpooling remains allowed with the same
owner bounds; its positive `MaxPoolSize` is not a physical-checkout cap.

The floor is a conservative supported envelope, not an observed simultaneous
peak. Its complete acquisition ledger is:

| Allowance | Actual owner / nesting boundary |
|---|---|
| `W` | One stock worker acquisition lane per declared worker; a storage wrapper alone is not a physical checkout. |
| `4P` | Per-generation metadata heartbeat, watchdog, cancellation watcher and lifecycle allowance; retained cleanup still belongs to that one generation. |
| `2C` | Delayed and recurring schedulers, each with parallelism one and sequential reuse of its outer distributed-lock connection. |
| Original eleven | Shared expiration and fetched-job heartbeat; four bridge native calls plus serialized SQL; two concrete slots in each messaging store. |
| Two operator lanes | The third slot of each messaging store, reserved for the operator recovery owner ([ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md)); a second concurrent operator call on a store is refused and does not wait. |
| Five control slots | One batch renewal, control/recovery plus fresh probe, terminal plus fresh probe; unconfirmed cleanup seals each lane. |
| Two recurrence slots | One serialized SQL flight and one native manager, including actual return and cleanup. |
| `U` | One privileged routing/recovery/history/status flight per admitted invocation, including retained cleanup; application work uses the separate source. |

Lifecycle activity need not overlap every normal child, and control-tick invocation
reserve is conservative. Ordinary stock worker state locks are released before
`PerformJob`; their wrapper lifetime does not prove a nested physical checkout
throughout business execution. Genuine scheduler, native-client lock and
original/fresh-probe nesting remain included. Long polling/reconnect or another
source borrower changes this ledger and requires requalification.

The API application source has one `ApplicationDataSourceLifetime` owner and a
stable `Lazy<NpgsqlDataSource>` registration, without a raw-source DI alias.
Container disposal requests release; actual release waits for the same job and
messaging completion witnesses. Each job invocation's `JobApplicationSourceOwner`
permits one main unit and one independently tracked business auxiliary operation.
The [authorization/evidence extension](#authorization-and-evidence-source-ledger)
adds separate globally bounded tracked lanes; it does not widen that business pair. Cache
waiter expiry cannot replace the actual loader, connection or failed cleanup.
The four closed auxiliary helpers are audit-config, standalone/best-effort audit,
tenant flags and killswitch reads; nested ordinary work shares the same main unit.
The job-only application floor is `2Ub + 2 + 8`, where `Ub` sums workers-plus-four for
both transactional and external pools: **32** by default and **128** at the
maximum business-pool topology. The existing terminal lane owns one sequential
NoStart application owner with one main and one tracked auxiliary slot per API
instance. Step 8 adds four recipient submission owners, each with the same
main/auxiliary pair. This is a bound on all locally retained recipient owners,
including live work and unresolved receipt history; it does not add stock worker
slots. Adding control pools adds neither terminal nor recipient application owners.
External Prepare, read, Arm, Outcome, recovery checkpoints and fresh Finalize
use the same sequential main/auxiliary inventory; their phase count is not a
connection multiplier. The facade fixture for privileged maximum 160
has eight pools of four workers, six of them control, and requires 42 application
connections. Other worker distributions can share the same privileged maximum
with a different application floor; neither maximum substitutes for calculating
both manifests from the actual topology.
Unrelated HTTP/delivery demand requires separately budgeted headroom. This floor
is not a bound on arbitrary arrivals or total application-source demand.

Step 6 reuses the recovery/probe lane for capacity acquisition and parked probes.
Its app checkpoint follows positive main/auxiliary/callback cleanup on the same
invocation source owner, with old bindings permanently closed. One prebound
checkpoint slot retains actual work and cancellation cleanup; a failed cleanup
cannot start another scope. This sequential phase adds no simultaneous main or
auxiliary checkout. The [Step 6 record](../roadmap/phase-02b-delivery-log.md#p02b-4-step-6--tenant-capacity-reservations-2026-10-16)
owns passing local qualification, both completed full review rounds and verified
corrections.

These are current acquisition inventories under Accepted ADR-0047, not
deployment-wide PostgreSQL capacity guarantees. Independent progress at each
supported boundary has source-specific qualification in the
[Step 9 record](../roadmap/phase-02b-delivery-log.md#combined-physical-capacity-qualification).
The combined real-owner proof at the default52 configuration complements the
complete ledger and existing topology/retention controls; it does not claim52
simultaneously busy connections or a tight empirical minimum.
Later SQL lanes require a new census and requalification. The accepted
[authorization/evidence ledger](#authorization-and-evidence-source-ledger) owns
P03-2's additional lanes and mandatory local PgBouncer progress proof; Phase 11
owns measured production capacity and actual deployment qualification.

<a id="proposed-p03-1-identity-storage-annex"></a>

## Identity storage contract

**Status: Global/contextual storage and common audit implemented.** Derived from
[ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md),
[ADR-0073](../decisions/0073-scoped-membership-and-identity-data-foundation.md) and
[ADR-0074](../decisions/0074-membership-admission-under-ordered-locks.md).
The active clauses above adopt the bounded exceptions below. Current applied
global tables, grants, three global owner functions, two contextual functions and
five contextual tables are implemented. The four login roles are unchanged.
The [Identity specification](../modules/identity/README.md) owns the adopted
Membership, profile, Role and assignment shapes; this annex owns their database
authority boundary and the global exceptions.
P03-1 delivers the internal creation core, seed adoption and ordinary
existing-binding lookup. New-user HTTP/native-BFF activation belongs to P03-3;
this annex adds no P03-1 HTTP endpoint.
The Accepted [P03-3 extension](#p03-3-storage-and-replay-contract) owns its new
budget/discovery functions, seed preservation and protected durable replay. Those
extensions require their own applied-schema and runtime proof before activation.

<a id="proposed-global-class-and-authority-anchor"></a>

### Global class and authority anchor

`users` belongs to a seventh, **global self-identity**, class. It has no tenant or
organization column. ENABLE/FORCE RLS and a DbContext-parameterized EF filter
independently restrict ordinary reads to the immutable verified authority/subject
key. Missing, reset or malformed authority cannot select a row. The filter uses
the current scoped values, never a model-cache literal, raw caller input or only
UserId. The global class is not an exemption from transaction/capture guards.

| Relation / field | Implemented global storage contract |
|---|---|
| `identity_authority` | Platform-scoped singleton, `id = 1` primary key and CHECK; immutable unique `authority_id uuid`; one current exact issuer URI. No tenant filter and no User/person fields. |
| `users.id` | Permanent UserId UUIDv7 primary key, allocated through the existing injected ID source only after serialized absence is established. |
| `users.authority_id`, `subject_key` | AuthorityId references the singleton's stable authority UUID; `subject_key bytea` has exactly 32 bytes. Unique `(authority_id, subject_key)` has no partial predicate and survives closure. |
| `users.provider_subject` | Nullable, sensitive exact opaque provider subject. Active requires a nonempty value; Closed requires NULL. Closing permits NULL; the closure's [trigger exception](#the-users-trigger-exception) keeps the value from Active to Closing, for the provider removal, and removes it from Closing to Closed. |
| `users.status` | Closed CHECK set `Active`, `Closing`, `Closed`; ordinary bootstrap inserts Active only. Closing and Closed refuse new admission. Only the platform session's closure moves it, Active to Closing and Closing to Closed, under the [trigger exception](#the-users-trigger-exception); nothing returns to Active. |
| `users.creation_audit_id`, `creation_audit_timestamp` | Immutable complete central-audit key, allocated centrally with timestamp normalized once to PostgreSQL microsecond precision. Deferred creation guards verify it before commit; no perpetual cross-module foreign key or purge veto. |
| User audit/concurrency fields | All six inherited audit columns and the existing row-version convention. CHECK requires `deleted_at` and `deleted_by` to remain NULL: closure uses status, not soft deletion. |

The authority anchor is installed once using the deploy/installer's migration
credential, before bootstrap is enabled. It is not derived anew from a changed
issuer URL, realm import or application restart. Application configuration must
match its exact current issuer; mismatch refuses admission without allocating a
new authority or binding. `learnstack_app` has SELECT only on the anchor, with an
explicit platform read predicate; it has no INSERT, UPDATE or DELETE privilege.
The owner has an explicit installation policy under FORCE RLS. The installer
refuses an existing conflicting anchor instead of repairing it automatically.
Qualify the anchor/configuration pair before enabling identity admission; the
request path uses that immutable admitted configuration and performs no anchor
lookup before the subject quota. A changed pair requires requalification, not
live replacement of a request's verified authority.
Only the controlled issuer rebind of
[ADR-0104](../decisions/0104-controlled-issuer-rebind.md) changes `issuer`, through the
[confined sixth role](#controlled-issuer-rebind-storage) used by one offline tool,
with verified continuity and a freeze boundary; no runtime role has a path to it.

**Canonical subject-key encoding.** Compute SHA-256 over three concatenated
length-prefixed byte strings: UTF-8 `learnstack.identity.subject.v1`, the stable
AuthorityId's 16 UUID bytes in RFC/network byte order, and the exact opaque
subject's UTF-8 bytes. Each length is an unsigned 32-bit big-endian byte count.
Do not use the issuer URL, .NET's mixed-endian UUID array representation, trimming
or case folding. The verified-subject owner computes the key; a request supplies
neither it nor AuthorityId. An Active match with a different retained raw subject
refuses as a collision, without aliasing, repair or a new actor. A Closed key
always refuses even though its raw subject is gone. The digest remains linkable
personal data; it is neither anonymisation nor authentication authority.

<a id="proposed-global-owners-and-privileges"></a>

### Global owners and privileges

The four-role global-User baseline is unchanged; ADR-0097 adds a separate
[confined machine login](#provider-event-intake-storage), not a global-User owner.
Global runtime owners connect as
`learnstack_app`, NOBYPASSRLS. Each transaction announces only its verified
`app.identity_authority_id` and `app.identity_subject_key` (canonical lowercase
hex of the 32-byte key), using parameterized transaction-local setters. Neither
the platform sentinel nor any other tenant is announced. The owner binds those
values immutably to its actual connection/transaction; pool reuse, cancellation,
rollback and nested calls cannot retain or retarget them. Global and tenant
owners cannot join each other's transaction mode.

Internal lookup, seed adoption and reconciliation are implemented. New-user
HTTP/native bootstrap follows the [activation contract](11-security.md#p03-3-new-user-http-and-native-activation-gate);
[Phase 03](../roadmap/phase-03-identity-admin.md) owns qualification and packet status.

| Owner contract | Granted operation and lifetime |
|---|---|
| Global self lookup | Short physically READ ONLY app transaction; exact authority/key query, retained-subject collision check and status check; closes before tenant resolution. No allocation or mutation intent. |
| Global bootstrap | One READ COMMITTED app transaction; subject-key advisory lock, fresh lookup, allocation only when absent, first User INSERT and central MUST audit, then commit. A unique constraint is the final concurrent-write backstop. |
| Trusted seed adoption | Separately enumerated development owner with credential-free verified provider facts and fixed seed actor; same global insertion/audit guards, never ordinary HTTP adoption. |
| Global audit reconciliation | New central owner for one captured failed/indeterminate creation intent, with the captured subject announcement and its own bounded app transaction; no general sentinel writer. |

**Prepared owner and creation reference.** The common coordinators extend
the existing `PreparedDeliveryOwner` lifetime pattern. The implemented
`PreparedGlobalIdentityOwner` has a distinct global authority kind;
ReadOnly/ReadWrite alone cannot distinguish tenant/global owners.

1. The exact internal descriptor prepares a fresh physical READ COMMITTED owner,
   with no inherited tenant, audit frame or transaction. Its single-use handle
   binds the actual unit, connection, transaction, generation, verified subject
   and fixed source. The new identity setter clears unrelated tenant authority,
   announces the verified identity scope and never calls a tenant setter.
2. Await the exclusive subject-key advisory lock, then freshly read the exact
   binding. An eligible existing binding returns its actor without allocation,
   creation intent or creation-handler construction. Collision/nonadmission also
   declares no mutation intent. The prepared handle owns cleanup on every exit.
3. Only serialized absence enters the common audit coordinator's typed global
   entry. It checks the central MUST catalogue, opens the capture frame and
   allocates the target actor and creation intent. An immutable, narrow
   `GlobalIdentityCreationReference` exposes the exact audit `(id, timestamp)` to
   this invocation's deferred handler; subject, target, source and owner binding cannot be replaced
   by a handler, request or a second intent lookup.
4. The common transaction coordinator consumes the original prepared owner once,
   constructs/invokes the handler and flushes its tracked User with that reference.
   The central pending seam composes/writes the success row on this same physical
   transaction. The ordinary common frame still owns completion, outcome reporting
   and cleanup; the outer audit frame still owns reconciliation and clearing.

Unconsumed, foreign, stale, disposed or reused handles refuse and clean up their
own frame. No private Identity audit writer, replacement transaction, synthetic
tenant context or handler-owned capture manipulation is admitted.

`users` grants app SELECT and column-level INSERT only for the declared initial
identity, status, creation-reference and inherited creation fields. It grants no
app UPDATE, DELETE or TRUNCATE, no profile refresh and no directory read. Its one
permissive isolation policy has role-qualified app self and `learnstack_migration`
owner arms in USING. These are row-visibility predicates, **not SELECT-only
policies**: USING also selects UPDATE/DELETE targets. Explicit WITH CHECK admits
only app self-qualified initial values; grants and command-specific creation/
immutability guards confine those values to the first INSERT. Unconditional
BEFORE DELETE and BEFORE TRUNCATE guards preserve bindings for every role,
including owner/definer execution. FORCE RLS does not govern TRUNCATE, and absent
app grants do not constrain the owner. DDL-capable disabling/dropping of guards
is outside this trust boundary; no admitted definer body performs such DDL.
Later lifecycle/profile writers need separately accepted grants and guards. The one
lifecycle writer is the platform session's closure, under its column grant and the
[trigger exception](#the-users-trigger-exception) of
[Account closure storage](#account-closure-storage); the policy and the application
role are unchanged by it, and the platform role bypasses the policy.

<a id="proposed-global-central-audit-branch"></a>

### Global central-audit branch

`TenantId.PlatformSentinel` gains a second explicitly named attribution class:
global identity creation, including its failed/indeterminate attempts. It remains
storage attribution, never tenant authority. The discriminator is the conjunction
of sentinel tenant, NULL organization, module `identity`, operation
`identity.user.create`, MUST/SecurityEvent, and closed `metadata.identity_source`
`identity-bootstrap` or `identity-seed-adoption`. Source is fixed by the admitted
owner, never by the body. The existing platform-admin class and its writer remain
distinct. Audit metadata carries the verified `identity_authority_id` and
`identity_subject_key`; it contains neither raw issuer/subject nor credentials.
Extend `AuditIntent`, captured attribution and the shared `AuditDraftComposer`
with a closed typed global-creation value carrying this scope, source, target and
creation reference. Central composition generates the metadata for both success
and reconciliation; no arbitrary metadata/draft port is exposed. Bootstrap's
authenticated audit actor is NULL; seed adoption uses its fixed SystemActor.

This is the adopted bounded departure from `audit_log` taking the tenant
template **unmodified**, not a change to the reusable tenant template:

- Keep one permissive isolation policy. Its USING retains the ordinary tenant/org
  branch with exactly the existing semantics, and adds only an explicitly
  `current_user = 'learnstack_migration'` global-identity evidence-read arm with
  the complete discriminator above. App tenant readers and direct self reads
  receive no global SELECT arm. There is no general owner/platform sentinel arm.
- Its explicit WITH CHECK retains the ordinary tenant/org branch exactly, and
  adds the app-role global-identity branch bound to the verified authority/key,
  admitted global owner, exact discriminator and target. The new branch is
  INSERT-only through the command-specific global insertion guard; WITH CHECK
  alone does not distinguish INSERT from UPDATE. Absent app UPDATE/DELETE grants,
  existing restrictive org guards and append-only enforcement remain in place.
- The global guard requires the row's captured subject/key, source, operation and
  target to agree with the enrolled physical owner. A missing owner, foreign
  subject, caller-supplied metadata or another sentinel operation refuses. A
  transaction-local string alone is not the owner's provenance proof.
- Central methods `WriteGlobalIdentityPendingAsync` and
  `ReconcileGlobalIdentityAsync` are the only new writer paths. The former accepts
  only the enrolled live business transaction; the latter only its captured
  typed non-success intent. Ordinary `WritePendingAsync` explicitly refuses
  sentinel/global intents and global owners before batch SQL.
  Standalone/best-effort sentinel refusals stay.
  Ordinary audit entry, transaction entry and tenant/provisioning setters reject
  global enrollment before declaration, joining or announcement. EF command and
  capture admission accept only the exact Identity owner/transaction, never a
  blanket unresolved-context or table-name exemption. Global entry rejects tenant,
  provisioning, delivery, job and platform nesting. `WritePlatformScopeAsync`
  rejects the global discriminator; its platform class and the exact terminal
  event/job seams remain separate. No global owner receives producer/outbox
  tenant-announcement authority.
- A success row and its first User mutually validate the complete audit key,
  authority/key, target actor, source, operation and successful outcome through
  deferred insertion guards on the same transaction. A failed/indeterminate row
  requires no User witness and cannot satisfy that reciprocal success guard;
  neither its presence nor successful validation proves User absence.
  Reconciliation preserves the intent ID and takes a fresh standalone timestamp.
  Exact-key duplicates require the bounded evidence read below; a 23505 by itself
  never proves a matching audit row or a business COMMIT.

After the final business/audit writes, await `SET CONSTRAINTS ALL IMMEDIATE` on
the enrolled owner **before** the common coordinator's committing flag/commit
admission. No later mutation, intent declaration, callback or reset to DEFERRED
is permitted. A guard refusal follows the existing precommit rollback path and
failed reconciliation. The deferred guards remain a database backstop for an
omitted preflight. Physical COMMIT faults retain the existing uncertain-outcome
contract; successful preflight, cancellation and cleanup are not COMMIT evidence.
No blanket SQLSTATE-to-rollback inference is introduced.

Global classification reads the central baseline catalogue directly; no tenant
AuditConfig lookup or suppression allowance applies. Ordinary binding reads make
no mutation intent. P03-9/G13 owns privileged global audit consumption; this
contract adds no user or tenant endpoint for those rows. Existing retention and
permitted redaction remain separate from insertion-time witness validation.

<a id="proposed-confined-owner-functions"></a>

### Confined owner functions

The first three functions are installed in Step 3; the two Membership functions
are installed in Step 4. All execute as
`learnstack_migration`, NOBYPASSRLS, under FORCE RLS, on the caller's existing
physical transaction. No migration credential enters runtime configuration.
SECURITY DEFINER adds the explicitly accepted runtime owner-execution exception;
it is not ordinary app isolation. Acceptance alone installed no function; the
Step 3 migration installs only its qualified global subset; Step 4's forward
migration installs the contextual pair.

| Function contract | Bound input / permitted result |
|---|---|
| `fn_identity_user_creation_audit_guard()` | Deferred User INSERT trigger; reads only the exact creation audit key and verifies the complete global discriminator/subject/target/outcome. Returns no audit row. |
| `fn_identity_audit_creation_guard()` | Deferred global audit INSERT trigger; verifies the exact User creation reference for success, or the captured subject/target and non-success class for reconciliation. Returns no User/profile row. |
| `fn_identity_audit_evidence(id, timestamp, authority_id, subject_key, target_id, source, outcome)` | Central duplicate checker only; all inputs come from its captured intent and must agree with the transaction's announced authority/key. Returns a Boolean exact match of the complete audit key, discriminator, subject, target, source and outcome, never metadata/profile/list data. |
| `fn_identity_membership_admission_guard()` | Membership INSERT, Suspended-to-Active and every assignment-addition trigger; target comes from the actual Membership or its tenant-composite parent. Verifies its already-held exclusive User fence and freshly checks eligibility before mutation, including after the complete ordered plan holds tenant fences. Acquires no User key; returns no User fields. |
| `fn_identity_admin_admission_state(user_id, tenant_id)` | Last-admin guard only; target must be a candidate Membership in the already admitted tenant invariant check. Returns one admission Boolean; takes no second User lock while holding the tenant lock. |

These functions have fixed `search_path = pg_catalog`, schema-qualified relations,
no dynamic SQL, no identity/tenant setters and no provider/person-field projection.
Revoke PUBLIC execution in the same migration transaction that creates them;
grant app execution only for the enumerated callable contracts. Trigger functions
are entered only by their declared table/command; no generic UserId probe or SQL
executor is exposed. Exact function-body, ownership, privilege, trigger and
call-site census controls reject widening or an additional definer function.

After a unique error, evidence runs on a clean bounded reconciliation transaction,
not the aborted INSERT transaction. Only a matching exact key can be swallowed;
missing, mismatched or unavailable evidence follows the central failure/health
contract. Original-success evidence uses the intent's original declaration key
and reciprocal User creation reference. A fresh failed/indeterminate duplicate
proves only that exact audit row is durable; it cannot establish business success.
An original success and fresh indeterminate row may coexist after a lost COMMIT
acknowledgement. The function never substitutes another timestamp or outcome.

The owner-read arms are role-qualified inside each relation's single isolation
policy. The audit arm admits only the global identity discriminator, not tenant
or platform-admin evidence. Every function also uses its own exact key predicate;
an existing tenant GUC cannot widen its query through the ordinary policy branch.
User reads project only admission status or the identity/creation-reference fields
required by the named guards. Table ownership inherently carries column
privileges: this is confinement of function projections and call sites, not a
claim that column grants restrict the owner to those columns.

The historical host-lookup definer rejection above remains its historical
decision: that table's policies grant the owner no read. This contract instead
explicitly admits narrow owner reads for a new class and the global audit branch.
It adds neither BYPASSRLS nor a fifth login role, and changes no existing host
lookup. The alternatives and their trade-offs belong to ADR-0072.

<a id="proposed-lock-snapshot-and-adoption-conditions"></a>

### Lock, snapshot and adoption conditions

The in-memory enrollment marker is checked by the common transaction/capture
coordinator and central writer against the actual connection/generation. SQL
policies cannot inspect that CLR marker or validate JWT signatures: they enforce
the announced values, role and exact row constraints. As with tenant GUCs, a
compromised application SQL credential is not made safe by a context string.
No hidden enrollment table or purported database JWT verifier is introduced.

Global audit policy/guard SQL belongs to central Audit infrastructure. The first
Identity migration invokes its enumerated installer on the migration connection,
after the existing Audit schema prerequisite. The bounded, implemented
`IdentityCreationWitnessInstaller` exception admits only installation of the two
reciprocal creation guards and exact evidence function over the declared User creation
reference and Audit discriminator fields. Identity migration/handler source
contains no copied audit SQL; core infrastructure gains no module assembly/entity
reference. The exception permits no general cross-module joins or additional
Audit writer. Exact installer, function-body, table-reference and call-site
censuses extend the existing module/audit SQL guards; the sixth migration chain
and prerequisite order receive independent applied-schema proof.

Contextual lifecycle, scope-compatibility and final-admin guards are SECURITY
INVOKER, with fixed search path and canonical tenant context. They use the named
state-only owner function only for global eligibility. Every Membership mutation
must leave an eligible tenant-wide Tenant Admin, including first creation;
protected Role/kernel changes cannot remove that minimum. Role initialization
may precede any Membership. Completion is derived from actual approved templates
and that admin, never an ordinarily writable flag. Trial, Active and Suspended
tenants preserve administration; Archived supplies no implicit exception. This
closes only Membership/Role mutations, not the future Tenancy archive workflow.

**Canonical advisory key.** SHA-256 hashes a sequence of unsigned-32-bit
big-endian-length-prefixed byte strings: UTF-8 `learnstack.identity.lock.v1`,
UTF-8 lock kind (`subject`, `user`, or `tenant`), then either AuthorityId's 16
RFC/network-order UUID bytes and the 32-byte subject digest (`subject`), or the
corresponding UserId/TenantId's 16 network-order UUID bytes. Interpret the first
eight digest bytes as a signed two's-complement big-endian 64-bit PostgreSQL
advisory key. Application and SQL implementations use identical fixed test
vectors; neither runtime hash functions nor .NET mixed-endian UUID bytes qualify.
Collisions serialize unrelated work only; exact row predicates remain mandatory.

Bootstrap takes its exclusive subject key before reading absence. Membership
creation/reactivation and **all** assignment additions take the target User's
exclusive admission key before any tenant key. Tenant keys use SHARED mode for
profile, nonadministrator and organization-scoped mutations; first-admin
creation, administrator eligibility/assignment changes and protected Role/kernel
changes use EXCLUSIVE mode. Derive the strongest required mode from actual
OLD/NEW transitions and protected capabilities before locking, not a caller's
label. Acquire all required User keys, then tenant keys, in stable order within
each family; never upgrade a held shared tenant lock or acquire another User
key beneath it. Ambiguous or post-wait changed classification refuses, rather
than upgrading. A multi-write owner acquires its strongest complete lock set
before mutation. Last-admin checks acquire no further User key.

Closed seed authority and scope lifecycle are checked before lock acquisition;
P03-2 owns live permission checks. Revalidate actual scope/Role/parent facts in
a separate fresh post-wait read before mutation. For the admission operations
above, the real BEFORE trigger freshly checks global eligibility while the
complete ordered User/tenant plan is preheld. The exclusive User fence remains
held transactionally through check and completion. Profile-only updates,
suspension/revocation and assignment removals do not automatically acquire a
User fence; their required tenant mode still follows actual protected changes.
The one exception to a Revoked Membership's immutability is the erasure's clearing
([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) § 5):
the guard passes an `UPDATE` of a Revoked Membership's profile that sets the display
name and the locale to NULL and the custom values to `[]`, and only while the
subject's exclusive User fence is held on the connection and that subject's `erasure`
request for the Membership's group is `fulfilling` and names that Membership in its
frozen snapshot; such an update requires the tenant key EXCLUSIVE. The request guard
admits a request born `fulfilling` only as a closure's fan-out erasure of a subject who
is Closing ([the User status witness](#the-user-status-witness)), so the application
role cannot create that witness for a person no closure has begun. Every other write
under a Revoked parent still raises `P0304`, apart from the assignment removals the
guard already admitted; the profile's `DELETE` is refused earlier, by the missing
grant.
`DataErasureGuardTests` removes each condition alone as `learnstack_app`, and
`EducationStructureTests` pins the function body.
Exclusive User mode retains the adopted per-User admission serialization, rather
than merely excluding closure. A shared admission alternative needs a separate
decision. No additional callable User reader or synthetic preparation trigger is
admitted by this read-timing change under ADR-0074.

Both modes freshly verify the total eligible tenant-wide-admin invariant for
every Membership/child mutation and protected post-initialization Role change.
The finite first Role-creation acts have their separate SHARED-lock exception:
freshly require that no Membership has existed in the tenant and that the exact
admitted initial manifest/source is being created. Existing Role edits, grant
upgrades and repairs cannot use that exception. First-admin creation takes
EXCLUSIVE mode and establishes the total invariant. A shared nonadmin Membership
write cannot enter an incomplete tenant. Later closure/
status writers take the same target User fence first and every affected exclusive
tenant key next, in stable order, retaining them through the status change and
completion. P03-10 owns and proves that production workflow. The database witness of
that order is the closure's [trigger exception](#the-users-trigger-exception): it
refuses the status change unless the User key and every participant tenant key are
held exclusively on the writing connection.

> **Erratum (2026-11-22, [ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) § 7
> and [ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md) Amendment 8).**
> "Through the status change and completion" means through the transaction that makes the
> User nonadmitting; the per-group erasure that follows runs as the application role and
> does not retain the keys. A tenant that does not allow ordinary work is an explicit,
> named exception to the final-administrator check, and its data is reported as an
> unserved group. The Finalize that makes the User Closed holds the User key alone
> through its first transaction, the redaction with its intent row, which moves no User
> and no request, and the User key with every participant tenant key through its second,
> the move to Closed with the completions, and no key between them, while the identity
> provider deletes the account (2026-11-23).
 They cannot make
the final administrator ineligible without a
separately accepted recovery/termination contract; closure and Archived status
are not implicit exceptions.

All these writer/guard transactions use READ COMMITTED and reject incompatible
isolation. Functions are VOLATILE. Await the advisory-lock statement, then issue
a separate fresh read; no STABLE function, pre-wait snapshot or cached state can
decide admission. Use a transaction-local two-second `lock_timeout` default and a
command/cancellation deadline within the existing ten-second native API budget.
Timeout/cancellation refuses without partial grants or allocation retry. Lost
commit responses remain uncertain; cleanup and central reconciliation retain
their independent bounded ownership after caller cancellation.

The closed `ContextualIdentityStorageControl` saves one complete Role or Membership
graph on that owner. During only that tracked save it suspends EF's automatic
savepoints, restoring the previous flag in `finally`; every save failure poisons
the whole unit. No partial repair or save retry is admitted. The Role's `AFTER INSERT` trigger records its ID and full
`xid8` in an owner-private temporary table with `ON COMMIT DROP`.
Only an actual insertion issues a receipt. Both initial-Role guards query
`fn_identity_role_created_in_xact`, executable by the app role. The capture
and verification functions use the migration owner and a fixed
`pg_catalog` search path. Both check the local temporary schema,
relation kind and owner. Neither commit nor rollback leaves a receipt.
A retained Role cannot regain initial authority after logical restore,
connection reuse or a transaction ID wrap. Ordinary module contexts and global binding saves retain automatic
savepoints. The exact adapter/caller census and real success,
constraint-failure and cancellation controls prove restoration, full rollback
and the unchanged sibling-context default. The common coordinator still owns
physical commit and central MUST durability.

#### Membership fence checks

The trigger observes `pg_catalog.pg_locks` using all of these predicates:

| Predicate | Required value |
|---|---|
| `pid` | `pg_catalog.pg_backend_pid()` |
| `database` | OID from `pg_catalog.pg_database` for `pg_catalog.current_database()` |
| `locktype`, `granted`, `mode` | `advisory`, true, `ExclusiveLock` |
| `objsubid` | 1: the single-bigint namespace, not the two-integer overload |
| `(classid::bigint << 32) \| objid::bigint` | Exact signed canonical User key derived from the actual target |

Missing, wrong-key, shared-only, foreign-backend/database or wrong-namespace
observations refuse. The trigger makes no acquisition call, including no
`pg_try_advisory_xact_lock`: a try-lock can acquire a missing key and is not an
ownership observation. Any tenant-fence mode observation uses the corresponding
actual canonical tenant key and strongest required mode.

This proves current backend heldness and mode only. `pg_locks` cannot distinguish
session-level from transaction-level advisory ownership, reconstruct historical
order, prove future lifetime or authenticate a CLR caller. Session-only ownership
can satisfy the SQL predicate; it is not an admitted writer substitute. Closed
production helper/caller censuses require transaction-level APIs, an actual
owning unit/connection/transaction/generation and a lock plan completed before
data-mutating statements. Session acquisition/unlock APIs and out-of-order
production calls fail those controls. Actual commit/rollback/savepoint and pool-
reuse controls qualify continuous lifetime. SQL cannot retroactively validate
arbitrary lock calls made through a compromised application SQL credential.

The view is not a frozen cluster snapshot. Qualification verifies own-backend
observations under contention and the wrong-key/backend/database/namespace cases;
it does not infer ownership from another process's row. Per-admission-row view
collection can affect lock-manager contention and is included in actual
trigger-path/query/pool measurements under the existing write-p95 budget.

Missing or insufficient fencing is a fixed internal **plan fault**, distinct
from an expected **target refusal** for unknown/Closing/Closed User. Adapters
translate both to the same fixed outward refusal without constraint/target
details; unknown and nonadmitting targets remain indistinguishable. Plan faults
emit the existing closed lock-refusal `fault` signal once per operation; target
refusals do not pretend lock acquisition failed. Fixed internal descriptors,
not provider exception text or identity labels, retain diagnostic distinction.

Step 4's closure competitors are explicit fixture accommodations in disposable
databases: preserve original guard/policy definitions, narrowly disable only
`tg_users_no_update` and add an owner-only fixture WITH CHECK arm for the fixed
transition. The fixture migration owner obeys the same User-then-affected-tenant
order; it supplies no isolation proof. Actual Membership mutations still run as
`learnstack_app`. Restore guard/policy in `finally` and verify exact restored
body/ACL/trigger/policy census plus owner UPDATE refusal. Dirty/clean controls
prove both the accommodation and restoration. The fixtures add no status writer or
grant; the one production writer is the platform session's closure under the
[trigger exception](#the-users-trigger-exception), and eligibility is otherwise
immutable in this foundation.

<a id="proposed-adoption-text-and-qualification"></a>

### Applied census and qualification

Use these counts for migration review. Earlier packet descriptions cover only
the functions or tables introduced in that change. Update each affected row
with the migration or owner change and its executable check. Keep the
canonical templates here and ship executable SQL in the owning migrations.
[GlobalIdentitySchemaTests](../../backend/tests/LearnStack.Tests.Integration/Database/GlobalIdentitySchemaTests.Controls.cs)
checks applied function bodies, signatures, privileges and trigger callers
against the compiled migrations for its covered functions.

| Reviewed | Population | Current count | Evidence |
|---|---|---|---|
| 2026-12-29 | Tables in `public` | 71 (65 data and 6 migration histories) | [SchemaTableClasses](../../backend/tests/LearnStack.Tests.Integration/Database/SchemaTableClasses.cs) checks exact membership across all six chains. |
| 2026-12-29 | `SECURITY DEFINER` functions in `public`, across all chains | 29 (28 owned by `learnstack_migration`, one by `learnstack_audit_export`) | [GlobalIdentitySchemaTests.Applied_census_has_the_exact_tables_and_confined_definers](../../backend/tests/LearnStack.Tests.Integration/Database/GlobalIdentitySchemaTests.cs) pins the names, ownership and privileges, including [subject export](#subject-export-projection-and-hold-ordering) and [closure eligibility](#closure-eligibility-for-delayed-work). |
| 2026-12-29 | Logical SQL tenant setters | 15 | [Security's placement table](11-security.md#the-out-of-band-setters) enumerates each path and transaction. |
| 2026-12-29 | Logical writers of `ITenantContextAccessor.Current` | 5 permitted, 4 implemented | [SetTenant_Callers_Are_The_Enumerated_Four](21-architecture-tests-catalogue.md#settenant_callers_are_the_enumerated_four) pins the current source files. [Phase 02c](../roadmap/phase-02c-hub-foundation.md) owns the remaining Hub writer. |

[ADR-0040 Amendment 25](../decisions/0040-ambient-unit-of-work.md) separates
installing an ambient context from announcing the tenant in SQL. The operator
executor does the former and reuses the ordinary transaction for the latter.
Count each logical path once even when several share a physical writer.

P03-1 Step 3 introduces the global Identity pair, its migration history and
the global audit methods. Step 4 adds contextual storage and its Membership
guards to that chain.

Steps 3/4 must qualify actual app-role positive/negative paths, owner DELETE/
TRUNCATE refusal, exact definer bodies/ownership/grants/projections/call sites,
ordinary/global seam refusals, matching/mismatched creation and duplicate evidence,
precommit guard refusal versus lost-COMMIT uncertainty, stale/foreign/reused owner
handles and pooled cleanup. Lock proof requires a held lock and a **real competing
commit**, followed by the waiting transaction's fresh read; mocks or two reads
without contention do not qualify. Include shared/exclusive blocking, forbidden
upgrade and final-admin/closure races. Step 5 qualifies ordinary existing-binding
lookup before/after latency, pool occupancy and cancellation/cleanup under load;
P03-3 separately qualifies the new-user HTTP/BFF transport. The
[catalogue](21-architecture-tests-catalogue.md#pending-identity-extensions-to-implemented-rules)
owns the implemented foundation obligations; the
[phase Status block](../roadmap/phase-03-identity-admin.md) owns current
qualification state. Documentation checks establish none of these runtime proofs.

Step 4 includes exact backend/database/bigint-key and mode observations, both
signed User/Tenant C#/SQL vectors, wrong/shared/foreign/missing ownership and
transaction-end/pool-reuse controls. A session-only fixture demonstrates the
observation limit; actual writer/caller controls reject session APIs. The actual
first-seed-admin command succeeds under its complete plan; second-admin subjects
remain fixture-local. Profile/removal controls prove no automatic User lock.
Representative trigger-path p95/query/pool measurements include repeated view
collection and contention. Complete-graph constraint preflight and forced central
MUST failure prove rollback without reclassifying unknown physical COMMITs.

## P03-3 storage and replay contract

**Derives from:** [ADR-0078](../decisions/0078-native-session-scope-and-self-entry.md)
and [ADR-0079](../decisions/0079-bounded-identity-administration.md).
**Accepted contract.** The existing global,
contextual and authorization/evidence contracts remain the baseline. The
[Phase 03 Status block](../roadmap/phase-03-identity-admin.md) owns delivery state.

### Creation admission and confined discovery

`identity_creation_capacity` is a nonpersonal, platform-scoped control relation,
not an eighth table class. One row references the installed stable AuthorityId;
that authority is shared by all tenants in this deployment. Fields are the exact
UTC minute/day window starts, their nonnegative attempt counts and a nonnegative
permanent User allocation count. The authority key never changes. Migration
initializes allocation from all retained Users, including seed and Closed rows;
it never deletes or resets existing bindings. An already exhausted authority
continues existing-binding reads and refuses new allocation.

The relation has ENABLE/FORCE RLS and one role-qualified isolation policy whose
USING and WITH CHECK admit only `learnstack_migration`. Runtime has no table
SELECT/INSERT/UPDATE/DELETE/TRUNCATE grant. The installer and the two enumerated
owner functions below are its only writers. No runtime reset/decrement or generic
control API exists. Ordinary User deletion remains forbidden, and closure keeps
the binding; capacity is consequently monotonic, not a reusable active-user quota.

The functions below extend the [applied census](#applied-census-and-qualification).
Existing projections and callers remain unchanged. The new functions use fixed
`search_path = pg_catalog`, qualified relations, no dynamic SQL, no PUBLIC EXECUTE
and the same NOBYPASSRLS migration owner. Callable grants name `learnstack_app`
only; trigger functions have no generic callable admission.

| New function | Exact authority and result |
|---|---|
| `fn_identity_creation_attempt_admission()` | On one short app-role global owner, lock the installed authority's control row; derive authority/key from the enrolled verified subject. Return only admitted/window-refused and bounded retry seconds. Debit at most one attempt for this invocation; reset a window only when database UTC has advanced. No supplied authority, UserId or reset input. |
| `fn_identity_user_capacity_guard()` | BEFORE User INSERT verifies the exact enrolled global creation/seed owner and immutable authority, locks the same control row and refuses allocation at 10,000. AFTER actual INSERT invokes the same function to increment under that retained lock; a conflict/no-insert or suppressed row consumes nothing. The increment shares the User/central MUST transaction and rolls back with it. No decrement, additional function or person projection. |
| `fn_identity_self_membership_scopes(after_membership_id uuid, page_limit integer)` | On an enrolled physically READ ONLY global-self owner, derive the Active actor from announced authority/key and retained-subject consistency. Return only that actor's Active/nondeleted Membership IDs and tenant/nullable-org keys, ordered by Membership ID, with page size 1–100. No supplied actor, profile, grant, audit or Tenancy join. |

Attempt admission follows a missing lookup and commits before the prepared
creation transaction starts. It has no business owner nested beneath it and
closes before subject-key preparation. A racing creation winner may then produce
Existing, without a second creation intent. Failed/cancelled/uncertain attempts
remain charged. Existing bindings bypass this debit. Fixed seed adoption bypasses
HTTP attempt debit, but its INSERT consumes permanent capacity. New-user budget
is ten attempts/UTC minute and 100/UTC day; database clock regression cannot
reopen an old window. The public status/hint mapping belongs to Security 11.

Discovery requires a narrowly named owner visibility arm in the existing single
Membership isolation policy. Its added owner arm admits only
`learnstack_migration` and Active/nondeleted Membership rows whose User matches
the announced authority/key and remains Active; the app tenant/org arm is intact.
The function also
repeats this exact predicate and returns no User fields. This USING arm is row
visibility, not a SELECT-only policy: unchanged WITH CHECK and mutation/fence
guards still reject unscoped writes, and no definer body writes Memberships.
There is no owner-wide tenant or Role directory. Exact body/policy/ACL/caller and
dirty-twin controls, including inactive/deleted Memberships, qualify this
extension before enabling the HTTP consumer.

`PreContextSelfDiscoveryScopeReader` is a [logical tenant setter](#applied-census-and-qualification). It
accepts only a single-use captured own-Membership scope witness from this function,
never a request UserId or submitted tenant. It announces that tenant/org on a
short physically READ ONLY owner from the ordinary business source. One
five-second deadline includes checkout, announcement, Tenancy application-contract
label/destination reads and body work. It returns no profile or permission data.
Global lookup/discovery, label and candidate owners close sequentially; no outer
connector waits for another lane. The four authorization-reader and two evidence
slots retain their query sets and independent source ledgers. Cancellation does
not release retained capacity until actual transaction/connection cleanup.

Cursor parsing remains actor-bound: the request's verified subject selects the
actor; an after-ID is only an ordering bound within that actor's rows. A foreign
Membership ID cannot select another actor or make foreign rows visible. No raw
cursor or relationship/witness value enters diagnostics. Cross-tenant names come
only from Tenancy's declared contract after the captured-scope announcement;
there is no cross-module SQL join or `IgnoreQueryFilters` exception.

### Tenancy administration owners and guards

Under [ADR-0079](../decisions/0079-bounded-identity-administration.md), human
Organization/default, locale and whole-theme requests keep their ordinary
announced owner. They acquire no User fence or tenant-wide read witness. Default
selection, archive and all four locale mutations use the canonical exclusive
Tenant fence; Organization creation/rename and branding use its shared mode.
Retained root locks follow that fence. Fresh Identity authorization and Tenancy
lifecycle facts are checked after waits, before mutation, on the same invocation.
Each handler has one aggregate write port: default/locale writes Tenant,
Organization acts write Organization, and branding writes TenantSetting.

`fn_tenancy_administration_guard()` and
`fn_tenancy_default_organization_guard()` are same-module `VOLATILE SECURITY
INVOKER` trigger functions with `search_path=pg_catalog` and no runtime EXECUTE
grant. They add no definer, role, table, column or tenant setter. The former checks
the current backend's exclusive canonical Tenant key for retained default and
Organization lifecycle changes, refusing terminal archive reversal, default
withdrawal and loss of the last Active Organization. Its local SQL key derivation
has actual C#/SQL vector controls and no Identity function/table dependency.
Heldness does not prove acquisition history or distinguish session-level locks;
the existing caller/transaction controls retain those obligations.

The deferred guard validates an established serving Tenant default against the
same Tenant's Active, nondeleted Organization. Initial provisioning retains its
untouched version-zero creation shape and temporary NULL/default sequence in
one transaction. Every retained NULL-default Tenant UPDATE, including an
unchanged-default no-op or version/stamp reset, requires the exclusive fence
before returning. The Tenant `AFTER INSERT` trigger uses the same
transaction-local receipt rules as Role creation, in a separate
Tenancy-owned temporary relation. The application and platform writers
can call `fn_tenancy_tenant_created_in_xact` to check the exact ID on
their own backend. They cannot issue a receipt or retain it for a later
transaction. Deployment preflight refuses an invalid established default
without repair. The migration owner temporarily disables the two tables' RLS
under transaction-held DDL locks to inspect retained rows, restores ENABLE/FORCE
before commit, and rolls the whole change back on refusal. Runtime queries never
observe an unprotected relation.

Organization list/detail read Tenant default metadata and rows in one SQL
snapshot. Both are ordinary ReadWrite sensitive-read owners whose MUST evidence
commits before disclosure; neither acquires a physical read-only exception or an
`app.scope` hatch. Scoped keyset cursors grant no authority or snapshot. The named
human storage boundary keeps provider payloads out of exceptions/logs/exported
spans while preserving cancellation and programming failures. Known slug
uniqueness gives a fixed `Slug` field refusal; unowned storage faults retain their
dependency-failure classification.

### Warm seed evidence and origin adoption

Installed roots are recognized by permanent IDs, tenant/scope/natural keys,
trusted creation stamps, declared immutable revision pins and current invariant
validity. Completion does not compare mutable values with showcase defaults.
Retained/deleted/revoked evidence is read through a closed seed projection, never
by disabling EF filters. Tombstones and terminal Memberships prevent recreation.
No new installation-receipt table is introduced.

| Fact | Admitted incomplete-v1 continuation |
|---|---|
| Tenant/locales | Exact original locale prefix with `k` committed additions and Tenant version `1 + k`; add only the next originally declared locale. Any removal/edit/extra version invalidates this continuation. |
| Initial Role | Create an absent, never-installed root with its entire finite v1 grant graph atomically at version 0. Never fill an individual missing grant on an existing Role. |
| Membership/profile | Initialize only the original version-0 Membership's original empty profile; the first profile initialization yields version 1. An edited empty profile is preserved, not initialized again. |
| Assignments | Initial graph is one witnessed Membership act. Existing missing assignments are never treated as never installed. |
| Other roots | Require exact never-installed absence and a recognized pristine predecessor; a retained/deleted conflicting identity is not absence. |

Before **each tenant-bound** seed root/child write, acquire its complete
User-before-Tenant plan, with an exclusive tenant fence, then the target root lock and expected
version. Re-read the authoritative installation/pristine-prefix evidence through
the owning module contracts on that owner. An earlier planner snapshot is not
authority to write. Competing human writers take at least the same tenant
family's shared fence, so their changes either precede this fresh decision or
wait for its commit. No cross-module write transaction or global connector joins
the tenant owner. Edited partial state refuses before the remaining act; a typed
race may receive one fresh verification, never blind repair. Real held-seed
locale-removal/profile-edit/grant-removal competitors prove this boundary.
Global User seed adoption retains its separate subject-key prepared owner and
commits/disposes outside every tenant-bound owner. It takes no tenant fence or
synthetic tenant context; this per-write recheck rule does not join those modes.

#### Every tenant-bound seed write

The fixed-v1 runners send **21 writer types**: five Tenancy, six Customization,
six Education and four Identity. Origin adoption below is the separate
twenty-second tenant-bound writer. The refused `SetDefaultTenantLocaleCommand`
adds no actual writer. The eight temporary-read consumers follow the
[separate authority contract](#fixed-seed-prerequisite-read-authority); they do
not replace this complete per-write obligation.

The twelve content writers are both built-in initializers, ContentType and
Taxonomy register/publish, and Course/Lesson create, translation append and
publish. Their module-local guards first bind the actual invocation and canonical
finite Seed policy to the independently captured exact fixed declaration,
acquire one exclusive Tenant plan and applicable module/root locks, then freshly
verify prerequisites through owning Application.Contracts
ports on that same owner. Customization takes Tenant before quota/concept keys;
Education takes Tenant before parent/target row locks. Tracked pre-wait objects
are not fresh evidence. A seed-shaped context or arbitrary request cannot replace
exact fixed-source admission. These checks use ordinary scope, with no seed hatch.

Each requires pristine Tenancy prerequisites and **no retained Identity Role
history**, through a closed ordinary-scope Identity contract. All Roles precede
Memberships in v1; Role storage is Tenant-wide, DELETE is denied and tombstones
remain. Any retained Role therefore proves the later Identity stage began, even
when a branch profile/grant/assignment is invisible to the content owner. Check
all retained Roles, not only active rows or declared IDs. Owning contracts also
check exact retained target/predecessor state, natural keys, expected versions
and immutable authored pins. The fixed source admits canonical advancement only,
not arbitrary authored values. Initial taxonomy/built-in versions follow their
real aggregate transitions, without an assumed version-zero rule.

Fixed branding creation requires the completed Customization prerequisite on
that same narrow owner and supplied exclusive plan; it cannot close an
unfinished content stage. Only that fixed act and the six Education acts consume
`ISeedCustomizationPrerequisiteReader`. Its separate owning reader avoids a
writer dependency cycle and revalidates invocation, source, transaction,
announcement and plan. Course/Lesson creation validates the proposed next root
against the existing pristine prefix, including preceding translations/children;
a canonical later ID cannot skip a missing predecessor. Publication remains a
separate pass and is not required before creating the next initialized root.

Cross-organization immutable prerequisites remain stable under the closed
admitted writer population and existing publication rules. This is neither an
all-branch content snapshot nor proof against arbitrary database mutation.
Phase 06 reopens the staging proof before mutable content administration. Ambiguous
or conflicting history refuses without repair; valid interrupted fixed installs
still require actual resume proof at each stage.

The built-in IntegrationEvent source remains distinct and receives no seed
witness. Participating writes acquire at least the canonical shared Tenant fence
before quota/concept locks. Origin adoption retains its separately fenced
topology/completion checks and plural audit, with no pristine-resume hatch.
Both populations enter the complete writer/competitor census and race proofs.

The fixed `AdoptSeedAdministrationOriginCommand` installs only the declared
`manage.demo-english.learnstack.local` / `manage.demo-yoga.learnstack.local`
mapping for its respective seeded Tenant, with NULL organization. Its
[separate completion authority](#fixed-seed-completion-read-authority) verifies
all required retained/local facts after the exclusive Tenant fence and actual
Tenant/mapping preparation, then acknowledges narrow restoration before mutation.

The existing nonpersonal `tenants.adopted_seed_origin_version` admits retained
0/1/2. A forward migration preserves old marker-1 history, permits only qualified
`0→2` / `1→2`, and rejects fresh `0→1`, decrements, unknown versions and arbitrary
jumps. The exact mapping and existing two MUST audit intents remain atomic with
the Tenant transition. Marker 0 permits absent INSERT or locked exact-existing
mapping; marker 1 requires that exact live mapping already exist. Neither repairs
missing/disabled/foreign/conflicting mapping. The existing projection is named
as unchanged audit evidence without a fictitious UPDATE. No column/table is added.

| Fixed runner observation before mutation dispatch | Action |
|---|---|
| 0 | Dispatch the qualified command; require post-marker 2 and exact live mapping. |
| 1 | Require exact existing live mapping, then dispatch full requalification; require post-marker 2. |
| 2 | Verify exact live mapping and stop **before** command dispatch/MUST declaration/completion witness/temporary scope. |
| Other/missing/unknown | Fixed refusal and CLI exit 1. |

The command refuses marker 2; sending it directly is an ordinary audited refusal,
not the write-free-repeat interface. Runner repeat proves zero command dispatch,
MUST declarations, completion mint/verification, temporary scope-only SQL and
business/audit writes. Narrow ordinary query announcements remain allowed.
`SeedVerification.Tenant` accepts retained 0/1/2 before the ordinary
`SeedRunner` content-complete check, so `make seed` can preserve an already
adopted installation and reach the same write-free runner shortcut.
The successful content/Identity process emits a bounded version-2 selection
result: newly created Tenant IDs and observed marker-2 Tenant IDs, each from the
fixed two-Tenant population. The seed/demo wrapper passes their distinct union
to the fixed origin runner. This ephemeral result selects work; it grants no
completion authority. The runner freshly validates the actual marker/mapping.
Thus a warm marker-2 repeat with a missing or disabled management mapping refuses
instead of skipping verification. Retained marker 0/1 installations remain
unselected unless the operator explicitly invokes the upgrade.

The mapping remains a projection outside ADR-0042's aggregate count; Tenant is
the only aggregate root changed. Fresh seed invokes the same qualified act after
foundation completion; existing installations use explicit fixed
`make seed-admin-origins`, not silent ordinary warm topology repair. Each Tenant
commits independently. Marker 2 records **historical qualified adoption**; its
repeat does not recheck current admin/grants/publication/profile/global/provider
state or guarantee a usable login account. Repeat relies on retained facts and
invariants preserved by admitted writers, not forged old metadata or arbitrary
SQL. A later writer breaking that premise reopens the repeat contract.

The current unknown-COMMIT invocation retains central indeterminate audit and
exits 1 after existing cleanup; it does not automatically resend or open another
owner while cleanup is uncertain. Recovery belongs to a **later explicitly
invoked** fixed runner/CLI. Its existing `GetTenantSeedStateQuery` and
`GetHostMappingSeedStateQuery` run in fresh, separate ordinary ReadOnly scoped
frames under the existing ten-second per-act deadline. Fresh 2 plus exact mapping
converges to exit 0 without a mutation/intent/witness. Fresh 0/1 does not prove
rollback; only that new explicit invocation may run the full qualified command.
Unknown/invalid/missing observations or storage failure exit 1 with fixed
diagnostics, never a rollback claim. No extra recovery mode, parallel connector
or automatic mutation retry is introduced. Real controls cover unknown COMMIT,
full/warm marker-2 entrypoints, missing/completed old marker 1, exact-existing
mapping, plural-MUST rollback, both held-Tenant orders and no-dispatch repeat.

### Protected durable idempotency

The first protected keyed routes trigger `PostgresIdempotencyStore`; the existing
table/RLS and app SELECT/INSERT/UPDATE grants remain. Add paired nullable internal
`replay_target_kind` / `replay_target_id` columns. A protected completed success
requires one of the eight closed kinds in the canonical constraint above and its
actual original target UUID; generic outcomes may leave both NULL.
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md) adds
Invitation/TenantSetting;
[ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md) adds
CustomFieldDefinition/MembershipFieldConsent. They have no cross-module FK.
The protected filter captures a typed actual-result target, never arbitrary body
metadata. Reclamation clears both columns with the old outcome. The API standard
owns fingerprints, wire receipts, preconditions and replay disclosure.

| Lock family | Physical owner / order / lifetime |
|---|---|
| `IdempotencyTenantCapacity` | A transaction-level exclusive canonical bigint advisory key in the separate `learnstack.idempotency.capacity.v1` domain, with length-prefixed TenantId RFC bytes. Its own short READ COMMITTED claim transaction checks an existing requested key first, then serializes new INSERT/expired-row rekey. It commits and disposes before any business dispatch. |
| Business User/Tenant/Role/Membership | Existing canonical complete plan, on the later business owner. It never takes or waits while holding an idempotency capacity fence. |
| Outcome completion/release | A later short store owner, only after actual business-owner disposal. It locks the exact in-flight claim by tenant, key and token before comparing expiry with PostgreSQL `clock_timestamp()`, including after a wait that left the row unchanged. It acquires no business locks. |

The capacity key uses SHA-256 over unsigned-32-bit-big-endian length-prefixed
domain and Tenant UUID bytes; its first eight bytes use the same signed-bigint
conversion as the Identity key. Distinct domains can collide only into extra
serialization. Use transaction-local two-second lock timeout within the operation
deadline; cancellation/timeout never proves cleanup or business rollback. No
session advisory API or ambient UoW retargeting is admitted.

At most 1,000 physical retained slots per tenant include live claims, completed
receipts and unreplayable outcomes. Recycle only a database-expired row through
UPDATE/rekey/reset; old claim/token completion cannot affect the replacement.
No live eviction, app DELETE, global-count promise or MVCC/disk bound follows.
An authorized person can intentionally exhaust this shared 24-hour budget and
deny new operations; this is an accepted initial limit, without per-actor
fairness or emergency-slot reservation. Existing-key service is checked before
capacity rejection. Phase 11 owns purge/production sizing; a changed cap or
fairness policy requires review rather than a silent reset.

## Backups

- Daily logical backups (`pg_dump`) for dev-grade restore.
- Continuous WAL archiving in production for PITR.
- Restore drills run at least quarterly — a drill counts only if a backup is restored to a fresh instance and integration tests pass.

## Forbidden

- Raw SQL with interpolated user input.
- Cross-module joins inside SQL.
- Cross-tenant queries outside platform-admin scope.
- `IgnoreQueryFilters()` in non-platform code.
- Lazy loading.
- More than one **connection**, or more than one **transaction**, within one
  logical transaction. Several module `DbContext`s enlisted on the *one*
  connection `IUnitOfWork` owns are fine and are the house pattern
  ([ADR-0040](../decisions/0040-ambient-unit-of-work.md)) — the failure this
  rule exists to prevent is two independent contexts each opening their own
  transaction, leaving a window in which one has committed and the other has
  not. This line previously read "Multiple `DbContext` instances within one
  logical transaction", which also forbade the safe shape.
- Reading a tenant-owned table from a transaction that has not issued its own
  `SET LOCAL` — the ambient one, or one of the closed set of out-of-band setters
  in [ADR-0040](../decisions/0040-ambient-unit-of-work.md). `SET LOCAL` is
  connection- and transaction-local, so such a read returns **zero rows** under
  the corrected policy — silently, because a policy that filters everything looks
  exactly like a table with no matching data.
- Tenant tables without RLS in production migrations (CI rejects).

## Invitation SMTP provider storage

**Derives from:** [ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md).
This is the Accepted P03-4 storage contract; acceptance does not install its
tables, grants, functions or source. The [Phase 03 Status
block](../roadmap/phase-03-identity-admin.md) owns implementation and qualification.

### Provider records and ordinary staging

Common `LearnStack.Infrastructure` owns two SQL-only provider control tables.
They are neither Identity aggregates nor Invitation children and have no module
`DbContext` mapping. Invitation remains the business authority; provider records
cannot grant membership, revoke an offer or establish current delegation.

| Table | Immutable binding / stored facts | Constraints |
|---|---|---|
| `invitation_email_envelopes` | Envelope UUID; tenant and nullable organization; Invitation UUID; delivery-generation UUID; JobId; encryption-format version, key version, nonce, ciphertext, tag; database creation time | One envelope per job and per offer/generation; nonempty IDs; exact tenant/job FK; immutable scope and encrypted bytes; finite time; no Invitation/User/Membership FK or person-field projection |
| `invitation_email_attempt_receipts` | Tenant and nullable organization; EnvelopeId, JobId, AttemptId, stable OperationId, plan fingerprint, immutable claim UUID and original admission fence; provider state; selected completed-report facts and evidence | Unique envelope/AttemptId; exact tenant/job/attempt FK; plan/operation agreement; no overwrite of a selected terminal observation; finite times; no runtime DELETE |

Both tables carry tenant/organization metadata and ENABLE/FORCE RLS through the
[canonical policy template](#tenant-owned-and-organization-scoped-tables). Explicit role-qualified owner
arms support only the functions below. The ordinary app INSERT path checks its
announced exact tenant/organization and the stored job's immutable producer,
definition and scope. No provider control row supplies tenant authority.

`IInvitationEmailStager` has only the enumerated Identity invitation writers as
production callers. On their existing enrolled writable owner, it submits the
typed Identity job through `IBackgroundJobScheduler`, encrypts the immutable
message bound to that JobId and INSERTs the envelope. Business state, envelope, job
and required business audit commit together. A refusal after produced work
retains the existing poisoned-owner/produced-work rules. The stager opens no
second connection, performs no SMTP and uses no provider-store owner function.
The job payload/plan carries only identifiers; it contains no address, subject,
body, token, continuation, ciphertext or encryption key.

| Actor | Direct provider-table privileges | Function privilege |
|---|---|---|
| `learnstack_migration` | Owns both tables; NOBYPASSRLS and FORCE RLS remain | Owns the two exact functions |
| `learnstack_app`, ordinary stager | INSERT of the envelope's declared immutable columns under its announced business owner; no receipt INSERT and no direct SELECT/UPDATE/DELETE | EXECUTE only on the two enumerated functions; application call-site controls confine this to the provider connector |
| `learnstack_platform`, `learnstack_outbox_admin`, PUBLIC | None | None |

Foreign keys do not cross into Identity business tables. Cross-table guards bind
the envelope to the exact Identity definition/parameters and, once prepared, its
canonical identifier plan. Provider functions may read only the matching job and
attempt metadata needed for that binding. Their owner-read policy arms add no
module-table visibility or general background-job reader.

This is an exact control-metadata class, not the ordinary module-child class.
The envelope's invoker INSERT guard locks its exact job with `FOR KEY SHARE` and
compares nullable organization plus the closed definition/parameter tuple; every
UPDATE and DELETE refuses. The receipt's invoker mutation guard freezes its
scope/envelope/job/attempt/claim binding. The runtime can INSERT a receipt only
through the owning functions after checking the actual locked job and attempt.
Applied-schema checks retain
the exact foreign keys, bodies, trigger coverage and grants. Independent
`learnstack_app` controls isolate WITH CHECK and scope immutability, including
test-only grants and dirty twins; absent runtime UPDATE privilege is not proof of
an effective guard. Neither table silently disappears from isolation coverage.

### Encryption and custody

- Encrypt at most 32 KiB of UTF-8 plaintext using AES-256-GCM, a fresh random
  12-byte nonce and a 16-byte tag. Ciphertext has the same byte bound; checked
  lengths, a supported format and valid key-version syntax are storage guards.
- The authenticated additional data is a versioned, unambiguous binary encoding
  of the format/key version, envelope, tenant, nullable-organization marker/value,
  Invitation, delivery-generation and JobId. UUIDs use RFC byte order and variable
  components are length-prefixed. All these bindings and the encrypted bytes are
  immutable; swapping a scope, generation or key version fails authentication.
- Composition resolves a named key ring of one to four distinct 256-bit keys
  through `ISecretProvider` at startup, with one active encryption version.
  Unknown versions, missing keys, invalid key sizes and authentication failure
  refuse with fixed diagnostics. Key versions are not silently reused or removed
  while retained envelopes require them. No per-request secret fetch, generated
  fallback key, plaintext database copy or key material in audit/jobs is admitted.
- Provider plaintext exists only in the bounded staging/SMTP invocation. SMTP
  protocol tracing and body/recipient/token logging are disabled. Phase 11 owns
  production retention/purge; expiry does not delete unresolved provider evidence
  or release a job reservation.

### Database diagnostic privacy qualification

Before the invitation writer's first person-field INSERT and before provider
admission, qualify the actual server settings: `log_error_verbosity=terse`,
`log_min_error_statement=panic`, `log_statement=none`,
`log_min_duration_statement=-1`, `log_min_duration_sample=-1`,
`log_transaction_sample_rate=0`, `log_parameter_max_length=0` and
`log_parameter_max_length_on_error=0`. Bind-parameter logging controls alone do
not suppress CHECK failing-row or UNIQUE-key DETAIL. PostgreSQL's
[logging documentation](https://www.postgresql.org/docs/current/runtime-config-logging.html)
defines the TERSE and sampling behavior. A real-server qualification uses
synthetic email/verifier canaries for CHECK, UNIQUE and bind failures, plus a
positive control with default verbosity that demonstrates the leak. Do not print
or inspect real provider/business logs as a qualification shortcut.

### Two confined provider functions

ADR-0093 adds the [invitation-entry function](#exact-preliminary-function-and-operation-bound-scope)
and the two provider functions below to the
[applied census](#applied-census-and-qualification). They execute as `learnstack_migration` under FORCE RLS with fixed
`search_path = pg_catalog`, schema-qualified relations, no dynamic SQL and PUBLIC
execution revoked in the creating transaction. Owner-policy/body/grant/caller
controls enumerate their actual reachable reads and writes. Table ownership
carries column privileges; this is function confinement, not a claim that owner
column grants prevent wider reads.

`JobExecutor.InvokeExternalAsync` alone mints the immutable, nonserialized
external provider receipt after validating its stored envelope/plan and exact
original or recovery authority. It binds the definition/adapter, tenant/org,
JobId, AttemptId, OperationId, plan fingerprint, fence, deadline and invocation
purpose. The dedicated connector consumes that receipt; a caller-supplied GUID
tuple, ambient tenant or public external-context record cannot replace it.

| Function | Permitted effect / projection |
|---|---|
| `fn_invitation_smtp_claim_or_read` | Checks the exact receipt against actual job/normal-attempt/ExecuteIntent and envelope metadata. Execute may atomically create/claim one provider attempt as `sending` under live original authority and return that claim's encrypted immutable envelope. Reconcile returns only the exact stored finite receipt; fresh eligible recovery may instead fence an unclaimed attempt as `cancelled_before_send`. Reconcile never claims `sending` or starts SMTP. |
| `fn_invitation_smtp_complete_attempt` | Against an already issued exact claim, records one immutable completed observation, report state/policy and positive quiescence evidence. Exact repetition verifies the same receipt; conflict refuses. Late actual observations remain recordable after original lease/deadline loss. The function cannot mint a new claim, change a job/attempt/reservation, finalize business state or give a stopped runtime owner checkpoint authority. |

Both functions reject wrong definition, plan, operation, scope, attempt, fence,
purpose and substituted envelope before returning ciphertext or mutating a row.
They read no User, Invitation, Membership, tenant content or module repository and
return no general list, person field, provider text, plaintext message or token.
They perform no context announcement or `set_config`; SMTP adds neither a logical
tenant setter nor a physical context writer.

The provider-attempt state machine is closed: a fresh unclaimed attempt may
become `sending` or `cancelled_before_send`; a claimed attempt may acquire one
terminal receipt. Once `sending` is claimed, missing terminal evidence is
unresolved. Recovery's winning pre-send cancellation CAS prevents the paused old
Execute from claiming or sending. This is a real cancelled provider operation
with positive `provider_fenced` evidence, not framework `NeverStarted` after
ExecuteIntent. A later admitted retry uses the same envelope/OperationId and a
new AttemptId; every prior attempt's selected facts remain readable unchanged.

### Dedicated provider source and uncertain commits

`InvitationSmtpProviderDataSource` uses the existing guarded `learnstack_app`
credential through its own provider-only source. It accepts no raw connection
string from a module and exposes only the two fixed function operations. It
opens no ordinary `IUnitOfWork`, uses no tenant setter and leaves the external
ordinary-application denial marker intact.

| Bound | Provider-source contract |
|---|---|
| Local capacity | Four retained owners and at most four physical checkouts per API process, including open, SQL, cancellation and actual cleanup; no unbounded admission queue |
| SQL operation | One shared five-second I/O deadline across open, function call/COMMIT and any sequential verification; positive finite driver/server statement, lock and cancellation bounds; no command override to infinite |
| Session surface | Reset-safe READ COMMITTED transactions, no tenant/identity GUC announcement, session state or arbitrary SQL; same physical role/reachable-bypass guard as the app credential |
| Response loss | At most one bounded, sequential locked reconciliation on the same retained owner after actual prior cleanup; a missing acknowledgement, unlocked absence, timeout or failed probe never proves rollback |
| Source lifetime | Independent shutdown closes fresh admission and joins actual owners before source disposal; elapsed caller waiting cannot free slots, dispose in-use resources or authorize replacement |

These four provider connectors extend the physical-source ledger; they are not
hidden in the existing application/job floor or privileged dispatcher pool.
Failed or unconfirmed cleanup retains its concrete owner/connector and makes the
provider lane unhealthy. Later eligible runtime Reconcile can read durable facts;
it does not inherit authority to Execute from a failed storage probe.

A durable final-250 receipt means SMTP submission was accepted, not inbox
delivery. Only definite no-effect temporary failure with actual task/socket
completion grants a repeatable failure. Durable permanent rejection is permanent;
runtime cancellation retains its actual closed cancellation meaning. Lost final
reply, process death after the send claim but before a durable receipt, missing
evidence and an unresolved SMTP task remain Unknown. Existing job quarantine and
occupancy retention apply; no expiry, host exit, reissue or message identifier
releases that reservation. The fresh runtime checkpoint/finalizer alone applies
the [known-outcome policy](../decisions/0061-known-external-job-failure-policy.md).

Known workflow failure without a provider receipt is a separate business
transition: only the actual runtime-selected failed finalization of a prepared
plan for known NoStart exhaustion/permanent failure may mark the matching
generation `Failed` with a null provider receipt. It neither fabricates a receipt
nor asserts SMTP rejection or acceptance. Submission status is a write-once
terminal marker, including this receiptless failure; Unknown cannot invoke that
transition or release occupancy. Reissue creates a new generation instead of
rewriting the selected terminal status.

## Invitation entry and consumption

**Derives from:**
[ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md). Implemented
P03-4 contract; the [phase Status](../roadmap/phase-03-identity-admin.md) owns
qualification and follow-ups. The [applied census](#applied-census-and-qualification)
includes this extension to the global and contextual contracts, the
[consent](#custom-field-and-consent-storage), [provider event](#provider-event-intake-storage),
[federation](#federation-host-alias-read), [operator](#operator-subject-resolution)
and [retained data-request](#retained-own-data-request-scope) paths.

### Invitation root and constrained transitions

`invitations` is Identity-owned tenant/organization-scoped storage. Use canonical
ENABLE/FORCE RLS, one role-qualified isolation policy with explicit WITH CHECK,
restrictive UPDATE/DELETE organization guards, EF filter and immutable-scope
triggers. No ordinary tenant read hatch is implied. The separate exact owner
visibility arm supports only the entry function below.

| Facts | Bound storage contract |
|---|---|
| Identity/scope | UUIDv7 InvitationId; full `(tenant_id,id)` reference key; tenant/nullable organization immutable; no cross-module Tenant/Organization FK or join |
| Recipient/source | Sensitive normalized ASCII email; immutable inviter UserId, RoleId and pinned Role version; same-module User FK and tenant-composite Role FK, supporting indexes; compatible capability scope checked independently of nullable FK behavior |
| Current generation | Positive monotonic ordinal and fresh UUID generation ID; sensitive 32-byte active verifier, database creation/expiry, frozen server-derived entry origin and current BackgroundJobId by value; no raw token/message column or job-table FK |
| Terminal result | Accepted actor/User FK, tenant-composite MembershipId FK, `created` or `already_member` disposition, accepted timestamp and consumed-verifier hash; all together only for Accepted |
| Audit/concurrency | All six canonical audit columns and row_version; explicit personal-data declarations and sensitive snapshot markers; every actual mutation advances root version |

States are Pending, Accepted or Revoked; Expired is effective Pending state at
database UTC. Terminal states cannot reopen. Revocation is status, not soft
removal: Invitation deletion columns remain NULL because no deletion owner is
selected. Thus authorized scoped list/detail can expose terminal state without
IgnoreQueryFilters or a hidden history directory. Runtime has SELECT/INSERT/UPDATE
only, no root DELETE/TRUNCATE or arbitrary User update. A later erasure owner
requires its separately accepted grants/transition before changing this boundary.

A partial unique index enforces Pending `(tenant_id,organization_id,recipient_email)`
with NULLS NOT DISTINCT, regardless of current clock time. Revoke/Accepted releases
that slot; expiry alone does not. Root CHECK/guard pairs enforce finite state,
positive generation, 32-byte verifier shape, finite expiry after creation and
all-or-none terminal facts. Pending has active verifier and no consumed/result
facts; Accepted clears active verifier and retains exactly its consumed verifier
and result; Revoked clears both verifiers and has no accepted result.

Create stages generation 1, policy-frozen expiry, queued payload/job and audit on
one owner. Reissue increments generation, replaces verifier/expiry/origin/job and
invalidates the former token atomically; its Role/email pin does not change.
Expiry is checked using fresh database `clock_timestamp()` after lock waits at
the conditional Pending-to-Accepted statement. Admission then committing after
that instant is not retroactively expired. No transaction-start timestamp or
background expiry task substitutes for this check.

Use sorted exclusive invitee/inviter User keys before the strongest actual Tenant
mode, then offered Role, Invitation and current Membership row. Shared handles
ordinary effects; actual protected Tenant Admin eligibility/assignment selects
Exclusive, with no shared upgrade. Create/revoke/reissue acquire their shared
Tenant fence and applicable root locks, not an unconditional exclusive override.
Prepare the complete intended graph/mode and refresh it after waiting; changed
classification returns conflict and requires a fresh act. Existing membership
admission/last-admin/Role-scope/deferred constraint guards still run and MUST
failure rolls the whole business transaction back.

### Exact preliminary function and operation-bound scope

`fn_identity_invitation_entry(invitation_id uuid, verifier_digest bytea,
host_tenant uuid, authority_id uuid, subject_key bytea)` is migration-owned,
SECURITY DEFINER, VOLATILE, fixed `search_path=pg_catalog`, static schema-qualified
SQL, PUBLIC execution revoked and app execution granted only for its closed
caller. Digest inputs are exactly 32 bytes. The API computes its domain-separated
verifier from the raw code before SQL; SQL equality is not claimed constant-time.
The actual bound subject is already normalized against exact issuer/sub and the
installed authority; body/header authority/User/tenant input is refused.

The body reads only the exact Invitation matching ID/digest/host tenant, the
verified subject-bound User and that Invitation's immutable stored inviter User.
It returns offer ID/version/generation, exact tenant/org, bound actor admission,
stored inviter global admission, state and immutable result identifiers. No raw
email/provider subject/grants/profile or arbitrary User result is projected. The
stored-inviter global Boolean never replaces the separate same-scope delegation
reader. Existing migration-owner `users_isolation` visibility remains; the new
Invitation arm and fixed function body are explicitly counted/qualified together.

Initial physically ReadOnly lookup uses the ordinary guarded app source, closes
before the next owner and returns one immutable captured witness. The later
`InvitationEntryScope` consumes it once: it binds request/invocation, credential,
verified subject/actor, native source, actual host, offer/version/generation and
transaction mode. ReadOnly inspection/result and ordinary ReadWrite acceptance
reuse the existing physical UoW writer. They cannot join/retarget a global owner,
reuse another purpose/mode or widen `app.scope`. The
[setter census](#applied-census-and-qualification) includes this operation-bound path.

Within acceptance, the exact function can repeat its bound eligibility observation
after both User fences. Writable calls independently require the exact announced
scope, Tenant fence and both exclusive User keys; the initial ReadOnly lookup
does not require them. This covers already_member with no Membership INSERT.
All pending authorization/lifecycle/Role checks then use fresh post-wait facts on
that owner. The exact User/offer projection does not authorize general queries.
Known Tenant/Organization host ceiling and HostAndInvitationOffer consumer census
are defined in [Security](11-security.md#verified-invitation-admission).

Accepted result reads precede Pending version/expiry/email/inviter conditions.
They require exact consumed digest, same Active actor and original current Active
Membership. Suspended/Revoked/deleted original Member or another actor yields
masked no-disclosure, never a successor result. Predispatch result reads are Off;
a Pending command losing a race cannot drop declared MUST intents or claim a
second success. Unknown COMMIT requires fresh authoritative observation.

### Policy, replay and provider status reads

The lifetime policy is one Tenancy TenantSetting root with exact immutable key
`identity.invitation.ttl_days`, NULL organization, integer 1–30 and default 14
when absent. Presence plus root version distinguish a first conditional create
from an existing version-zero setting. The existing natural key and checked
version prevent a racing upsert. The wire preconditions are the exact
[API policy contract](04-api-design.md#verified-invitation-transport).
Only future generations consume changed values.

Add protected original-target kinds Invitation and TenantSetting only for this
policy. Retain existing actor/scope fingerprint, 1,000 tenant slots, capacity
fence/claim-before-business order and 24-hour replay rules. Current exact-target
receipt reads are separately MUST; no code/link/message/ciphertext enters stored
response bytes. Keyed reissue creates one generation/job through its actual
version/produced-work guards even across the commit-to-receipt uncertainty window.

`IInvitationEmailStatusReader` is a bounded common Infrastructure port on the
current announced owner, called only by authorized current Invitation reads with
that root's actual CurrentDeliveryJobId. It reads only that exact same-scope job's
closed phase/outcome/finalization/quarantine metadata, not its payload/plan,
provider tables, recipient or another job directory. It returns finite status or
unavailable, never provider messages. A successful missing-job read may return
Unavailable; an actual SQL failure or private five-second timeout marks the
shared owner rollback-only and fails the complete sensitive read with 503.
Caller cancellation retains its meaning. A page shares one five-second status
budget, clipped by its request deadline, rather than one budget per row. It reads
its at most 100 loaded rows' own CurrentDeliveryJobId values in one statement
(`ReadManyAsync`), with the single read's predicate and classifier, instead of one
statement per row; a job the owner cannot see is Unavailable in either form
([ADR-0093](../decisions/0093-verified-invitation-acceptance-and-handoff.md)).
This supplies visible uncertainty before a
module finalizer can run. It uses no second owner or external denied-scope access.

### Qualification obligations

Before activation: real app-role tenant/two-org isolation and foreign-ID/FK/mirror
controls; applied policies/functions/privileges and caller/owner/witness/mode
census; raw/digest/response leakage and positive redaction; root-state/pending
uniqueness; actual lock-mode classification/after-wait changes; Active no-elevation
and Invitation-disposition versus subject-only Membership audit; Suspended refusal,
Revoked successor and MUST rollback; both commit orders for revoke/accept/expiry/
reissue/global closure; stale receipt/result identities and unknown COMMIT; pooled
reuse/cancellation/cleanup. SMTP custody additionally obeys the preceding separate
provider-store contract. Acceptance alone qualifies none of these behaviors.


## Custom-field and consent storage

**Derives from:** [ADR-0095](../decisions/0095-revision-pinned-membership-custom-fields.md).
**Accepted contract; implementation and qualification remain in the
[Phase 03 Status block](../roadmap/phase-03-identity-admin.md).** This is the
canonical storage, scope-function and fence annex; acceptance is no applied-schema
or runtime-proof claim. Existing content-type/taxonomy readers retain their
Active-at-read contract.

### Definition and value persistence

`tenant_custom_field_defs` is Customization-owned, tenant-wide storage for
Membership-only definition revisions. It uses typed UUID IDs, tenant/target/key/
positive-version uniqueness, permanent concept/revision reservations, canonical
audit/concurrency columns, marker/filter and ENABLE/FORCE RLS. A partial unique
index permits at most one Active revision per tenant/target/concept. Draft,
Active and Deprecated are the closed states; retirement is Active→Deprecated.
Published schema, localized metadata, classification, purpose, notice,
requiredness and order are immutable; a successor is a new revision. Discard
releases only the live-Draft slot. No hard deletion or reservation reuse follows.

Admission and publication enforce the [finite envelope/profile and constructive
witness](../decisions/0095-revision-pinned-membership-custom-fields.md#a-form-profile-within-the-existing-validator)
and the [retained/input/serialization budgets](../decisions/0095-revision-pinned-membership-custom-fields.md#per-operation-budgets-and-retained-growth).
They use the existing validator for both schemas and `value` envelopes. The
exclusive Tenant fence serializes counts, reservations and Active publication;
unknown/nonempty-witness/maximum-serialization proofs refuse closed. The schema
2 KiB sublimit and complete-input 4 KiB limit are independent aggregate checks,
not capacity reservations. No schema annotation grants storage or a renderer.

`membership_profiles.custom_fields` retains typed concept/definition ID/version,
JSON value and original consent-evidence ID per slot. The JSONB column is required,
defaults to an empty array and checks array shape and the twenty-slot ceiling.
The 32 KiB collection budget measures the normalized logical representation,
not PostgreSQL's expanded JSONB text. Exact uncached revision
and current-consent reads use owning Application.Contracts on the same ambient
owner, never cross-module FK, navigation or SQL joins. Static Sensitive mapped
classification plus whole-property `[PiiSensitive]` supplements per-revision
classification. Snapshot capture uses `SensitiveTokenCatalog.RedactedValue` for
the marked property and diffs. Historical pins do not change meaning, inherit
successor consent or satisfy another required Active revision. No User storage
or automatic Membership-successor copy is introduced.

### Append-only consent root and privileges

Tenancy owns `membership_field_consents` and the typed auditable root
`MembershipFieldConsentId`. Its exact state key is tenant/nullable organization,
Membership ID, subject User ID, definition ID/version and immutable purpose/
notice revision. A positive monotonic sequence, unique within that tuple with
NULLS NOT DISTINCT organization semantics, orders Granted/Withdrawn evidence.
Locale is evidence, not another state partition. Timestamps or UUID ordering
never decide the latest state. Subject/actor references are Identity personal
data; Membership/definition/purpose/notice linkage is Sensitive; state, sequence
and timestamps are Audit. Remaining technical mapped properties receive explicit
census declarations.

Grant derives actor, tenant and organization from the exact owning Identity
Membership contract; NULL org is lawful only for its NULL-org Membership.
Withdrawal derives the immutable tuple from retained consent, including after
Membership loss, and cannot replace a missing Membership with NULL org. IDs into
Identity/Customization are values with no cross-module FK/navigation/join. Each
new record is its own MUST audit subject on the same Tenancy transaction; no
consent command mutates Membership or the Tenant aggregate.

Evidence records the exact authored notice locale, definition/notice pin and
domain-separated SHA-256 of that immutable locale's UTF-8 notice. The digest is
lowercase hexadecimal SHA-256 of UTF-8
`learnstack.membership-field-consent.notice.v1`, one NUL byte, then the exact
UTF-8 authored notice. The server computes it; the submitted expected hash only
acknowledges that notice and never supplies authority. Purpose is an
explicit 1–64-character lowercase ASCII slug namespaced by tenant/target/concept.
It stores no provider token, email, profile value or copied freeform notice.
Retained historical notice display remains available after locale disablement.

Use the canonical tenant/org marker, EF filter and single ENABLE/FORCE RLS
isolation policy with explicit exact-scope WITH CHECK. Only its narrowly
role-qualified migration-owner USING arm below supports subject discovery; it
adds no owner INSERT arm or general tenant read hatch. App INSERT is admitted
only in the exact announced tenant/org. Immutable-record UPDATE/DELETE guards
also bind the table owner; no domain update/delete method, soft-delete writer or
TRUNCATE grant is admitted. Append-only sequence/predecessor validation and the
sixty-second durable grant cooldown run under the exclusive fence. Same-state
requests append nothing; withdrawal has no grant cooldown or required-value gate.

| Accepted P03-5 relation | `learnstack_app` | `learnstack_platform` / `learnstack_outbox_admin` |
|---|---|---|
| `tenant_custom_field_defs` | RLS SELECT/INSERT/UPDATE; no DELETE/TRUNCATE | No new grants |
| `membership_field_consents` | RLS SELECT/INSERT; no UPDATE/DELETE/TRUNCATE | No new grants |

The ordinary consent policy does not authenticate JWTs. The verified-subject,
operation and exact-target restrictions are independent application/source
controls, with real app-role isolation and hostile-call proofs. P03-10 owns
separately authorized fulfillment; Phase 11 owns operational retention/backup
purge. This packet introduces no blanket erasure bypass or lifetime row cap.

### Confined consent-subject function and owner

The one new migration-owned SECURITY DEFINER contract is:

`fn_tenancy_own_field_consent_scope(p_actor uuid, p_host_tenant uuid,
p_host_organization uuid, p_mode text, p_membership_id uuid,
p_after_membership uuid, p_limit integer)` → rows of
`(membership_id uuid, tenant_id uuid, organization_id uuid)`.

Only normalized verified binding state supplies `p_actor`; independently
classified actual host supplies its tenant/org ceiling. Submitted actor/scope,
provider claims alone and a caller-selected origin are not evidence. Modes are
exactly `list` and `select`, limit 1–20. List requires NULL membership selection
and uses an optional actor-bound after-Membership cursor. Select requires the
exact Membership ID and no cursor, freshly proving a retained owned tuple.
Both return at most twenty distinct owned scope keys, ordered by Membership ID,
within that host's tenant. A non-NULL host organization requires exact consent
organization, excluding NULL-org and other branches. An orgless Tenant host may
select only the subject's retained scopes in that tenant.

Its static, schema-qualified body reads **only
`public.membership_field_consents`** and repeats actor/host/mode predicates.
No Identity/Membership/User/Customization/host table, value, grant, profile or
provider data is read/projected. Fixed `search_path = pg_catalog`, VOLATILE,
NOBYPASSRLS migration ownership, same-transaction PUBLIC EXECUTE revoke and exact
app EXECUTE grant are mandatory. The relation's owner-only visibility arm and
function/body/ACL/caller census are checked together; table ownership is not a
column-grant restriction. No dynamic SQL, context setter or extra login role is
introduced. SQL scope proof is not JWT verification.

The preliminary physically ReadOnly guarded app-role owner closes before
publishing the captured witness. `ConsentSubjectScope` consumes that immutable
single-use operation/actor/subject/real-host/retained-scope/mode witness on the
actual subsequent owner. Discovery/history is physical ReadOnly; withdrawal is
ordinary ReadWrite. It neither joins/retargets global ownership nor supplies a
Membership, ordinary native session or tenant-wide `app.scope`. The
[applied census](#applied-census-and-qualification) includes this setter and
definer. Existing writers, roles and three global-self descriptors remain. Exact allowed application/native consumers are in the accepted package;
no general-purpose selector, callback, SQL executor or proxy follows.

### Custom-field commit fence

This section owns the named new consumers of the existing canonical Tenant key.
ADR-0074 provides navigation only; existing Identity transition-mode derivation,
User-before-Tenant ordering and strongest-complete-plan/no-upgrade rules remain.

| Consumer | Mode and retained boundary |
|---|---|
| Definition register/revise/publish/retire/discard | EXCLUSIVE Tenant fence before concept/root locks; recheck usage, reservations, exact revision/incumbent and publication feasibility after waiting; retain through COMMIT/rollback |
| Custom-value set/update/remove | SHARED Tenant fence, then Membership lock; fresh owning-contract live admission, exact Active definition and latest consent observations after the wait; retain through COMMIT/rollback |
| Ordinary consent grant/withdrawal and retained-entry withdrawal | EXCLUSIVE Tenant fence before exact tuple/root work; fresh grant Membership/lifecycle or retained withdrawal ownership, predecessor and applicable grant cooldown; retain through COMMIT/rollback |

A final Active revision read occurs after SHARED acquisition. If the value writer
wins, retirement/publication/withdrawal waits for its commit. If the exclusive
writer wins, the waiting value writer observes the new state and refuses an
ineligible new pin/evidence. Historical pins remain interpretable; neither order
converts or deletes them. The completed pre-entry Active global binding lookup
is the global admission observation under ADR-0076. A retained-entry withdrawal
rechecks subject/tuple/org/witness/predecessor and audit after the Tenant fence;
already-admitted withdrawal may finish after concurrent closure as retained
revocation evidence. It grants nothing and discloses no value. P03-10 must settle
or reconcile such owners and unknown commits before fulfillment attestation;
one pass taking Tenant fences does not settle a waiting withdrawal. The Tenancy
definer gains no Identity read, no admin-state function is reused and profile-only
writes add no User key. See ADR-0095 Amendment 1.

Use READ COMMITTED, separate fresh post-wait reads, canonical transaction-level
advisory APIs and existing two-second lock timeout/request deadline. Strongest
plans precede writes; no shared upgrade, cached Active/consent observation,
second business owner or arbitrary per-tuple substitute is admitted. Real
PostgreSQL tests must cover both winner orders and failed MUST/commit rollback;
source scans alone cannot establish the commit boundary.

### Custom-field replay key custody

Only new body-bearing P03-5 protected mutations use the versioned HMAC-SHA256
fingerprint. Historical generic/P03-3/P03-4 fingerprint bytes, claim/recycle and
capacity semantics remain unchanged. The new fingerprint is prefixed text
carrying version, immutable nonsecret key ID and HMAC only, using the
[ADR-0095 length-framed/domain-separated input](../decisions/0095-revision-pinned-membership-custom-fields.md#derived-replay-fingerprints).
Early replay admission and the filter share one implementation; no unkeyed body
digest or raw schema/value/notice is persisted or logged.

A narrow tenant-bound store metadata read selects only the incumbent key ID
before recomputation, including logically expired physical rows. It reads no
body/receipt, returns no generic directory and uses the existing durable store
setter/short owner; it adds no logical setter or connector. Missing, malformed
or unavailable current/read key fails closed before claim/disclosure. Existing
1,000 physical tenant slots and expiry/recycling rules remain: 24-hour logical
expiry is not physical deletion or key-retirement evidence.

`ISecretProvider` supplies `Idempotency:CustomFields:CurrentKeyId` and the closed
`Idempotency:CustomFields:Keys:<id>` ring: one current plus at most three retained
independent random keys, each base64 of exactly 32 bytes; distinct immutable IDs
match ASCII `[a-z0-9-]`, 1–32 characters, and current must exist. Only admission
of new P03-5 mutations depends on this configuration. No committed usable example,
implicit key generation, ID/material reuse or old-hash fallback is admitted.

Rotation distributes the new/current and retained read keys to all replicas
before switching current ID. Remove a runtime read key only when no physically
retained row needs it; backup restore requires the matching ring. Backup keys
remain in operator custody through backup retention. Key loss restores that
same key; compromise requires operator write quiescence, in-flight resolution
and an explicit historical-replay invalidation decision. Do not delete unresolved
rows to rotate. Fingerprints remain Sensitive personal linkage across app/platform
access, WAL, backups, recycling and the P03-10 inventory; HMAC does not anonymize.

## Provider event intake storage

**Derives from:** [ADR-0097](../decisions/0097-retained-provider-events-and-tenant-audit-mirror.md).
The phase Status owns delivery/proof. This contract does not authorize a provider
history query from an ordinary application scope.

### Machine role and physical source

`learnstack_identity_ingress` is a fifth separate LOGIN, NOINHERIT/NOBYPASSRLS,
NOSUPERUSER/NOCREATEDB/NOCREATEROLE/NOREPLICATION. No role membership in either
direction, ownership, schema CREATE or business/Audit/outbox privilege is allowed.
The deploy-owned roles script converges attributes/password and removes incoming
as well as outgoing memberships. Runtime never acquires migration credentials.

`ConnectionStrings:IdentityIngress` configures a private
`ProviderEventIntakeSource`: two retained owners/checkouts per API process,
no admission queue, MaxPoolSize two, reset enabled, no multiplexing/enlistment or
parameter/error-detail logging. Five-second shared operation cancellation,
finite driver/server statement/lock/idle bounds and one-second driver cancellation
retain actual I/O/cleanup. Unconfirmed cleanup keeps its slot/pool and closes
admission; disposal joins actual owners. Independent business-database marker
qualification binds the source to the installed authority's physical database,
not merely the same configured database name. No datasource alias, arbitrary SQL
or callback is exposed to its callers. The source is forbidden in job/external
provider execution. Its pool is additional to the existing connection ledger.

### Identity-owned relation and grant classes

| Relation | Class / immutable data | Runtime grants |
|---|---|---|
| `identity_provider_event_receipts` | Global minimized source identity, normalized fingerprint, subject key/affected User linkage, accepted-or-unaccepted disposition, first received/accepted time and frozen target count | Ingress SELECT only; three owner functions perform the named writes/retirement; no app/platform/outbox rights |
| `identity_provider_event_scan` | Global singleton source/authority/realm and immutable activation lower bound; bounded retention policy, source-time recovery anchor and cursor/attempt/traversal/completion/historical-gap progress | Ingress SELECT/initial INSERT and explicitly enumerated progress-column UPDATE; no source retargeting UPDATE, DELETE or app access |
| `identity_provider_event_problems` | Global stable event problem or interval/offset locator, closed reason, bounded retry/age/resolution state; never raw payload/body hash/error text | Ingress SELECT/INSERT and only retry/resolution-column UPDATE; retirement only through its function |
| `identity_provider_event_targets` | Tenant-owned independently retained normalized fact, affected subject, stable ReceiptId/TargetId/EventId and scheduler/completion state; no FK to the expiring receipt | App SELECT under tenant RLS and only `enqueued_at` UPDATE; ingress has no direct rights; exact owner functions create/claim |

Every relation has ENABLE and FORCE RLS. Global policy arms name only the
migration owner and confined machine role, with receipt writes owner-only.
The target's single isolation policy admits its actual announced app tenant or
the migration owner; an arbitrary provider field cannot announce scope. Target
creation uses the owner function, not an ordinary EF mutation. The Domain marker,
Identity EF filter/model, actual app-role isolation and closed applied-table
class census cover the tenant target. It has no organization scope to widen.

[The Identity DDL installer](../../backend/src/Modules/Identity/LearnStack.Modules.Identity.Infrastructure/Persistence/ProviderEventStorageDdl.cs)
and [target model](../../backend/src/Modules/Identity/LearnStack.Modules.Identity.Infrastructure/Persistence/ProviderEventTargetConfiguration.cs)
implement the relation, grant and function contracts above.
The forward migration installs this class without changing previously applied
SQL. Down refuses retained-data loss; deployment rollback needs forward repair.
Indexes on affected UserId/subject key land in P03-6, not in a later DSAR backfill.

The additional Membership `USING` arm is exactly migration-current-user plus
machine-session-user plus nondeleted Active/Suspended rows. It permits the fixed
acceptance function's snapshot, never direct machine SELECT or a normal owner
self read. The complete current predicate retains the original app and global-self
arms and the independent existing `WITH CHECK`:

```sql
ALTER POLICY memberships_isolation ON public.memberships USING (
    (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
     AND (organization_id IS NULL
          OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
          OR NULLIF(current_setting('app.scope', true), '') = 'tenant'))
    OR (current_user = 'learnstack_migration'
        AND session_user = 'learnstack_identity_ingress'
        AND status IN ('Active', 'Suspended')
        AND deleted_at IS NULL AND deleted_by IS NULL)
    OR (current_user = 'learnstack_migration'
        AND status = 'Active' AND deleted_at IS NULL
        AND EXISTS (SELECT FROM public.users u
            WHERE u.id = public.memberships.user_id
              AND u.authority_id::text = NULLIF(current_setting('app.identity_authority_id', true), '')
              AND encode(u.subject_key, 'hex') = NULLIF(current_setting('app.identity_subject_key', true), '')
              AND u.status = 'Active'))
);
```

### Function and completion confinement

The [applied census](#applied-census-and-qualification) includes
`fn_identity_provider_event_accept`, `fn_identity_provider_event_claim` and
`fn_identity_provider_event_retire`. All run as the NOBYPASSRLS migration owner
under FORCE RLS, fixed `search_path=pg_catalog`, qualified static relations and
same-transaction PUBLIC EXECUTE revoke; only the ingress role receives EXECUTE.
The exact SQL/ACL/owner/caller census admits no fourth provider definer.

New acceptance validates installed source, selected kind, finite/current retained
time and 32-byte optional subject key. Stable `(authority, realm, provider ID)`
uniqueness owns deduplication. A separate post-conflict statement reads the
winning receipt under READ COMMITTED. Different normalized content records a
collision without rewriting accepted evidence. User shared fencing precedes a
fresh status/Membership snapshot; Active/Suspended nondeleted memberships supply
at most 256 distinct tenant recipients. Owner visibility for that query is
explicitly restricted to ingress execution; ordinary app visibility is unchanged.
A retained accepted exact fingerprint reconciles before current source-age
validation. Source expiry or a shorter qualified policy cannot erase a committed
acknowledgement; new or still-unaccepted facts keep the activation/retention/
future-time bounds. Receipt/target IDs and the frozen recipient set never change.
An observation expiring between HTTP read and SQL admission records a minimized
`out_of_window` problem and remains unaccepted, allowing later positions to
continue. A later genuinely admissible exact fingerprint resolves only its
matching recoverable problem; no acceptance clears an irrecoverable gap.
Missing/unbound/closed/no-recipient are durable receipt-only outcomes. Overflow
is durably unaccepted, has no targets/ACK and cannot truncate recipients.

The scan's `recovery_anchor_at` begins at activation and advances to a completed
traversal's source upper bound, never its later processing timestamp. Starting
another sweep or replacing the qualified retention first compares that frontier
with the prior retained lower bound. Expired continuity sets the sticky
historical-gap/earliest-gap pair even when completed cursors are NULL. A later
traversal, process restart, retirement or retention increase cannot clear it.
This is conservative recovery accounting, not proof of gap-free source capture.
An unreadable singleton has no normalized immutable identity. Empty or readable
offset retries do not resolve that coverage problem: pagination movement can
substitute a different event. Readable retry facts earn only their own acceptance;
the original positional gap remains unresolved and eventually irrecoverable.

Claim returns one stored target with fresh token and thirty-second database-time
lease. Only the private `ProviderEventRecipient` minter turns the returned tuple
into a single-use ordinary production witness. Per-tenant EventIds are fixed
UUIDv7 values minted by this confined database owner, not recomputed on retries.
An announced provider owner cannot be reannounced, retargeted or cleared by a
second setter, even for the same tenant. Ordinary public/protected/provisioning
requests and module EF commands do not borrow this origin. Only the closed
production SQL owners and ordinary `IOutbox` perform its target/outbox act.
The app may only mark enqueue completion; token/lease/current transaction and
sticky timeout are checked immediately before commit. Every provider COMMIT also
requires the claimed target's enqueue mark and exact matching outbox, including
when no target UPDATE was attempted; an empty or business-only frame refuses.
A deferred target guard
requires its exact tenant/EventId/TargetId/type outbox row in that same transaction.
Target enqueue completion cannot commit separately from its outbox effect.
The earlier global intake acceptance has its own explicit commit boundary. Target facts and completed enqueue state are immutable.

Retire removes at most 100 receipts and 100 problem records per invocation after
32 days, separately from retained tenant targets. The machine owner drains up to
sixteen such independently committed batches per worker turn. Remaining receipt,
problem or source-expiry marking work schedules another turn after source reads
and target publication, rather than waiting another thirty seconds. Zero removed
receipts does not imply an empty problem backlog. Private health exposes overdue
receipt/problem counts and oldest overdue age; finite throughput is not a
hard deletion-time guarantee. It records historical gap state before deleting
unresolved problem evidence. The source accepts at most 30-day
history and never resets its activation boundary; receipt retirement is not a
replay permission. Target, outbox, delivery/inbox and Audit copies retain their
coordinated Phase 11 retention dependency. P03-10 owns subject erasure across all
these stores and immutable linkage; no global erasure writer is added here.

## Federation connection storage

**Derives from:** [ADR-0099](../decisions/0099-confined-tenant-federation.md) and its
Amendment 1. P03-8 Step 1 implements the storage; the federation operations that
write it are Step 2's, and the [phase Status](../roadmap/phase-03-identity-admin.md)
owns qualification.

`federation_connections` is Identity-owned, tenant-owned and tenant-wide (§ Table
classes): `[TenantOwned]` only, no organization column, the tenant-wide EF filter,
`ENABLE` and `FORCE` RLS with the one tenant-only isolation policy of
[the canonical template](#tenant-owned-and-organization-scoped-tables), and
`SELECT`, `INSERT`, `UPDATE` to `learnstack_app` and a four-column `SELECT` to
`learnstack_platform` ([below](#federation-operator-projection)); no `DELETE` grant.
It is the
eighth member of the `SchemaTableClasses` Identity contextual class. The forward-only
migration refuses reversal.

| Facts | Storage contract |
|---|---|
| Identity | UUIDv7 `FederationConnectionId`; `(tenant_id,id)` reference key; tenant, protocol, alias, issuer or entity identifier and creation stamps immutable |
| Alias | `lsf-` plus the identifier's 32 lowercase hex characters, checked against `id`; never input, so a tombstone keeps its alias reserved without an index |
| One per tenant | Partial unique `(tenant_id) WHERE deleted_at IS NULL` (§ Soft Delete); a tombstone frees the slot |
| Lifecycle | `Draft`, `TestOpen`, `TestPassed`, `Active`, `Disabled`, terminal `Deleted` tombstone with `deleted_at`/`deleted_by` set; CHECKs bind state, protocol, source kind and client identifier (OIDC only) |
| Pending write | Kind, operation identifier, actor, start, quiet-window end (start + 90 seconds) and desired digest are all null or all set; none on a tombstone |
| Test attempt | Identifier, actor, revision (= configuration revision), expiry and result exist exactly in `TestOpen` (Pending) and `TestPassed` (Passed, expiry = pass + 10 minutes) |
| Values | Display name 1–80 code points, trimmed, `IS NFC NORMALIZED`, with no C0/C1 control, format (bidirectional marks, embeddings, overrides and isolates included), line or paragraph separator, non-U+0020 space, private-use or blank-rendering code point (U+115F, U+1160, U+3164, U+FFA0, U+2800), and no leading variation selector or generic combining mark; unassigned code points and a leading script-specific mark are refused by the domain only. Issuer and client identifier visible ASCII; an OIDC issuer has no userinfo, query or fragment, a SAML entity identifier stays free-form; digests 64 lowercase hex; configuration revision ≥ 1 |
| Actors | `created_by`, `updated_by`, `pending_actor`, `test_actor` and `deleted_by` are UUIDv7 and never the system actor, as `ck_users_actor` requires of `users.id`; the nil UUID has no version and is refused |
| Personal data | Configuration columns `None`; `pending_actor` and `test_actor` are pseudonymous `Identity` identifiers; audit columns as § Audit Columns |
| Secrets | No secret, token, assertion, certificate or key column; `Federation_Connection_Persists_No_Secret_Column` closes the column set |

`fn_identity_federation_connection_guard`, a `SECURITY INVOKER` `BEFORE INSERT OR
UPDATE` trigger, admits only `learnstack_app`, requires the Identity tenant fence
(`fn_identity_assert_tenant_fence`, shared), starts every row as a `Draft` with its
pending Configure, pins the immutable columns, advances `row_version` and a monotonic
`updated_at`, bounds `created_at` and `updated_at` above by `transaction_timestamp()` plus
five minutes, admits a revision step only for a newly begun Configure or Rotate secret,
refuses a second unsettled operation and admits only ADR-0099's transitions:
`Draft`→`TestOpen` (applied test start), `TestOpen`→`TestPassed` and
`TestPassed`→`Active` (no pending write), any of `TestOpen`/`TestPassed`/`Active`/
`Disabled`→`Draft`, `Active`→`Disabled` (Disable Begin), and a confirmed Delete to the
terminal tombstone, which no later UPDATE may change. It also pins the pending and test
columns:

- While the pending identifier is unchanged, its kind, actor, start, quiet-window end
  and desired digest are unchanged. A new operation starts at the update's
  `updated_at`, by its `updated_by`, for the row's desired digest, and only from a
  state its kind admits: Configure or Rotate secret into `Draft` with the revision
  step, Rename in place, test start from `Draft`, Disable from `Active` into
  `Disabled`, Delete in place or from `TestOpen`/`TestPassed`/`Active` into `Draft`.
- A test window opens with the applied test start, for its starter, expiring 10 minutes
  after that update. The attempt identifier, actor and revision are fixed while the row
  stays in `TestOpen` or `TestPassed`; expiry, result and pass time move only with the
  pass, stamped at that update before expiry, and Activate lands before the activation
  expiry.
- Configuration moves only with its own operation: source kind, client identifier
  and configuration digest with the revision step, the display name with a newly
  begun Rename, and the desired digest with any newly begun operation. The applied
  test start records the readback of its pending digest as `last_provider_digest`,
  and Activate records the desired digest.
- The tombstone's `deleted_at` and `deleted_by` equal the confirming update's
  `updated_at` and `updated_by`.
- No lower bound against the transaction clock applies, because the aggregate
  supplies its own instants; a stamp back-dated within the monotonic order is admitted.
- Every refusal condition is evaluated as `(condition) IS NOT FALSE`, so a condition
  that is NULL because a nullable pending or test column is NULL refuses: the guard
  fails closed.

### Federation operator projection

**Derives from:** [ADR-0099](../decisions/0099-confined-tenant-federation.md) Amendment
10 item 5 and Amendment 11 item 2. The operator's report asks one question of the
registry, whether a broker the realm lists still has a live row, and reads it as
`learnstack_platform` through four columns, which the platform role's `BYPASSRLS`
makes readable across tenants and the grant alone bounds:

```sql
GRANT SELECT (id, tenant_id, state, deleted_at) ON public.federation_connections TO learnstack_platform;
```

The platform role receives no other privilege on the table: a statement that names the
alias, display name, issuer, client identifier, configuration digest or any other column
is refused by PostgreSQL, and so is every write. The grant is a forward-only migration
of the Identity chain, because the table is created there after the Platform chain has
run. The reader is the one statement of the operator's owner, which sees tombstones
and reads by primary key; the architecture census pins it whole, and tests read the
granted columns, refuse every other, and read two tenants' rows through the role.

### Federation host-alias read

**Derives from:** [ADR-0099 Amendment 6](../decisions/0099-confined-tenant-federation.md#amendment-6--host-alias-carrier-and-test-record-carrier-2026-11-14)
(H). The native self read (`GET /api/v1/identity/self`) ends before tenant resolution,
so it cannot use the ambient owner. The [setter census](#applied-census-and-qualification)
includes `FederationHostAliasReader`.

- **Connection.** Its own short transaction on the application data source, as
  `learnstack_app`; `SET TRANSACTION READ ONLY` is the first statement.
- **Announcement.** `app.tenant_id` only, set to the classified host tenant. No
  organization, scope, host or identity GUC; the platform sentinel and an unassigned
  identifier are refused before any connection.
- **Read.** One statement: the host tenant's live, `Active` alias and protocol, through
  `FederationConnectionReads.LiveSql`. RLS and the explicit `tenant_id` predicate both
  apply. A second row or an alias outside the derived shape is unavailable.
- **Entitlement.** The protocol's `identity.sso.*` key through `IEntitlementProvider`,
  the port `IFeatureFlags` composes over; both keys are plan-projected, default false
  and name no killswitch, so the answer equals the composed one. The reader refuses a
  descriptor that ever names a killswitch.
- **Outcome.** The alias or null. Any failure, the three-second deadline included, is
  unavailable, which the self read reports as 503 and never as null.

It writes nothing, grants nothing and is consulted only by `GlobalSelfEntryMiddleware`,
for the self state and the bootstrap result (never the contexts read). [`Federation_Host_Alias_Setter_Is_Read_Only_And_Host_Only`](21-architecture-tests-catalogue.md#federation_host_alias_setter_is_read_only_and_host_only)
pins its statements, implementation and caller;
`Out_Of_Band_Setters_Open_Read_Only_Transactions` lists it among the own-connection
readers.

## Operator onboarding storage

**Derives from:** [ADR-0102](../decisions/0102-production-tenant-onboarding.md) and its
Amendment 1. An operator onboarding act runs on the application role under the ordinary
tenant announcement, so it adds no table, no policy and no table grant. It adds one
confined definer.

### Operator subject resolution

`users` is under forced row security keyed by identity settings that every tenant
announcement blanks, so a tenant transaction cannot read it. The act that names a first
administrator by provider subject needs the `UserId` of an Active user, so one definer
answers exactly that:

- **Function.**
  `public.fn_identity_operator_resolve_user(selected_authority uuid, selected_subject_key bytea) RETURNS uuid`,
  `LANGUAGE plpgsql STABLE SECURITY DEFINER`, owned by `learnstack_migration` (whose
  policy branch sees `users`), fixed `search_path=pg_catalog`, `REVOKE ALL FROM PUBLIC`,
  `EXECUTE` to `learnstack_app` only.
- **Refusals.** Any session user but `learnstack_app`, an empty tenant announcement, a
  read-only or non-`READ COMMITTED` transaction, a null argument, a key that is not 32
  bytes, and any authority id other than the one stored in `identity_authority`. Each
  raises `23514` and reveals nothing.
- **Answer.** The `id` of the one `users` row with that authority and key whose `status`
  is `Active` and whose `deleted_at` is null, otherwise null. It reads
  `identity_authority` for its refusal check and `users` for its answer, and nothing
  else, and it writes nothing.
- **Caller.** `OperatorSubjectResolver`, which derives the key with the one
  `IdentitySubjectKey` implementation under the deployment's qualified authority, so a
  request supplies the provider subject and nothing else. The body, ACL, owner and
  volatility are pinned by the definer census in `GlobalIdentitySchemaTests`, and the
  callers of the function and of its port by
  [`Only_The_Operator_Administrator_Core_Resolves_An_Operator_Subject`](21-architecture-tests-catalogue.md#only_the_operator_administrator_core_resolves_an_operator_subject).

A Membership written under that answer still passes the ordinary admission guard, which
re-reads the User's eligibility under the user fence, so the resolver is a lookup and
not an authority.

**Residual.** The function is executable by `learnstack_app` and checks the session and
the arguments, not a witness bound to an operator act, as the invitation and consent
definers do. Any application-role transaction that announces a tenant can ask it whether
a provider subject is an Active user and receive the `UserId`. The key is an unkeyed
hash that supplies neither secrecy nor admission authority
([ADR-0072](../decisions/0072-application-owned-identity-bootstrap.md)), so the answer
discloses that a person exists, not who they are or what they may do. The handlers check
that the act is live before they call it; no SQL-level binding is added.

## Controlled issuer rebind storage

**Derives from:** [ADR-0104](../decisions/0104-controlled-issuer-rebind.md) and its
Amendment 1. The rebind changes one column of the one `identity_authority` row, from a
sixth login role used by an offline tool. It adds a role, exact column grants, four
policy changes, one trigger and one advisory-lock key. It adds no function to
the [definer census](#applied-census-and-qualification).

### The role

`learnstack_identity_rebind` is `LOGIN NOINHERIT NOBYPASSRLS NOSUPERUSER NOCREATEDB
NOCREATEROLE NOREPLICATION`, a member of nothing and with no member. Its credential is
`ConnectionStrings__IdentityRebind`, read by the tool from its own environment with
`Environment.GetEnvironmentVariable`, never by `GetConnectionString`, and confined to
the one tool file that reads it by
[`The_Identity_Rebind_Credential_Is_Named_Only_By_The_Rebind_Tool`](21-architecture-tests-catalogue.md#the_identity_rebind_credential_is_named_only_by_the_rebind_tool).
No API, worker, seeder, web or compose service receives it. The migration refuses with
a readable message when the role does not exist, because the roles script is its only
definition.

A runtime role's membership in either confined role is not detected at runtime start,
because the guard of a runtime connection asks about bypass attributes. The roles script
revokes such a membership on every run, and the tool's own posture check refuses a role
that has one.

### Grants, read from the column view

Table-level views do not show column grants, so the census reads
`information_schema.column_privileges`, and the table-level census lists only the two
table-wide grants.

| Object | Privilege |
|---|---|
| `identity_authority` | `SELECT`, and `UPDATE (issuer)` only |
| `users` | `SELECT (authority_id, subject_key, provider_subject, status)` only |
| `audit_log` | `INSERT` only, on every column; the policy bounds the row |

It holds no function `EXECUTE` of its own, no sequence, no schema `CREATE` and no
database `CREATE`. `IdentityAuthorityRebindStorageTests` asserts the exact column set,
the absence of the rest, and each refusal as the role itself.

### Policies

One permissive policy per command is kept. `identity_authority_read` gains the role
beside the application role and the owner; a third policy, `identity_authority_rebind`,
admits `UPDATE` of the `id = 1` row to the role and nothing else; `users_isolation`
gains the role in its `USING` and keeps its `WITH CHECK`, so the role sees every user
and may write none.

The `audit_log_isolation` policy is restated in its `WITH CHECK`, by the central audit
installer because no module names the table. The ordinary tenant arm now excludes this
role: that arm admits whatever tenant a session announces, any session can announce one,
and an arm that admitted the role there would let it write a row into any tenant's
trail. The rebind arm admits only the platform sentinel tenant, the identity module, no
organization, `Must` and `SecurityEvent`, entity type `IdentityAuthority`, reason
`issuer_rebind`, no actor, mail, address or agent, an operator attribution in
`metadata`, and exactly `identity.authority.rebind_attempt` with outcome
`indeterminate` or `identity.authority.rebind` with outcome `success`. The role has no
`SELECT` on the table, so it cannot read its own rows back.

### The key trigger

`fn_identity_authority_immutable_key()` is a `SECURITY INVOKER` trigger function, owner
`learnstack_migration`, `search_path=pg_catalog`, `REVOKE ALL FROM PUBLIC`, on `BEFORE
UPDATE` of `identity_authority`. It raises `23514` when `id` or `authority_id` changes,
for every role, so the stable key the subject keys hash cannot move even where a grant
would allow it. It is the thirtieth function and thirtieth trigger of the Identity
chain census. The issuer grammar stays in the tool and in qualification, not in SQL.

### The lock

One bigint advisory key, `IdentityAdvisoryLockKey.ForAuthorityRebind()`, SHA-256 over
the length-prefixed strings `learnstack.identity.lock.v1` and `authority-rebind`, the
first eight bytes as a big-endian signed integer, with an independently computed vector
pinned in `GlobalIdentityKeyTests`. The tool takes it **exclusive**
(`pg_advisory_xact_lock`) as the first statement of one direct, never-pooled
transaction. Authority qualification and the User-creation admission take the **shared**
form first and always before the subject lock, so the order is fixed and the tool,
which takes only this key, cannot form a cycle.

- **Qualification** takes it after `SET TRANSACTION READ ONLY` and before its read;
  under `READ COMMITTED` the next statement sees the rebind it waited for and compares
  against the new issuer. It sets no `lock_timeout`, so a start that overlaps a rebind
  waits until the command timeout (thirty seconds) and then fails with the fixed
  qualification message, which stays failed until the process restarts.
- **The creation admission** takes it under its two-second `lock_timeout` and then reads
  the stored authority and issuer, refusing with `IdentityAuthorityChangedException`
  when they are not the facts the process qualified with. A creation during a rebind is
  therefore refused after two seconds, not held. A lock alone would only delay a
  creation from a process that qualified before the rebind; the comparison is what
  refuses it. The refusal answers as the sibling storage failures do and is counted
  in `learnstack_identity_lock_refusals_total{lock_kind="authority",reason="mismatch"}`.
- **The tool's reconciliation** of an unknown `COMMIT` takes the shared form too, so it
  reads the issuer only once the original transaction has ended.
- [`Only_The_Rebind_Run_And_The_Two_Freeze_Readers_Take_The_Rebind_Lock`](21-architecture-tests-catalogue.md#only_the_rebind_run_and_the_two_freeze_readers_take_the_rebind_lock)
  pins the takers.

### What the tool checks before it uses the role

Server-side, as the role: `session_user` and `current_user` are the role; it is not
`INHERIT`, `BYPASSRLS`, superuser, `CREATEDB`, `CREATEROLE` or `REPLICATION`; it has no
membership either way, owns no relation, function or schema, and has no schema or
database `CREATE`; it holds no privilege, table, column or sequence, including the
maintenance privilege of PostgreSQL 17, on any other relation of `public`; and on the
three it uses it holds exactly the declared grants, compared column by column in both
directions, so an extra column privilege and a missing declared one both refuse. A
relation that belongs to an extension (`pg_depend` type `e`) is not counted, so the
`PUBLIC`-readable views of `pg_stat_statements` do not lock the tool out; any other
relation in `public` that the role can reach, a privilege through `PUBLIC` included, is.
The session's own `lock_timeout`, `statement_timeout` and
`idle_in_transaction_session_timeout` are read back from `pg_settings` and must be what
the tool asked for, so a connection pooler that drops startup options refuses the run
instead of silently removing the lock wait and the idle fence. A check the catalog
cannot answer is a failed check. Any other posture refuses the run before the lock, and
the refusal names the first check that failed as a closed `detail`.

The freeze check counts sessions of the application, outbox, ingress and platform roles
in the database other than its own, from `pg_stat_activity`, which shows another role's
session with its role and database even where the statement is hidden. It runs before
the new realm is read and again immediately before the change. The server serves that
view from one snapshot per transaction, so each count first calls
`pg_stat_clear_snapshot()`, which every role may execute; without it the second count
would repeat the first and a host that starts while the proof runs, and never takes the
rebind lock, would not be seen. The tool turns Npgsql's application keepalive off and
asks the operating system for TCP probes instead: a client keepalive is a message, and
every message the server receives restarts its idle-in-transaction clock, so the
fifteen-minute fence that frees a hung tool's lock would never fire.

### Proof

Real PostgreSQL as the role itself and as each other role:
`IdentityAuthorityRebindStorageTests` (column privileges, the one admitted `UPDATE`,
the key trigger with the grant present, the `users` read, the two audit rows, every
refused variant, and the rows a role cannot widen by announcing a tenant),
`IdentityAuthorityRebindLockTests` (a start that waits for a rebind and then fails or
passes on the value it left, a creation refused within its timeout, a straggler refused
after the change), `IdentityAuthorityRebindTests` (the run end to end, every refusal
class and posture drift, the continuity rules, an audit failure rolling the change back,
a killed session, a lost commit acknowledgement and a reconciliation that waits) and
`IdentityAuthorityRebindToolTests` (the offline tool as a child process). The census
counts are in `GlobalIdentitySchemaTests` and the head pin in `MigrationRollbackTests`.

## Operator recovery storage

**Derives from:**
[ADR-0103](../decisions/0103-operator-recovery-of-asynchronous-work.md) and its
Amendment 1. Operator inspection reads metadata through the platform role's column
grants, and the two fenced transitions run on the dispatcher's outbox role. The
canonical SQL of every grant and index named here is in the [Outbox](#outbox),
[Inbox](#inbox) and Background jobs blocks, which migration tests compare with the
applied schema, and the head of the Platform chain is pinned in
`MigrationRollbackTests`.

### The platform role's inspection grants

`learnstack_platform` holds `SELECT` on named columns of four tables and nothing
wider: twelve columns of `outbox_messages`, fifteen of `event_deliveries`,
twenty-seven of `background_jobs` and every column of `background_job_reservations`.
It never reads `payload`, `metadata`, `correlation_id`, `causation_id`,
`actor_user_id`, `topic`, `partition_key`, `locked_by`, a job's `parameters`, `plan`,
`plan_fingerprint`, `traceparent`, a causal column, `operation_id` or an ownership
or bridge token, so a statement that names one is refused by PostgreSQL itself. The
role kept `DELETE` on `outbox_messages` for the retention purge of
[Phase 11](../roadmap/phase-11-production-hardening.md), and the table-wide `SELECT`
it held beside it was revoked, because a column grant next to a table grant excludes
nothing. Column privileges are read from `information_schema.column_privileges`, as
for every column-grant table. The database bounds which columns a page can read and
the length of `last_error`, not its content, so the inspection shows a `last_error`
only when it has the shape of the dispatcher's descriptors. Two partial indexes,
`ix_outbox_messages_dead_lettered` and `ix_event_deliveries_dead_lettered`, serve
the dead-lettered scan the inspection pages by keyset, and a test asks PostgreSQL for
the plan of the statement the inspection runs. The migration builds them without
`CONCURRENTLY`, inside its transaction, as the earlier ledger indexes were. The
migration is forward-only.

### The two transitions

Both run on the outbox role, which already holds the column `UPDATE` grants they
need, the lifecycle `SELECT` of `tenants` and `INSERT` on `audit_log`: no write
grant was added. Each locks one row with `FOR UPDATE`, compares the fence the
operator read, checks the state, and updates under the same predicate with
`RETURNING old.*` and `new.*`, so the witness is built from what the statement did
and the row is written on the same transaction before `COMMIT`. Which fences and
which states are refused is decided by ADR-0103 (§ 2, § 3 and Amendment 1) and is
not restated here.

- **Replay** fences one `(tenant, subscription, event)` row of `event_deliveries`
  and writes that table only. The inbox row, the siblings and the producer row are
  untouched.
- **Producer reset** fences one `outbox_messages` row and writes that table only.
  It writes no delivery row.

The timestamp of a fence is `timestamptz` to the microsecond. It is carried and
compared exactly, and a test presents a fence one microsecond off.

### The operator lane

Each messaging store has two slots for the dispatcher's own SQL owner and its
uncertain-COMMIT reconciliation and a third, reserved for the operator owner. The
operator never takes the dispatcher's slots, and a second concurrent operator call
on a store is refused. The lanes are two of the thirteen messaging and bridge slots
in the [capacity ledger](#shared-dispatcher-source-lifetime-and-capacity), which is
54 for the default topology and 160 for the maximum. The stores share one
unconfirmed-cleanup seal, so a cleanup fault on the operator lane seals the store
as one on the dispatcher's lanes does.

### Proof

Real PostgreSQL as each role:

- `DeliveryDispatchStoreTests` and `OutboxDispatchStoreTests`: the current fence
  applies; every stale variant, one microsecond included, refuses and changes
  nothing; each refused state; a tenant that is not serving; a forced audit failure
  rolling the change back; an admission for another operation, a stale one or a spent
  one; the witness refusing each substituted field of the row and a transaction that
  is not its own, and a witness reused on a later transition; a busy operator lane
  that leaves the dispatcher's slots alone, in each store; a lost commit
  acknowledgement; the real `OperatorRecovery` owner reaching the right store and
  counting each outcome under its own operation; and the siblings and the inbox
  byte-identical after a replay.
- `DeliveryInspectionTests`: pages and keyset cursors (equal instants and the
  tenant, subscription and event tie-break included), a cursor refused under another
  resource or state, the entry row, the job occupancy counts, the descriptor shape of
  `last_error`, the exact columns the platform role can and cannot select, the two
  indexes' keys and predicates and the plan of each dead-lettered page, and a
  refused credential surfacing as a defect where an unreachable database is a
  retryable outage.
- `PlatformOperatorHttpTests` and `PlatformAdminGateTests`: the routes, their
  statuses and contract, and the pair of permissions, each held alone.

## Subject export projection and hold ordering

**Derives from:** [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md).

For the P03-11 writer, the Audit projection applies only under its
`learnstack_audit_export` owner and signed job, attempt, backend PID, full
transaction ID and page witness. Audit consumes the verifying job and
Identity definers. They execute only for that owner. The canonical audit
policy adds the witnessed SELECT arm and keeps FORCE RLS and its existing
write checks. The accepted record owns the exact row selector and custody.

The administrator runs `02-create-roles.sql` and `03-audit-export.sql` before
migrations. The projection role has no login, membership, schema creation
or bypass right. Its database `TEMPORARY` privilege supports only its
transaction-local sequence. The administrator owns the isolated pgcrypto
installation. The owner can call only its byte-array HMAC overload there.
The public definer delegates to the private invoker `read_page`. The job
verifier and request verifier run as `learnstack_migration`. The latter
inserts and deletes a PID and full transaction ID receipt for that person's
Memberships inside its call. The Membership policy adds this read condition
for the migration owner during an app session. Neither policy changes its
write checks. PostgreSQL checks function privileges even for unselected
branches. The two policy helpers are invokers with explicit role checks.
Runtime login roles have no private schema usage.

The projection validates every signed page and the final receipt. Ordinal
zero creates a private temporary table. Each read consumes the next ordinal
and advances its cursor before releasing rows. The selector operates only
while the verified row is active. Closing deletes that row and leaves the
empty table until commit to prevent reuse of the first ordinal. A retry
requires a new transaction and attempt. The [deployment procedure](../runbooks/data-export.md#provision-the-audit-witness-key)
owns key custody and recovery.

The same User fence serializes hold activation and release with individual
execution commitments. A hold is effective after commit in the database
used by the gate. Export observes eligibility again in its existing fenced
READ COMMITTED publish transaction. A blocked export writes the two
terminal arrows inside that transaction. A closure's User moves before its
initiating closure and sibling arrows. Ordinary RLS, context and fence order
remain the baseline. The [Phase 03 Status](../roadmap/phase-03-identity-admin.md)
owns implementation and evidence.

## Retained own data-request scope

**Derives from:**
[ADR-0106 § 9](../decisions/0106-subject-data-requests-authority-and-status.md),
[ADR-0107 § 8](../decisions/0107-data-request-fulfillment-and-account-closure.md) and
[ADR-0095 Amendment 5](../decisions/0095-revision-pinned-membership-custom-fields.md). A
person reads and files data requests after their Membership is gone, and a Suspended
person does so at all, through the consent subject's model. This section owns the one
definer, its two owner arms and the setter that consumes its result; the
[phase Status](../roadmap/phase-03-identity-admin.md) owns the native operations that
call it and their qualification.

### The function

`public.fn_identity_own_data_request_scopes(p_actor uuid, p_host_tenant uuid,
p_host_organization uuid, p_mode text, p_organization uuid, p_after_organization uuid,
p_limit integer)` → rows of `(tenant_id uuid, organization_id uuid)`.

- **Answer.** The scope groups in the host's tenant in which the actor holds a
  Membership of any status, a Revoked tombstone included, or has any data request; on an
  organization host only that organization's group, never the tenant-wide group or a
  sibling branch. Distinct, at most twenty, ordered by organization with the tenant-wide
  group first under the nil key. No Membership, request, status, profile or provider
  data, and no write.
- **Modes.** `list` requires a NULL `p_organization`; its optional
  `p_after_organization` is the last key of the previous page, the nil UUID standing for
  the tenant-wide group. `select` proves one exact group (`p_organization` NULL for the
  tenant-wide group), takes no cursor and a limit of exactly one.
- **Refusals,** all `23514`: a session user other than `learnstack_app`; any announced
  `app.tenant_id`, `app.organization_id`, `app.scope`, `app.identity_authority_id` or
  `app.identity_subject_key`; a transaction that is not READ ONLY and READ COMMITTED; a
  NULL, nil or SystemActor actor; a NULL, nil or sentinel host tenant; a nil host or
  selected organization; any mode, limit or argument combination outside the two modes.
- **Confinement.** `LANGUAGE plpgsql VOLATILE SECURITY DEFINER`, owned by the
  NOBYPASSRLS `learnstack_migration`, fixed `search_path=pg_catalog`,
  `REVOKE ALL FROM PUBLIC`, `EXECUTE` to `learnstack_app` only. The actor is not
  authenticated by SQL: as for the consent definer, only normalized verified binding
  state supplies `p_actor`, and the caller census confines the one caller,
  `OwnDataRequestScopeLookup`, which runs it on a physically READ ONLY owner in a child
  scope and closes that owner before any observation escapes.

### The two owner arms

`memberships_isolation` and `data_subject_requests_isolation` each gain one USING arm,
beside their unchanged application arm and unchanged WITH CHECK; the Membership policy
keeps its provider-ingress and self-discovery arms. Both arms are written identically:

```sql
current_user='learnstack_migration' AND session_user='learnstack_app'
AND NULLIF(current_setting('app.tenant_id',true),'') IS NULL
AND NULLIF(current_setting('app.organization_id',true),'') IS NULL
AND NULLIF(current_setting('app.scope',true),'') IS NULL
AND NULLIF(current_setting('app.identity_authority_id',true),'') IS NULL
AND NULLIF(current_setting('app.identity_subject_key',true),'') IS NULL
AND current_setting('transaction_read_only')='on'
```

An arm admits exactly the state the function requires on entry, and only to code that
runs as the owner, that is, to a definer body. It is state-bound, not caller-bound: a
policy cannot see which function is running. No other definer reads either table in that
state: the self-discovery and creation definers require an identity announcement, the
Membership guards run inside a tenant's write, the provider definers run for their own
login role and the consent definer reads only its own table. The subject
export verifier and delayed export eligibility projection both require
a writable transaction in the announced group. Only own-scope discovery
uses the unannounced read-only arm of `data_subject_requests`.
The definer census pins every body, so a new definer that
would read through these arms is a reviewed change. The arms are read-only by their own
predicate; the artifact, ticket and chunk tables gain none.

### The setter

`OwnDataRequestScope` is a [logical tenant setter](#applied-census-and-qualification)
([Security § The out-of-band setters](11-security.md#the-out-of-band-setters)). It
consumes a single-use immutable operation/actor/subject/real-host/group/mode witness
(`OwnDataRequestScopeWitness`) on a fresh physical owner: `list` and `read` are physical
READ ONLY. Creation, cancellation, ticket mint, chunk or batch read, revocation and
`ScopeLabel` use ordinary READ WRITE. The two download shapes share `Chunk`.
The label read commits MUST evidence and Tenancy projects only the name in
that witnessed organization. The setter announces exactly the witness's group through the one witness-aware core, never joins or retargets
an owner, and supplies no Membership, ordinary native session or tenant-wide
`app.scope`. Its context origin, `HostAndOwnDataRequestScope`, reaches only operations
of the `OwnDataRequestEntry` policy kind. Its one minter is the native retained-entry
source, `OwnDataRequestSubjectSource`, which is also the function's one observer through
the confined lookup and runs before the context exists; the entry itself is owned by
[Security § Retained consent-subject admission](11-security.md#retained-consent-subject-admission).

### Proof

Real PostgreSQL as `learnstack_app` and as each other role, in
`OwnDataRequestScopeTests`: the subject's exact groups on a tenant and an organization
host, paging and selection, two tenants and two organizations, Suspended and Revoked
Memberships and a request-only group retained, every refused state and argument, the
function's ACL and owner, the two arms shut to a session and to every other role, a
dirty probe that states exactly what the arms admit, the request policy against an
independent canonicalized oracle, the confined lookup, and the setter's captured owner.
The Membership policy oracle is in `GlobalIdentitySchemaTests`, and the census counts
are there too; the head pin is in `MigrationRollbackTests`.

## Data-request operator storage

**Derives from:**
[ADR-0107 § 8](../decisions/0107-data-request-fulfillment-and-account-closure.md) and
[ADR-0108](../decisions/0108-privileged-audit-redaction.md) § 8 and § 9. The operator's
data-request inspection and erasure completion run on `learnstack_platform` in the
platform scope. The Identity migration
`20261122200000_grant_platform_data_request_operations` carries the guard arm, the grant
and the two indexes below; it is forward-only, and the head of the Identity chain is
pinned in `MigrationRollbackTests`.

### The request guard's platform arm

`fn_identity_data_request_guard` gains one branch for a session whose `session_user` and
`current_user` are both `learnstack_platform`, ahead of the application role's arms,
which are unchanged character for character: a unit test compares them with the
definition the request storage migration installed. The
[account closure migration](#account-closure-storage) replaces the function again: it
keeps this arrow as it is, adds the closure's arrows to the same branch and changes the
application's INSERT arm in one pinned place. The branch admits an `UPDATE` and nothing
else, and only:

- the arrow `erasure: awaiting_privileged_step → completed` of an erasure whose origin
  is not `closure_fanout`, and the
  [closure's arrows](#the-request-guards-closure-arrows); every other arrow, status and
  kind is refused (`Data request transition refused.`);
- with every column but the status, `row_version`, `completed_at`, `result` and
  `last_refusal` unchanged as the statement presents them, `updated_at` and `updated_by`
  included, and `row_version` stepped by exactly one
  (`Data request immutable state refused.`); `last_refusal` changes on a closure's
  refusal record alone (`Data request refusal record refused.`);
- with `result` changed only in the audit log's four retained kinds,
  `audit_actor_reference`, `audit_entity_reference`, `audit_metadata_reference` and
  `unscoped_audit_rows`, so the tenant side's record stays as its participants wrote it
  (`Data request result refused.`). The operator writes the three final
  group counts and omits unscoped evidence from the ordinary receipt.
  The guard admits removal of a previous `unscoped_audit_rows` key.

The branch stamps `updated_at` from the database clock, never earlier than the row's
last stamp, `updated_by` as `UserId.SystemActor` and `completed_at` as that
`updated_at`, overriding whatever the statement set. Columns a trigger assigns need no
column grant, so the platform role's `UPDATE` grant is the four columns ADR-0107 § 8
lists and the closure's `last_refusal`. The role holds no `INSERT` or `DELETE`; the
application role cannot take the platform's arrow, and the platform role cannot take
one of the application's. The arrow refuses an erasure whose origin is
`closure_fanout`, which only a closure's Finalize completes (ADR-0107 § 7), under the
[closure's arrows](#the-request-guards-closure-arrows) the same branch carries.

### The artifact read

`learnstack_platform` holds `SELECT` of `id`, `tenant_id`, `request_id`, `status` and
`expires_at` on `data_export_artifacts`: what the inspection's expired-artifact list
filters, joins, orders and shows, with the group read from the joined request. No
subject, size, key version, truncation, actor or purge time is granted, because the
lifecycle CHECK makes `status IN ('available','expired')` the rows with no `purged_at`,
and nothing on `data_export_tickets` or `data_export_chunks`. Column privileges are read
from the attribute ACLs, as for every column-grant table.

### The inspection indexes

```sql
CREATE INDEX ix_data_subject_requests_operator_due ON public.data_subject_requests
    (status, (COALESCE(execute_at, created_at)), id)
    WHERE status IN ('scheduled','fulfilling','awaiting_privileged_step');
CREATE INDEX ix_data_export_artifacts_unpurged_expiry ON public.data_export_artifacts (expires_at, id)
    WHERE status IN ('available','expired');
```

Each request list filters one status and orders by when the request fell due, then by
its identifier; the artifact list orders by expiry. A keyset cursor seeks past the last
row. A test asks PostgreSQL for the plan of each statement the inspection runs, with and
without a cursor, and requires an ordered scan of its index with no sort. The migration
builds both without `CONCURRENTLY`, inside its transaction, as the earlier operator
indexes were.

### Proof

Real PostgreSQL as each role:

- `DataRequestStorageControlTests`: on erasures the application role created and moved
  through its own arrows, the platform role completing one through the arm and the
  stamps it writes, and each refused variant: a missing or doubled version step, a
  result that changes, drops or adds a tenant-side kind, every other arrow from the
  awaiting state, an application arrow on a scheduled erasure, a column outside the
  grant, a `DELETE` and a second completion; and the application role refused the
  platform's arrow and a result change.
- `DataRequestStorageTests`: the exact grant matrix of the four tables, the five
  artifact columns, and the platform role refused every other column, table and an
  export's arrow.
- `DataRequestOperatorOperationsTests`: the four lists and their order, the cursors, the
  entry row, the plans, and the completion's one transaction from the row's own subject,
  its result row, its repeat, its refusals, its failures, a lost commit and two
  concurrent completions.
- `PlatformAdminScopeTests`: the redaction bound to its operation, on the scope's own
  transaction and before the result row, faulting the scope when it fails, and refused
  without an executor.
- `PlatformOperatorHttpTests` and `PlatformAdminGateTests`: the routes, their statuses
  and contract, and the pair of permissions, each held alone.

## Account closure storage

**Derives from:** [ADR-0107 §§ 7 and
8](../decisions/0107-data-request-fulfillment-and-account-closure.md) and [ADR-0072
Amendment 8](../decisions/0072-application-owned-identity-bootstrap.md). A global
account closure moves a User Active to Closing and Closing to Closed on
`learnstack_platform` in the platform scope, and erases each participant group as the
application role. The Identity migration `20261123100000_admit_account_closure` carries
the grants, the trigger exception, the request guard's closure arrows and the User
status witness below. The forward migration `20261123120000_admit_closure_finalize` then
replaces the request guard so that Finalize's arrow also takes a closure of the subject
that was never begun, and grants the request's update stamp; and
`20261123130000_harden_closure_request_guard` replaces it once more, so that the
application role writes no closure but to cancel a scheduled one and asks the subject's
status only after the snapshot. All three are forward-only, and the head of the Identity
chain is pinned in `MigrationRollbackTests`. Every arrow reads its witnesses in SQL on
the connection that writes: the subject's User status, the request's own state and the
advisory fences that connection holds. None of them trusts a flag a caller passes.

### Closure eligibility for delayed work

[ADR-0111](../decisions/0111-closure-job-eligibility-and-erasure-receipts.md)
admits two Boolean Identity projections in `public`. Both are owned by
`learnstack_migration`, run as SECURITY DEFINER with `search_path=pg_catalog`
and qualified objects, have no PUBLIC execute and admit only
`learnstack_app` among runtime roles. Keep column privileges, existing
owner read policies and the trigger-only User witness unchanged.

| Function | Exact evidence | Commitment |
|---|---|---|
| `fn_identity_invitation_prepare_allowed(uuid,uuid,uuid)` | Pending invitation, current generation and delivery job, stored inviter | Read after the shared Tenant fence and invitation row lock in Prepare. On a positive result the caller checks the locked expiry against `clock_timestamp()` in the same statement. |
| `fn_identity_export_publish_allowed(uuid)` | Requested export and stored subject, either origin | Observe before collection. Decide again after exclusive User, shared Tenant and request locks, in that order. |

Require a writable READ COMMITTED transaction, exact tenant and nullable
organization, no widening or ambient subject selector. Check session
and owner. Derive the User from the scoped record. Active permits work.
Only confirmed Closing or Closed can refuse for inactivity. A stale row
requires the ordinary stale-work check. Unknown evidence for a current
record or a failed read aborts work. Read in a separate statement after
a wait. Begin's exclusive Tenant fences order Prepare and its exclusive
User fence orders publication. Hold neither across SMTP or collection.

### The closure's fences

A closure's fences are the subject's User key and the key of every tenant in which the
subject holds a Membership of any status, a Revoked tombstone included, each held
exclusively on the writing connection, with the canonical key of
[Lock, snapshot and adoption conditions](#lock-snapshot-and-adoption-conditions). Each
check below observes them with `fn_identity_lock_held` and acquires none. It reads the
participant tenants from `memberships` through `ix_memberships_user_id`, once per
distinct tenant. Memberships are never deleted and a new one needs the subject's
exclusive User key, so the participant set cannot change while that key is held.
Transaction-level keys end at the commit, so a second transaction takes them again.

**The acquirer.** One class takes them on the platform connection,
`PlatformIdentityFences` in the Identity infrastructure, through the platform scope's
statement facade and nothing else: first it refuses any transaction whose
`transaction_isolation` is not `read committed`, because the participant read must take
its snapshot after the User key is granted; then
`SELECT pg_catalog.set_config('lock_timeout', '3s', true)`, so every wait of the
transaction is bounded; then `pg_catalog.pg_advisory_xact_lock` of the subject's User
key; then the participant groups, read under that key in one grouped statement through
`ix_memberships_user_id` with the Memberships the subject holds in each, at most one
group past the closure's bound; then, only for a person within
[`ClosureLimits`](../../backend/src/LearnStack.SharedKernel/DataProtection/ClosureLimits.cs)
(256 participant groups and 256 Memberships in one participant tenant), the key of
every participant tenant and of the request's own tenant, ascending by key. A person
past the bounds takes no tenant key, and Begin refuses them with nothing written. It
takes no shared and no session-level key. A key not granted within three seconds fails
its statement with `55P03`, which abandons the scope, and the act answers the retryable
unavailable. It is not `IIdentityMutationLocks`, which fences one tenant inside a
tenant-announced application transaction; `IdentityPlatformFenceConventionTests` pins
it as the one platform acquirer and the order it takes the keys in.

**Fences per transaction.** The acquirer has two forms. `AcquireAsync` takes every key,
for a transaction that moves the User or a closure's request, which the checks below
admit only under all of them. `AcquireUserAsync` takes the User key alone and reads the
participants under it, for a transaction that moves neither. A closure's Begin runs
one transaction with every key. Its Finalize runs two platform transactions around the
identity provider's account deletion: the first, the redaction with its intent row,
holds the User key alone, so no participant tenant's identity writes wait for the
redaction while the User key keeps the participant set fixed; the second takes every
key before the User moves to Closed. Each transaction's keys end at its commit, so none
is held while the provider runs. `IdentityPlatformFenceConventionTests` pins the two
calls, their forms and their order; the second transaction's changes are refused
without its own keys.

**Finalize's reads.** Each reads the person's own rows by the person's indexes:
`AccountClosureOperatorOperations.ReadinessSql`, each participant group's newest erasure
of the person with whether it completed at or after the person's earliest Begin (the
first Begin moved the User to Closing, so a later closure's groups are the same ones)
and whether its frozen Memberships include every Membership the person holds in the
group, through `ix_data_subject_requests_subject_user_id` and `ix_memberships_user_id`;
`MembershipsSql`, every Membership of the person by tenant for the tenant passes,
through `ix_memberships_user_id`, bounded at what an admitted closure can hold
(`ClosureLimits.MaximumMemberships`, 65,536); and `OpenClosuresSql`, the person's other
open closures, locked, through `ix_data_subject_requests_subject_user_id` and bounded by
the group bound. The erasures the second transaction completes are locked by primary
key first, so one an erasure completion finished meanwhile is read as it committed and
left as it is. `AccountClosureFinalizeTests` asks PostgreSQL for the plans of these and
of the acquirer's grouped participant read over thousands of other people's rows in the
same groups. A begun closure's Begin moment is its own `updated_at`: the Begin arrow
stamps it from the database clock, and no arrow writes the row again until Finalize
completes it, because the application role writes no closure but to cancel a scheduled
one: a write that keeps it scheduled, a refusal code or a later stamp, is refused.

**The last-administrator read.** A closure's Begin judges each participant tenant that
allows ordinary work with `AccountClosureOperatorOperations.AdministratorStandingSql`:
the administrator predicate of the deferred complete-graph guard, with
`users.status = 'Active'`, which the application role's read cannot see, read under the
fences. `AccountClosureAdministratorParityTests` proves it answers as the guard over
Active, Suspended, Revoked and Closing administrators, an organization administrator, a
tenant-wide learner and a Role missing a kernel grant. Its index path is the current
`TenantAdmin` Role of each tenant (`ux_roles_current_builtin_scope`), its assignments
(`ix_membership_role_assignments_tenant_id_role_id`), and the Memberships, grants and
Users by their keys.

### The platform grants

`learnstack_platform` bypasses row security, so these column grants are its whole
bound; none is table-wide:

| Object | Granted to `learnstack_platform` |
|---|---|
| `users` | `SELECT` of `id`, `status`, `provider_subject` and `subject_key`; `UPDATE` of `status` and `provider_subject` |
| `memberships` | `SELECT` of `id`, `tenant_id`, `organization_id`, `user_id`, `status` and `deleted_at` |
| `membership_role_assignments` | `SELECT` of `tenant_id`, `membership_id` and `role_id` |
| `roles` | `SELECT` of `id`, `tenant_id`, `built_in_key`, `permission_scope`, `deleted_at` and `deleted_by` |
| `role_permission_grants` | `SELECT` of `tenant_id`, `role_id`, `permission_scope` and `permission_key` |
| `data_subject_requests` | `SELECT` of `updated_at`, a begun closure's Begin moment; `UPDATE` of `last_refusal`, beside the four columns of the [platform arm](#data-request-operator-storage) |
| `fn_identity_lock_held`, `fn_identity_contextual_lock_key` | `EXECUTE`; both read only the calling backend's own `pg_locks` rows |

`provider_subject` is what Finalize removes from the identity provider, and
`subject_key` is what its redaction selects the sentinel tenant's rows by
([ADR-0108](../decisions/0108-privileged-audit-redaction.md) § 4). The assignment,
Role and grant columns are exactly those the administrator predicate of
`fn_identity_complete_graph_guard` reads, so a participant tenant's last-administrator
judgment runs on the platform connection, for any tenant, with no announcement. The
predicate's `member.deleted_by IS NULL` is neither granted nor needed:
`ck_memberships_lifecycle` makes both deletion columns NULL for every Active
Membership. Nothing of `membership_profiles` or `identity_authority` is granted.

### The `users` trigger exception

`fn_identity_user_immutable` still backs `tg_users_no_update`, `tg_users_no_delete`
and `tg_users_no_truncate`. A `DELETE`, a `TRUNCATE` and every `UPDATE` whose
`session_user` and `current_user` are not both `learnstack_platform` stay refused
(`Identity bindings have no admitted update or removal owner.`), the migration
owner's included. The platform session's `UPDATE` passes only when all of these hold,
each refused with its own `23514` message:

- no column but `status` and `provider_subject` differs
  (`User closure column refused.`);
- the transition is Active to Closing with `provider_subject` unchanged, or Closing to
  Closed with `provider_subject` NULL; Closing never returns to Active and Closed never
  changes (`User closure transition refused.`);
- the subject's User key is held exclusively (`User closure fence refused.`);
- the subject holds a Membership (`User closure participant refused.`): a person with
  no Membership files no closure, and Phase 11 owns theirs
  ([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md)
  § 10);
- every participant tenant's key is held exclusively
  (`User closure tenant fence refused.`);
- [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md)
  requires a closure of this User. Begin needs a `scheduled` row due by
  `clock_timestamp()`. Finalize needs a `fulfilling` row, even when it
  completes additional scheduled siblings. Update the User before the
  witnessing request in the same transaction. The trigger refuses a
  missing witness with `User closure request witness refused.`.

The function then stamps `row_version` one higher, `updated_at` from the database
clock, never earlier than the row's last stamp, and `updated_by` as
`UserId.SystemActor`, so the column grant stays at the two columns. The `users` policy
and the application role's grants are unchanged. Its body reads rows through existence
tests only, as the function census of the first Identity migration requires.

### The request guard's closure arrows

The platform arm of `fn_identity_data_request_guard` carries four arrows beside the
erasure completion of [Data-request operator storage](#data-request-operator-storage),
under that arm's common rules: an `UPDATE` only, every column outside the arrow as the
statement presents it, the version stepped by one, `last_refusal` changed on the
refusal record alone, and the update stamps and, on a completion, `completed_at`
written by the guard.

| Arrow | Admitted only when | `result` |
|---|---|---|
| Closure `scheduled → scheduled`, the refusal record | the new `last_refusal` is `blocked_window`, `blocked_hold` or `blocked_last_administrator` and differs from the standing one; `completed_at` unchanged | unchanged |
| Closure `scheduled → fulfilling`, Begin | `clock_timestamp()` is at or past `execute_at`; the subject is Closing; the User key, the request's tenant key and every participant tenant key are held exclusively; `completed_at` unchanged | unchanged |
| Closure `fulfilling → completed` or `scheduled → completed`, Finalize | the subject is Closed; the fences of Begin | changes only in the four audit kinds and `unserved_group` |
| Erasure of origin `closure_fanout`, `awaiting_privileged_step → completed` | the subject is Closing or Closed; the User key and the request's tenant key are held exclusively | changes only in the four audit kinds |

A refusal record is set or replaced, never cleared: a Begin that succeeds later moves
the request on, and recording the standing code again, which the aggregate treats as
no change, is refused. The new refusals are `Data request refusal record refused.`,
`Data request closure window refused.`, `Data request closure subject refused.`,
`Data request closure user fence refused.` and
`Data request closure tenant fence refused.`. Begin reads the subject Closing, so it
follows the User's move in its transaction; Finalize reads it Closed, so it follows
the move to Closed. Finalize's arrow takes a closure from `scheduled` too: a person may
hold an open closure in each group, and once the subject is Closed none of them can be
begun, so Finalize completes every one of them with the one it finalizes, under the
same witnesses, and none stays open behind a closed account. Every other arrow, kind,
origin and status stays refused. The
application role's arrows include none of these four, and its `UPDATE` arm refuses
every closure update except cancellation of a scheduled request
(`Data request transition refused.`). Only the platform arm records a
refusal on a scheduled closure or advances a fulfilling closure.

### The User status witness

The application's INSERT arm admits one request born `fulfilling`: a closure's fan-out
erasure, of kind `erasure` and origin `closure_fanout`, with no `execute_at`, no
requester and the system actor as `created_by`. Every other origin, a closure and an
export are still born `scheduled` or `requested`, and a fan-out is born nothing else
(`Data request initial state refused.`). After its existing tenant fence and exclusive
User fence, and after its exact snapshot check, so a refused snapshot is answered
before any status is asked, the arm then admits every request only
for a subject in the one status its origin allows: Closing for a closure's fan-out,
Active for every export, erasure and closure of the person or an administrator
(`Data request subject is not admitted.`). The status is read under the User fence, so
a filing admitted while the person was Active whose transaction reaches the fence only
after a Begin or a Finalize committed inserts nothing: no closure stays `scheduled`
behind a closed account, and no administrator files for a person whose account is
closing. No request of any origin can be filed for a Closed subject.
Previously filed requests can remain, including an unserved group's
export pending its locked cancellation when service resumes.

The application role cannot read another person's `users` row, so the arm asks
`public.fn_identity_user_status(target uuid)`, which returns `text`: a `plpgsql`
`VOLATILE` definer owned by the NOBYPASSRLS `learnstack_migration`, with a fixed
`search_path=pg_catalog`, `REVOKE ALL FROM PUBLIC` and `EXECUTE` to `learnstack_app`
only. It reads `users` through the table's owner arm and returns the subject's status
and nothing else, or NULL for no such User, outside a trigger, or unless the calling
backend holds the subject's User key exclusively, so inside the guard it reads only the
status of the subject the writing transaction fences. The confinement is the guard's,
not the caller's: a session that takes the key, which any application session may, and
fires a trigger of its own can read that one closed status, as
`fn_identity_admin_admission_state` already reads an administrator's.

### The delayed mirror's subject status

A delayed delivery refuses a person whose User is no longer Active, as intake does
([ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) §§ 7 and
9). The tenant mirror of a provider fact reads its retained target on the application
role, which cannot read the affected person's `users` row, so the Identity migration
`20261123110000_refuse_closing_provider_event_delivery` adds
`public.fn_identity_provider_event_subject_status(target uuid)`, which returns `text`: a
`plpgsql` `VOLATILE STRICT` definer owned by the NOBYPASSRLS `learnstack_migration`,
with a fixed `search_path=pg_catalog`, `REVOKE ALL FROM PUBLIC` and `EXECUTE` to
`learnstack_app` only. It answers for one target only: one of the tenant the transaction
announced (`app.tenant_id`), already enqueued, whose affected person it names. It then
takes that person's User key shared, transaction-scoped, as intake's
`fn_identity_provider_event_accept` does, and returns the person's status and nothing
else, or NULL for any other target. The shared key orders the read against a closure's
Begin and Finalize, which hold the key exclusively: a delivery that read Active commits
before the User leaves Active, so its row is one Finalize's redaction selects, and a
delivery that waited reads the status they committed. It is the only key the delivery
takes, so it orders no cycle; the delivery's five-second command budget bounds the wait.
The fact reader selects it with the target in one statement through the target's primary
key and the `users` primary key; the Audit subscriber withholds the observation of a
person it does not report Active, so the delivery completes with its inbox row and no
audit row.


### Proof

Real PostgreSQL as each role, in `AccountClosureStorageTests`, each case on its own
disposable copy of the seeded schema:

- the trigger exception admitted with the User key and every participant tenant key,
  a Revoked tombstone's tenant included, and the stamps it writes; refused with each
  key removed alone or held shared, for every other transition, for a third column
  under a widened grant, for the application role and the migration owner holding
  every fence, for a superuser session switched to the platform role, for `DELETE` and
  `TRUNCATE` under widened grants, and for a subject with no Membership;
- Begin, the refusal record, Finalize from `fulfilling` and from `scheduled`, and the
  fan-out completion admitted with their exact witnesses and refused with each removed
  alone: a missing or shared fence, a
  subject in the wrong state, a closure still in its window, a result changing a kind
  outside its arrow, a column outside the grant, a missing version step, a refusal
  record cleared or repeated, and `INSERT` and `DELETE` under a widened grant; the
  application role refused every closure arrow;
- the fan-out born `fulfilling` for a Closing subject in a tenant-wide and an
  organization group, and refused for an Active and a Closed one, without either
  fence, outside its closed values, and for every other origin and status; every kind
  and origin the CHECKs admit filed for an Active subject and refused for a Closing
  and a Closed one, the fan-out the other way round for Active and Closing; a filing
  that waited on the User fence behind a committing Begin refused; the witness
  function's answers inside and outside a trigger, and its ACL;
- the platform grants read from the attribute ACLs, the participant read and its index,
  and the last-administrator predicate answering on the platform connection as on the
  announced application connection.
- the delayed mirror's refusal through an actual replay, in
  `DataErasureReplayFloorTests`: a delivery dead-lettered while the person was Active
  and replayed after the User became Closing, and again Closed, runs the handler, which
  writes no audit row, fails nothing and advances the replay count once, and the subject
  status definer is in the definer census; and again after the person's real Begin,
  fan-out, erasure jobs and Finalize;
- Finalize itself, in `AccountClosureFinalizeTests` and `AccountClosureEndToEndTests`:
  the User moved to Closed with the raw subject removed only under the second
  transaction's own keys, every participant erasure and every open closure completed,
  and the readiness, the plans and the races above; and `DataRequestStorageLiteralTests`
  pins that the Finalize migration's guard is the earlier guard but for the one arrow
  condition.

`DataRequestStorageLiteralTests` pins the guard's application arms to the request
storage migration's text but for the INSERT arm's one block, and the definer and
function censuses are in `GlobalIdentitySchemaTests`.
