# Data export

Operating the subject data export of
[ADR-0107 § 4](../decisions/0107-data-request-fulfillment-and-account-closure.md): its
key ring, a lost or exposed key, a request that never finishes, an artifact whose purge
died, deployments, capacity, and the memory of the processes that handle it. The
request, artifact and download model is in the
[Identity module](../modules/identity/README.md); the settings are in
[Identity providers § Configuration surface](../modules/identity/providers.md#configuration-surface-and-source-bindings).

## What it needs

- `DataExport:KeyRing` (environment `DataExport__KeyRing`), a secret resolved through
  `ISecretProvider`:
  `{ "active": "<label>", "keys": { "<label>": "<base64 of 32 bytes>" } }` with one to
  four distinct keys. Labels are 1 to 32 characters of `A-Z a-z 0-9 _ -`.
- `DataExport:MaxBytes` (optional), the bundle ceiling in bytes, 1 MiB to 64 MiB, 16 MiB
  when absent.
- `DataExport:AuditWitnessKey` (environment `DataExport__AuditWitnessKey`), the
  [self-export signing key](#provision-the-audit-witness-key).

The API refuses to start when the ring is absent or malformed. The refusal names the
setting and never its value; supply the setting and restart. A secret provider that
fails to answer is reported as its own failure, not as a bad ring. A missing ring is not
replaced with a generated key.

Each API host reads these settings once at startup. Restart every host after changing
configuration.

## Provision the Audit witness key

[ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md)
binds an Audit read to one live self-export attempt. The API signs each page
with a deployment-specific HMAC key. PostgreSQL verifies it inside the job's
transaction.

1. Have the database administrator apply the
   [PostgreSQL bootstrap scripts](../../infra/compose/README.md#audit-export-bootstrap)
   in order, including `03-audit-export.sql` on existing volumes. Apply the
   [diagnostic privacy settings](../standards/05-database.md#database-diagnostic-privacy-qualification)
   before deployment. Compose sets them for both development and CI.
   Plan a maintenance window for `index_subject_export_projection`.
   PostgreSQL rewrites `audit_log` to materialize the creation key for
   existing rows and builds two indexes. Account for the table lock, free
   disk and WAL. Run Audit before Identity using the shipped migration
   order. Confirm both subject indexes and the stored generated column
   before enabling workers. Once the projection is installed, recovery
   requires a coordinated forward migration.
2. Generate 32 random bytes once and store their canonical padded base64
   encoding in the deployment secret store. Keep this key independent of
   every encryption key. For local development, [first creation](../modules/identity/providers.md#configuration-surface-and-source-bindings)
   provisions separate signing and encryption keys. Add the key explicitly to an existing
   private root file (mode `0600`) and retain it across runs. When the ring
   is available, `make migrate`, `make seed`, `make demo` and `make public-api`
   check the witness against active and retained export and invitation keys
   before use. The local checks reject duplicate key material across rings.
   With the default local `.env`, these checks include the optional private
   `frontend/apps/web/.env.local` projection. Repeated settings must agree
   across both files and the process environment. An explicitly selected
   deployment file or complete ambient migration uses no local projection.
   The migration child never receives the ring. If the encryption ring is in
   separate custody, have its owner verify key separation privately before
   running migrations. A first installation persists the witness key in
   PostgreSQL before any API startup check can refuse reuse.
3. Supply `DataExport__AuditWitnessKey` with the
   [migration connection and authority pair](../modules/identity/README.md#global-implementation-and-deployment)
   from one source. Run `make migrate` without putting secrets on the command
   line. After all schema changes succeed, the deployment child checks the
   actual migration role and server logging settings. It installs or verifies
   version 1 in `audit_export_private.signing_keys` in the same transaction as
   the authority registration. A mismatch rolls back that transaction.
   Schema-only migration leaves both registrations untouched.
4. Give every API host the same value through `ISecretProvider`. Startup refuses
   a missing or malformed witness key or one reused from the encryption ring.
   A valid but different key fails verification on self export. Stop rollout on a mismatch, restore
   the original secret from protected custody, rerun `make migrate` and restart
   affected hosts. Never overwrite the row or substitute a new key on a rerun.

The encryption ring rotation below leaves the signing key unchanged. Only
version 1 is supported. If the signing key is lost or exposed, stop self-export
processing and escalate for coordinated database and API recovery. Keep key
material and signed parameters out of logs, traces, support archives and export
bundles. Exclude signing-key rows from logical exports. Protect physical backups
and WAL as secrets because they can contain the private table.

## What the person sees

The person files and downloads on `/account/data`
([Frontend Architecture § Subject data requests](../standards/07-frontend-architecture.md#subject-data-requests)):
through a live session for that session's group, or through the retained entry for any
group where they hold or held a Membership, of any status. Each request shows its status
and next step. An available export shows its expiry, size, counts for collections
shortened by a byte cap, and buttons to download or delete the file.

The download is one `data-export.json` file. Direct the person to
`sections.audit.audit_scope[0]` for coverage. In version 2 a personal request
can include the person's activity across the institution and limited details of
account creation and attempts. Other sections stay in the selected group,
including invitations the person sent or accepted. An administrator-filed
export stays in the group throughout. Version 1 files keep their original scope.

In version 2 check `complete` and, if false, `truncated.reason` in that scope
record. For `section_bytes`, the person sees the included and total counts.
For `membership_limit`, all activity records are omitted and no total is
available. A receipt without a count therefore cannot confirm complete coverage.

The BFF relays up to eight stored chunks per read. See
[Frontend Architecture](../standards/07-frontend-architecture.md#subject-data-requests)
for failure recovery and [Capacity](#capacity) for the request budget.
If a transfer fails after it starts, restart from the beginning. A temporary
partial file may remain on the device. Reauthentication starts a new owner.
It cannot resume a previous attachment or consume one of its tickets.

## What an administrator sees

A holder of `identity.membership.admin` sees the requests of their context's group on
`/studio/data-requests` and on each member's page, and files an export from the member's
page, which exists for an Active or Suspended Membership
([Frontend Architecture § Subject data requests](../standards/07-frontend-architecture.md#subject-data-requests)).
The administrator sees the status, the dates, who filed it and, once it completes, the
file's size and when it stops being available to the person; never the file. The page
says that the file reaches only the person, on their own data page. The form is not
offered while the member's list shows an export in progress or a file still available to
the person, and the API refuses it then anyway: an export in progress as
`request_already_active`, and an available file as `subject_export_available`, because a
new export would delete the person's file, so wait until it expires or is deleted. Only
the administrator who filed an export can cancel it before it starts or delete its file.
For an export the person or another administrator filed, the page says who may cancel it
while it still can be cancelled, and offers no way to delete its file.

## Signals

| Signal | Meaning |
|---|---|
| Start refused: `the setting DataExport:KeyRing (environment DataExport__KeyRing) is absent or malformed` | The host has no usable ring. |
| Critical log `DataExportChunkCustodyRefused` (event 3193) with tenant, artifact, chunk index and key label | A stored chunk could not be opened: its key left the ring, or the ciphertext was altered. The subject saw `404 not_found`. Logged critical the first time an artifact is refused under a key label in the process; every repeat (the other chunks, retries) is the same event at warning. One download repeats it for the same chunk: the BFF resumes twice on a refused chunk, and with an altered chunk both resumes reach it again. A restart reports it critical again. |
| `409 data_export_unavailable` on a mint for an available file | The key has left the ring or the file exhausted its lifetime ticket allowance. Request a new export. |
| `409 data_export_ticket_limit` on a ticket mint | The binding holds three open tickets. Wait for consumption or expiry (up to fifteen minutes). A failed download can have used the initial ticket and both retries. See [Identity](../modules/identity/README.md) for limits. |
| `learnstack_data_export_total{outcome}` | Export job outcomes include `completed`, `blocked_hold`, `cancelled`, `failed_too_large`, `noop` and `failed`. `blocked_hold` and `cancelled` (confirmed account closure before publication) end this request without replacing a previous file. A steady `failed` rate means attempts keep rolling back. See [A stuck or dead export request](#a-stuck-or-dead-export-request). |
| `learnstack_data_export_duration_seconds{outcome}`, `learnstack_data_export_bundle_bytes` | Run time and stored bundle size. Bundles near `DataExport:MaxBytes` precede `failed_too_large`. |
| `learnstack_data_export_truncations_total` | Collections stored bundles state as truncated at their cap. Not an error; a rising rate means more people reach a section cap. |
| `learnstack_data_export_purges_total{outcome}` | Purge job runs: `purged`, `noop`, `not_due`, `failed`. Alert on any sustained `failed`: expired ciphertext is staying in storage. `not_due` is a purge that ran before the database clock reached the expiry; the runtime retries it. |
| `learnstack_data_export_downloads_total{operation,outcome}` | Ticket mints (`mint`) and chunk reads (`chunk`) by `served`, `refused`, `limit`, `custody_failed`. Page on any `custody_failed`: a key left the ring too early or ciphertext was altered (a chunk read racing a revocation or the expiry can also land here once). The BFF resumes a download twice on a refused chunk, so one download over an altered chunk counts three `chunk` `custody_failed`, and the person's next attempt within 15 minutes counts `mint` `limit` (its three tickets are still open); a lost key counts one `chunk` `custody_failed`, then a `mint` `custody_failed` for the refused renewal. A `limit` that follows `custody_failed` is that; otherwise a sustained `limit` rate from few artifacts suggests a client retry loop. |
| A request shown `requested` long after it was filed | The export job keeps failing and rolling back, or it stopped; see below. |
| An artifact past `expires_at` still `available` or `expired` | Its purge job died; see below. |

Every one of these names identifiers only. A key, a ticket, a digest or bundle content
in a log or an error-tracker event is itself an incident. The counters are recorded
inside the operation's transaction: a commit that then fails is counted by the job
runtime (`learnstack_job_failed_total`) or, for a download, answered `503`.

## Capacity

Each API host runs the background-job runtime with one transactional worker, which runs
every export and every purge that host claims, one after the other, together with every
other job on the transactional queue. There is no per-tenant cap: one tenant filing
many exports delays the others' on that host. An export holds no Identity fence while it
builds its bundle and takes the shared tenant fence only for its writes, so it does not
hold up administration in its tenant; it does hold its worker for up to the job
runtime's stage budget. Add API hosts to add export throughput.

Each native read carries up to eight 128 KiB chunks in a single API
call. A 16 MiB file needs 16 reads and a 64 MiB file needs 64. Add
one call per ticket mint, plus any retries, discovery and page requests.
The shared limits remain 60 requests per minute per visitor and 600
per physical peer. Older single-chunk clients spend one permit per chunk.
See [Frontend Architecture](../standards/07-frontend-architecture.md#subject-data-requests)
for backpressure and retry behavior.

- A maximum file crosses at least one visitor budget window. A quiet
  client can finish inside the five-minute entry if throughput permits.
  Shared traffic, a slow link or a shorter credential lifetime can
  still interrupt it. Sign in and start a new download promptly.
- People behind one address share one visitor budget, and every person on a BFF node
  shares its peer budget: about ten concurrent large downloads on one node spend it,
  and the node's other requests get `429` for the rest of that minute.
- A paused download sends no byte for up to a minute. An ingress or proxy idle timeout
  shorter than about 70 seconds cuts it as a failed download.
- A budget of its own for chunk reads is not a setting:
  [ADR-0064](../decisions/0064-tenant-api-authentication-boundary.md) requires an
  explicit decision for a different authenticated ingress policy, and
  [Phase 11](../roadmap/phase-11-production-hardening.md) owns distributed capacity.

## Deploying

Apply Identity through `20261212160000_order_delayed_jobs_with_closure`
before starting new workers. Follow the [account closure rollout](account-closure.md)
to drain older workers and retain the forward migration on rollback.
The job keys stayed at v1. Registration alone cannot establish the check
that prevents publication after closure begins.

Every API host must run a build that registers the export and purge definitions
(`identity.data_export_*`) before anyone files an export. An older host that claims one
of those jobs does not know its definition, treats it as an invalid envelope and ends
it terminal (`invalid_envelope`); the receipt then shows `failed` (`execution_failed`)
and the subject files again. Finish a rolling deployment of the build that adds them
before the data request API is reachable.

## Rotating the key

Rotation is a two-phase rollout, because every host must open what any other host
sealed:

1. **Add.** Add the new key under a new label to the ring of every API host, keeping the
   old key active. Roll every host. Until each host has restarted, a chunk sealed
   elsewhere under the new key would not open on it, which is why the new key is not
   active yet.
2. **Switch.** Once every host runs the two-key ring, make the new label `active` and
   roll every host again. New artifacts are sealed under it; older ones still open under
   the old key.
3. **Retire.** Remove the old key seven days after the last host switched: an artifact
   is readable for seven days, so by then every artifact sealed under the old key has
   expired. That wait is the rule. A check confirms it before the key goes; it reads the
   label column only, never `data_export_chunks`. Row level security is forced on the
   artifact table and `learnstack_platform` may read only the five metadata columns the
   operator inspection lists, not the key label, so a database administrator runs the
   check as the application role (`learnstack_app`) in each tenant's own announced
   context (`app.tenant_id`, and `app.scope = 'tenant'` to see its organizations' rows):

   ```sql
   SELECT count(*) FROM public.data_export_artifacts
   WHERE key_version = '<old label>' AND status = 'available' AND expires_at > now();
   ```

   Zero in every tenant means the key can go. A non-zero count after seven days means a
   host switched late; wait until those artifacts expire.

The ring holds at most four keys, so a rotation never needs more than two at once.

## A lost key

A key that is gone cannot be recovered, and nothing sealed under it can be read again.
The artifacts are not repaired; the subject files a new export.

- Ticket mints for those artifacts answer `409 data_export_unavailable`, and any chunk
  read in flight answers `404 not_found` with the custody log above.
- Revocation does not need the key: the subject or the requesting administrator revokes
  the artifact (`POST .../artifact/revocations` with the artifact's version), which
  deletes its chunks. A new export by the subject also revokes their previous artifact
  in that group before it stores its own. An administrator's export is refused while the
  subject's artifact is still readable, and an artifact whose key is lost still counts
  as readable until it is revoked or expires: the subject revokes it, or files
  themselves.
- Put a new key in the ring as above. Then tell the affected subjects to file a new
  export; the old requests stay `completed` as receipts.

## An exposed key

A key that leaked (a dump, a misplaced secret, a compromised host) exposes every chunk
sealed under it to whoever also holds the ciphertext.

1. **Stop serving it.** Put a fresh key in the ring as `active` and remove the exposed
   one, on every host at once, without the seven-day wait. From then on no ticket is
   minted and no chunk is opened for an artifact sealed under it; each answers as a lost
   key (above), and the subjects file new exports. Until every host has restarted, a
   host on the old ring also cannot open what a restarted host sealed under the fresh
   key; that is the price of not waiting.
2. **Let the ciphertext go.** The expiry purge needs no key: each artifact's chunks are
   deleted within seven days of its creation, or at once when the subject revokes it.
   An operator act that revokes every artifact sealed under one label does not exist in
   this step;
   [Phase 11](../roadmap/phase-11-production-hardening.md) owns it, triggered by the
   first key-exposure drill. Until then, do not write those rows by hand: an UPDATE or
   DELETE outside the API writes no audit row.
3. **Backups.** Revocation and purge do not reach WAL archives or backups; the chunks in
   them stay readable to anyone holding both a backup and the key until those backups
   age out. Rotate on a fixed schedule whose interval is no longer than the backup
   retention, and destroy every stored copy of a retired key, so one key's exposure
   reaches only the artifacts of one rotation interval.
4. **Database access.** Reading the artifact tables is an exceptional, recorded act; the
   checks in this runbook read metadata columns and never the `ciphertext` column. A
   dump or copy of `data_export_chunks` or `data_export_artifacts` is personal data:
   handle it as the dumps below.

## A stuck or dead export request

The job checks eligibility and holds before collection. It collects the
bundle and counts with no business fence held. It takes the exclusive
User fence, shared Tenant fence and request lock in that order, then
rechecks before publication. Only a completed export stores a file.
A confirmed inactive subject ends a pending request as `cancelled`. A
hold ends it as `blocked` and the size limit can end it as `failed`.
A retryable failure rolls the attempt back. The runtime allows six
attempts, the last over an hour after the first. The request row has
no job identity. The job carries the request ID in its parameters.

- While the job is retrying, the receipt shows `requested`. The quarantined-jobs
  inspection of [Operator recovery](operator-recovery.md) lists only jobs in the
  `quarantined` phase: it does not show a job that is still retrying, nor one that ran
  out of attempts (`terminal_pending`, then `terminal_reason = 'retry_exhausted'`). It
  inspects and does not requeue.
- To see the others, a database administrator holding the `learnstack_platform`
  credential reads the job table directly. That role's column grant on `background_jobs`
  covers the metadata below but not `parameters`, so a job is matched to its request by
  tenant, group and time, not by request identifier: the job is created on the
  transaction that files the request, so its `created_at` (database clock) is within
  minutes of the request's (API clock).

  ```sql
  -- as learnstack_platform
  SELECT id, organization_id, definition_key, phase, normal_attempts, last_error,
         quarantine_reason, terminal_reason, dead_lettered_at, created_at
  FROM background_jobs
  WHERE tenant_id = '<tenant>'
    AND definition_key IN ('identity.data_export_tenant.v1',
                           'identity.data_export_organization.v1')
    AND created_at BETWEEN '<request created_at>'::timestamptz - interval '10 minutes'
                       AND '<request created_at>'::timestamptz + interval '10 minutes'
  ORDER BY created_at;
  ```

  `last_error` is a closed code, never exception text: `dependency_unavailable` for a
  database failure in a participant or a store, or a fence not granted in time, and
  `unexpected_fault` for anything unexplained. The exception's type is in the API's
  warning log, event 7504, under the request identifier.
- Once the job is quarantined, dead-lettered or terminal, the receipt already shows
  `failed` (`execution_failed`) without any write, while the stored row still reads
  `requested`. The next creation by the subject or an administrator stores the request
  `failed` under its fences before it judges the one-active rule, so the slot is free.
  No operator write is needed to unblock the person.
- A request that is stuck `requested` with a live job can be cancelled by its subject,
  or by the administrator who filed it, and filed again. A cancellation that lands while
  the job is building its bundle wins: the job finds the request cancelled under the
  fence, stores nothing and completes as a recorded no-op.
- A request `failed` with `export_too_large` means the bundle passed
  `DataExport:MaxBytes`. Raising the ceiling (at most 64 MiB, on every host, by restart)
  lets a new request succeed; the failed one stays.

## A download that lost its last chunk

[ADR-0111](../decisions/0111-closure-job-eligibility-and-erasure-receipts.md)
keeps the relay in order. While the ticket is still usable, the server
allows a repeated or different valid index or range. Access remains
bound to the current caller. If closure Begin commits before publication,
the current export is cancelled, including an administrator's request.
A previous artifact follows the existing withdrawal path.

Serving the final chunk consumes the ticket on the same transaction. A client that
never received that response (a dropped connection) finds the ticket consumed: it mints
a new ticket and reads the final index again. Each such mint counts against the ticket
bounds.

## An expired artifact whose purge died

Expiry is a time check: an artifact past `expires_at` is unreadable whether or not its
purge ran, so nothing is disclosed. Its chunks still occupy storage until something
purges them. There is no operator purge in this step and no sweeper: the automated
retention sweep is Phase 11's (ADR-0107 § 6).

- The operator's data-request inspection lists them across every tenant, oldest expiry
  first: `state=expired_artifact` in [Data erasure § Inspect](data-erasure.md#inspect),
  under `platform.data_request.read`. Within one tenant, a database administrator finds
  them by `status IN ('available','expired') AND expires_at <= now()` as the application
  role in its context, as above.
- The purge job is retried by the runtime. A quarantined purge job is not requeued by
  [Operator recovery](operator-recovery.md), which only inspects jobs; escalate it with
  that inspection as evidence.
- A new export by the same subject in the same group, filed by the subject or, since an
  expired artifact is not readable, by an administrator, withdraws the earlier artifact
  before it stores its own; for one past its expiry that withdrawal is the purge, so the
  chunks go.
- Do not delete chunk rows by hand: the guards refuse every role but the application's,
  and the chunks of an `available` artifact are never deleted piecemeal.

## Process and crash dumps

The API processes hold decrypted export chunks, request bodies with download tickets,
the export key ring, Audit witness key and session material in memory. Clearing
buffers is best effort. Managed strings, serializer internals and the runtime keep copies.

- Do not collect process dumps or crash dumps from production by default.
- A dump that is taken is personal data and a secret: store it access-controlled, never
  attach it to a ticket or share it outside the incident, and delete it when the
  incident closes.
- A dump taken from a host with the export key ring is a key exposure: follow
  [An exposed key](#an-exposed-key).
