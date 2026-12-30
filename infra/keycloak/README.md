# Keycloak — Two-Realm Identity (Dev)

The pinned development provider is Keycloak 26.7.5. Two realms remain isolated
under [ADR-0004](../../docs/decisions/0004-authentication-strategy.md) and
[ADR-0019](../../docs/decisions/0019-learnstack-hub.md).
[ADR-0067](../../docs/decisions/0067-development-tenant-access-token-issuance.md)
decides development issuance;
[Security 11](../../docs/standards/11-security.md#authentication) owns its ongoing
rule. The
[P02b-6 accepted package](../../docs/roadmap/phase-02b-delivery-log.md#p02b-6-decision-package-2026-10-20)
retains the earlier approval and owns safe warm-realm convergence.
Authentication grants no application membership or permission; Phase 03 owns
those records.

## Development authentication events

[ADR-0070](../../docs/decisions/0070-owned-tenant-bff-sessions.md) authorizes
development tenant-realm user-event storage. The export retains the pinned
default-saved selection and adds refresh success/error events. The reconciler
unions the current effective selection with login/logout, reset, credential/MFA,
lockout and code/refresh success/error types, preserving listeners and admin-event
policy. [ADR-0097](../../docs/decisions/0097-retained-provider-events-and-tenant-audit-mirror.md)
selects the twenty mirrored kinds; code/refresh remains provider-only history.

Fresh/default-empty retention is seven days. A warm disabled/default-zero store
(the pinned API omits zero expiration) needs a bounded empty-history read first.
Existing finite retention of at least seven days is preserved. Shorter,
indefinite or ambiguous custom policy refuses with `plan/event_policy_conflict`
before even profile preparation. Resolve policy explicitly; never delete history
to bypass the guard. Separate readback and a zero-write rerun qualify convergence.

Stored events contain personal identity/address details and stay in the provider
database, not raw CI artifacts. This affects all tenant-realm users, including
account-console. Hub/admin-event policy is unchanged. Local BFF expiry/outage
logout are not durable provider events. The retained-event mirror below handles
only actually stored provider facts. Phase 11 owns production retention/security/
capacity qualification.
This configuration does not activate browser sign-in by itself.
The native web process requires the separate explicit BFF opt-in documented in
[web setup](../../frontend/apps/web/README.md#optional-tenant-sign-in).

## Retained-event reader and recovery

The selected private environment must add an independent
`IdentityEvents__ClientSecret` (16–4096 characters, nonblank). Realm reconciliation
creates `learnstack-event-reader`, a confidential service account with no browser,
password or full-scope flow, no inherited client scopes and only the
`realm-management/view-events` role/scope binding. The pinned provider's automatic
`service_account` scope, newly-created default realm-role assignment and automatic
default-group memberships are removed from this client only. A separate local
mapper emits only its admitted event role. An existing secret mismatch or excess role/scope/mapper refuses; no silent rotation
or deletion of an existing account's permissions is performed.

Configure the API independently:

- `ConnectionStrings__IdentityIngress`: the same application database, using only
  `learnstack_identity_ingress` and its independently provisioned password.
- `IdentityEvents__RealmId`: the actual immutable `id` from the authenticated
  `GET /admin/realms/learnstack` representation, not the display name guessed from
  the URL. Inspect only this field through the deployment's admin workflow; do not
  retain the full administrative response as an artifact.
- `IdentityEvents__ClientSecret`: the retained reader secret. It never belongs in
  a browser, BFF client source, public renderer or Seeder environment.
- The installed `Identity__AuthorityId` and canonical
  `Authentication__Tenant__Issuer` must match. HTTPS is mandatory except explicitly
  local Development loopback HTTP. Redirects and ambient proxy credentials refuse.

The API reads a fresh client-credentials token for every bounded source read.
Rotating or disabling this client therefore affects subsequent reads; no in-flight
revocation guarantee is claimed. Rotate the provider credential and private API
secret together through the admin/secret-store workflow. Never substitute a BFF,
demo, master or broader admin credential to restore ingestion.

The private `identity-provider-mirror` health check reports unqualified activation,
stale/incomplete traversal and unresolved retention risk independently of public
`/healthz` liveness. Source failures log only closed diagnostics. An unreadable page
is halved to a singleton; its minimized interval/offset problem is persisted before
other positions continue. Overflow facts keep no partial targets or ACK. Fair
retries and the retained cursor survive restart; an unresolved source expiry leaves
a permanent historical-gap signal. Offset/equal-time movement still prevents a
gap-free capture guarantee.
Unreadable positional problems remain open even if a later retry is empty or
readable: the source offset can now identify a different event. Readable retry
facts are accepted independently; do not clear the original problem to silence
health. Expiry preserves its irrecoverable historical-gap signal.

If setup fails after dispatch, inspect this exact client's current secret, scopes,
service-account roles and local mapper with the deployment administrator before
an explicit rerun. Pre-existing broader/conflicting state needs an explicit admin
repair; deleting retained event history, ledger rows or immutable targets is not a
repair. Policies longer than thirty days are preserved by reconciliation but block
mirror activation until the operator explicitly resolves the approved 7–30 day
mirror policy. Global ledgers retire after 32 days; tenant replay/Audit copies keep
their independent retention dependencies under Phase 11.

After initial qualification, a source outage does not stop publication of already
accepted targets. A failed claimed target retains its lease/retry identity while
other eligible targets continue. Production failure leaves a conservative process
health fault: inspect the retained claim/outbox state and requalify by restarting
the corrected process. Restart never clears the database's historical-gap marker.
Before initial source/policy qualification, mirror activation remains blocked.

### Operator inspection and recovery

The deployment's authorized database administrator owns inspection through the
existing provisioning console, using its already-authorized superuser/BYPASSRLS
login. Do not use the migration, application or ingress login: FORCE RLS can hide
Memberships from those sessions and falsely report no eligible tenants. No new
role or grant is introduced. The API and event-reader receive no repair endpoint.
Obtain access through the
deployment's secret-management workflow; never paste a connection string or raw
provider response into a ticket. Record only the private problem key, closed
reason, interval/offset, counts and the intervention/outcome. These locators are
restricted operational evidence, not public diagnostics or metric labels.

Run the following read-only queries against the application database. Replace the
UUID/realm literals with the installed source identity. Use the exact tuple from
the first result for the second query; do not infer an event from its offset alone.
The limit is an inspection page, not permission to discard additional rows.
`row_security=off` does not grant bypass: it makes an unauthorized session fail
rather than silently return rows filtered by RLS. Keep both transactions read-only.

```sql
BEGIN READ ONLY;
SET LOCAL statement_timeout = '5s';
SET LOCAL row_security = off;
SELECT problem_key, reason, provider_event_id, range_from, range_to,
       source_offset, attempts, next_retry_at, irrecoverable
FROM public.identity_provider_event_problems
WHERE authority_id = '00000000-0000-0000-0000-000000000000'::uuid
  AND realm_id = 'installed-realm-id' AND resolved_at IS NULL
ORDER BY first_seen_at, problem_key LIMIT 100;
SELECT historical_gap, earliest_gap_at, last_attempted_at, last_completed_at
FROM public.identity_provider_event_scan WHERE id = 1;
ROLLBACK;
```

For `fanout_exceeded`, inspect the minimized pending receipt and its current
eligible Membership set. This query exposes internal IDs only, not mailbox,
provider subject, fingerprint, token or raw event details:

```sql
BEGIN READ ONLY;
SET LOCAL statement_timeout = '5s';
SET LOCAL row_security = off;
SELECT r.provider_event_id, r.disposition, r.accepted_at, r.affected_user_id,
       u.status AS current_user_status, m.tenant_id,
       count(m.tenant_id) OVER () AS eligible_tenant_count
FROM public.identity_provider_event_receipts r
LEFT JOIN public.users u ON u.id = r.affected_user_id
LEFT JOIN LATERAL (
    SELECT DISTINCT tenant_id FROM public.memberships
    WHERE user_id = r.affected_user_id AND status IN ('Active', 'Suspended')
      AND deleted_at IS NULL AND deleted_by IS NULL
) m ON true
WHERE r.authority_id = '00000000-0000-0000-0000-000000000000'::uuid
  AND r.realm_id = 'installed-realm-id'
  AND r.provider_event_id = '00000000-0000-0000-0000-000000000000'::uuid
ORDER BY m.tenant_id LIMIT 257;
ROLLBACK;
```

| Closed reason / state | Operator action and recovery evidence |
|---|---|
| `fanout_exceeded` | Confirm the active account and distinct eligible tenants. Correct an erroneous Membership only through the authorized administration operation. Never truncate recipients or fabricate targets/ACK. An admissible retry must commit the complete recipient set; otherwise leave the problem open. |
| `source_collision` | Preserve the original receipt/targets. Investigate source-ID reuse or changed provider content using the exact source/event tuple in the authorized provider console. A later exact original replay cannot clear a different fingerprint's collision; no SQL rewrite or forced ACK is permitted. |
| `malformed` / `oversized` | Inspect the bounded source interval through the authorized provider administrator. Correct the source/deployment defect where possible. A readable or empty offset retry can contain another event and cannot establish recovery of the original positional gap. Other positions continue independently. |
| `out_of_window` | Compare source time, activation lower bound, provider retention and clock health. Correct configuration/clock errors without resetting activation or deleting ledgers. Only a genuinely admissible matching fact can resolve its recoverable problem. |
| Irrecoverable problem / historical gap | Escalate to the deployment maintainer before source retention expires where possible. Record the affected interval and limitation. Restart, policy extension and retirement never prove missing history recovered or clear the sticky gap. |
| Source/auth/storage unavailable | Verify the exact confined credential, installed source and same database. Transient qualification failures retry after confirmed cleanup. Unconfirmed cleanup closes the source; only restart the corrected process after its actual owners have ended. |
| Target production fault | Inspect retained claim and exact outbox state through existing authorized operations, correct the cause and restart the process. Database lease/replay controls own retry; do not edit claim/outbox/Audit rows to force success. |

The private health data includes `retirement_receipts_count`,
`retirement_problems_count`, `retirement_overdue_seconds` and
`retirement_unmarked_expiry`. Compare successive observations: a growing count or
age requires the deployment operator to inspect database latency, locks and worker
availability. Each turn makes up to sixteen 100/100 retirement commits and yields
to intake/publication; backlog is retried on the next ordinary worker loop. This
removes the former one-batch-per-thirty-seconds bottleneck, but finite capacity
still cannot promise immediate deletion under arbitrary load. Retired unresolved
problems first preserve their historical-gap signal. No procedure here permits
manual ledger deletion, history reset, reduced retention or tenant-copy purge.

## Realms and accounts

| Realm | Population | Clients |
|-------|------------|---------|
| `learnstack` | Tenant users; four declared development accounts | `learnstack-web`: confidential code/S256 BFF; `learnstack-api`: resource and legacy service account; `learnstack-event-reader`: confined history reader; `learnstack-federation-admin`: confined federation adapter ([below](#federation-administration-client)); `learnstack-account-removal`: confined closure account deletion ([below](#account-removal-client)); `account` and `account-console`: retired, disabled |
| `learnstack-hub` | Platform operators | `learnstack-hub-web`: public PKCE, the portal's; `learnstack-operator`: public PKCE for LearnStack's platform surface, audience `learnstack-platform`, 15-minute access tokens, MFA step-up |

The `learnstack-hub` realm's browser flow is `browser-loa`: password at level 1, a
one-time password at level 2, so a login through `learnstack-operator` (which asks for
`acr` `mfa`) always ends in an `acr` that LearnStack accepts only for an operator who
passed the second factor
([ADR-0101](../../docs/decisions/0101-platform-operator-authority.md) § 3). The demo
operator has a pinned subject and sets up an authenticator at its first login;
production MFA enforcement for the realm stays
[Phase 11](../../docs/roadmap/phase-11-production-hardening.md). A realm import into
production never includes the demo user.

Operator realm settings apply to both clients.

- **`browser-loa` is realm-wide.** It is the realm's browser flow, so the Hub portal's
  login (`learnstack-hub-web`) goes through it too; the portal asks for no `acr`, so it
  is satisfied at level 1 and sees no change. The file is shared with the Hub
  repository, so a change to the flow is made in both.
- **Credential changes need the existing second factor.** An account-console login needs
  only the password, because the console asks for no `acr`. For an operator who already
  has an authenticator, pinned Keycloak (26.7.5) then refuses to remove it, and asks for
  the existing code before it offers to set up another; two realm tests pin both. The
  window that remains is the first login, before any authenticator exists, which is why
  a grant follows enrolment (see the
  [operator access runbook](../../docs/runbooks/operator-access.md#giving-and-withdrawing-a-grant)).
- **Password reset is off.** `resetPasswordAllowed` is `false`: the reset-credentials
  flow lets a user set a new password from an email link, which would be a second way to
  a password that does not pass through the second factor. Operator credentials are
  recovered by the realm administrator. The LearnStack scheme does not rely on this
  alone: it accepts a token only when its `acr` is one the deployment lists, whatever
  flow produced it.
- **Only `CONFIGURE_TOTP` is declared.** The explicit list deliberately replaces
  stock required actions for the closed operator realm. The pre-verified demo
  operator must enrol a second factor. Registration, invitation verification
  and self-service password recovery are outside this flow.
- **Existing realm state is retained.** Review required policy changes with
  the realm administrator. Check a fresh import using isolated storage before
  applying any change to a populated realm.

`learnstack-hub-web` keeps `fullScopeAllowed: true` as a development posture, because
the Hub operator portal maps the `hub-*` realm roles from its token. Narrowing it needs
`scopeMappings` for those roles and is coordinated with the Hub's operator-portal packet
(P02c-4), since the realm export is shared with the Hub repository. The
`learnstack-operator` client sets `fullScopeAllowed` to `false` and carries no realm
roles. The procedure for getting a token is the
[operator access runbook](../../docs/runbooks/operator-access.md).

[SeedData.IdentityUsers](../../backend/src/LearnStack.Tools.Seeder/SeedData.cs)
owns actor UUIDs and the account/tenant association. The read-only Seeder
`--identity-manifest` projection opens no database. The realm export is checked
against it, including the host's default organization where applicable.

- `demo-admin@tenant-a.test`, `demo-learner@tenant-a.test`: existing tenant-wide
  accounts and passwords are preserved on upgrade.
- `demo-admin@tenant-b.test`, `demo-learner@tenant-b.test`: the second tenant's
  default organization is included in its identity claims.
- Read the initial tenant and operator passwords from `KEYCLOAK_DEMO_PASSWORD`
  and `KEYCLOAK_HUB_DEMO_PASSWORD` in the selected private file. First setup
  generates independent values for both passwords and `KEYCLOAK_API_CLIENT_SECRET`.
  Both fresh realm imports check rapid retries within one second.
  Existing passwords, provider IDs, MFA, required actions and unrelated
  attributes survive reruns. Keep the previously installed operator password
  on an older volume.
- The four personas hold only their inert realm roles. The account-console
  self-service capability the
  [earlier adjustment](../../docs/roadmap/phase-02b-delivery-log.md#account-console-self-service-capability--proposal-2026-10-21)
  granted is retired by [ADR-0099](../../docs/decisions/0099-confined-tenant-federation.md):
  see [Account self-service retirement](#account-self-service-retirement).
- The operator account remains `demo-operator@learnstack.test` in its separate realm,
  which now also carries the `learnstack-operator` client and the `browser-loa` flow
  ([above](#realms-and-accounts)). Neither realm's token is accepted by the other
  surface.

## Local access and private sources

- Admin console: <http://localhost:8080/admin/>; local master defaults are
  `admin` / `admin-dev-secret`. Compose maps `KEYCLOAK_ADMIN` and
  `KEYCLOAK_ADMIN_PASSWORD` to the provider's `KC_BOOTSTRAP_ADMIN_USERNAME`
  and `KC_BOOTSTRAP_ADMIN_PASSWORD`. The running container must match the
  selected configuration. Retain distinct admin, client and demo credentials.
- `KEYCLOAK_API_CLIENT_SECRET` supplies the legacy service account at import.
  The reconciler preserves the installed value. Only a newly created persona
  receives the selected tenant demo password during reconciliation.
- Tenant discovery:
  <http://localhost:8080/realms/learnstack/.well-known/openid-configuration>.
- Operator discovery:
  <http://localhost:8080/realms/learnstack-hub/.well-known/openid-configuration>.
- `.env.example` declares a public development example for
  `KEYCLOAK_WEB_CLIENT_SECRET`; newly scaffolded private files inherit that example.
  File permissions do not make a published value confidential. Compose passes it
  only to Keycloak; the import resolves its environment placeholder. The development
  reconciler and the explicitly enabled native BFF are its other consumers.
  The API, public renderer and .NET Seeder never receive this secret.
- Older private `.env` files must add that key explicitly, matching an already
  imported confidential client's secret. Convergence verifies that existing
  secret; a mismatch requires operator correction rather than automatic rotation.
  Conversion of the old public client installs
  the selected private source once.
- Before `make dev`, `make seed` or `make demo`, prepare the selected private
  file and preserve its secret across restarts. A missing key refuses before
  container creation or reconciliation; neither supplies an automatic secret
  fallback. See
  [secret continuity and recovery](#secret-continuity-and-recovery).

Before starting the stack or running migrations, `make seed-config`, `make seed`
and `make demo` check both the federation and account-removal client secrets.
Use one exact `NAME=value` assignment per credential, with optional enclosing
quotes and no trailing comment, extra whitespace or `export` prefix. Each API
counterpart, when present, must match its Keycloak secret. This includes
process settings and, for the default root file, the optional private
`frontend/apps/web/.env.local` projection. These other sources cannot supply
a missing Keycloak secret. A fresh setup checks the generated candidate before
writing it and checks the actual file again if another process created it first.

Every launch requires the two demo passwords and the legacy API client
secret in the selected private file. Keep the values used at import.
Generating new values does not rotate an existing realm. Fresh imports
require three distinct values, each separate from other credentials. See
[upgrading a shared demo password](#upgrading-a-shared-demo-password) if the
original realm exports supplied the same initial password in both realms.
The managed Compose launcher checks this separation even for direct
`make dev`, `make dev-gated` and `make e2e-up`. Use literal values in the
private file. Single-quote a password containing a literal `$NAME` or `$$`
so Compose cannot interpolate it.
Seed and demo check the resolved Compose environment before startup.
Reconciliation repeats the private-source checks and verifies the bootstrap
credentials, three import values and three confidential clients against both
the resolved model and the running Keycloak container before authentication.

Compose and the reconciler read the selected file through one no-follow handle
and verify that it is a regular file owned by the current user, has one hard link
and has no group/other permission bits. A new Makefile-created `.env` is private.
After an interruption during first setup, retry `make .env`. If a completed
`0600` file still has its second name in the owner's private
`.env.setup-XXXXXX` directory, setup removes only that staging link and the
empty directory. It preserves the file, its contents and permissions.
Other hard links still fail the private-file check. This prerequisite also
applies to lifecycle commands. An older `0644` file is refused before Docker. After verifying
an older path is your own regular, nonsymlink, single-link file, explicitly run
`chmod 600 .env` (or the selected private path). Do not print its contents or copy
it to a report.
Compose, seed and reconciliation report these file-property refusals as
`preflight/private_file`, with the same fixed ownership/permission instruction.

Recognized `down`, `logs`, `ps`, `stop` and `config --services` invocations can
parse an older private file missing any of the demo and Hub passwords, API client
secret or web, federation and account-removal client secrets. The wrapper supplies
nonsecret placeholders only to the process. It never writes them to the private
file or installs them in the provider.
Container-creating commands, full configuration output and unknown argument forms
retain the required-secret check. The private-file prerequisite still applies.

These credentials are development-only. Production provisioning and rotation
belong to Phase 11 and [Infrastructure Standards](../../docs/standards/12-infrastructure.md#secrets-management).
Do not reuse local secrets in production or put them in command arguments,
URLs, logs or public configuration.

### Upgrading a shared demo password

This exception is for a local development project whose PostgreSQL volume
already contains **both** realms. Confirm the project and volume and read
[the pin upgrade precautions](#fresh-import-and-warm-upgrade) before starting
the new image. Keep the volume. Use `make down` to stop the stack if needed.
`make clean` deletes the data.

1. In the selected private file (mode `0600`), restore `KEYCLOAK_DEMO_PASSWORD` and
   `KEYCLOAK_HUB_DEMO_PASSWORD` to the shared initial password. Restore the
   separate `KEYCLOAK_API_CLIENT_SECRET` too. Use the private installation
   record. For an unmodified older import, the matching release's
   `infra/keycloak/realms/` JSON exports carry the initial passwords under
   the demo users' credentials and the secret on the `learnstack-api` client.
   Keep the values out of terminal output and reports.
2. Add exactly one unquoted line to that private file. The default project uses
   `LEARNSTACK_RETAIN_IMPORTED_REALMS=learnstack-dev`. For a custom project
   use its exact name and set `LEARNSTACK_COMPOSE_PROJECT` to that same name
   for every Make invocation. Local `make demo` uses only `learnstack-dev`.
   A shell variable cannot enable this exception.
3. Run `make seed-config`, then `make seed` twice. Check that the existing
   tenant and operator accounts still sign in with their installed passwords
   and second factors. A password changed after import remains in effect.
   Only a missing tenant persona gets the selected initial password on
   creation. An absent realm requires restoring the correct project and
   volume before proceeding.

The managed launcher selects [the retained realm overlay](../compose/retained-realms.yml)
for that development project only. It disables startup import, so an empty
database cannot create realms with a shared password. Seed and demo verify the
startup command in both the Compose model and the running container. The
exception never applies to end-to-end stacks or to a client or admin secret.

Historical defaults are public. Retire the exception promptly after the
upgrade. Pause launches and use the Keycloak Admin Console
to set separate, independent tenant and operator demo passwords. Update the
four tenant personas and the Hub operator in their own realms, preserving
their user IDs and authenticators. Update both password assignments in the
private file to match, remove `LEARNSTACK_RETAIN_IMPORTED_REALMS` and run
`make seed-config` and `make seed`. Verify sign-in in each realm before
resuming use. Keep the API client secret unchanged.

## Invitation email and recipient verification

[ADR-0093](../../docs/decisions/0093-verified-invitation-acceptance-and-handoff.md)
keeps two senders separate. LearnStack queues the invitation through its own
[SMTP adapter and encrypted key ring](../../docs/modules/identity/providers.md#configuration-surface-and-source-bindings).
Keycloak sends account-verification email using the tenant realm's SMTP
configuration. Configuring one sender does not configure or qualify the other.

The local tenant export uses `mailpit:1025` from inside the Compose network.
The local API submits to the same Mailpit on `127.0.0.1:1025` from the host.
The inbox is at <http://localhost:8025>. This plaintext
configuration is local-only. Production provider SMTP/TLS configuration belongs
to Phase 11. Do not copy captured messages, action links or invitation codes into
logs, screenshots, reports or tickets.

The native verification purpose fixes `kc_action=VERIFY_EMAIL` and uses the
existing exact web callback with state, nonce and PKCE. The operator must qualify
that the tenant realm's `VERIFY_EMAIL` required action is enabled and SMTP can
submit mail. On the pinned provider, the initial action screen does not send
mail automatically: use its **Send email** button and follow the message link.
Use the provider's resend control when needed. Opening an invitation or
returning from the provider is not verification proof.
LearnStack rechecks the current verified email at the API before acceptance.
Realm `verifyEmail: false` does not itself disable this explicit action and is
not an application verification bypass.

Keep the selected realm's registration, email-as-username, duplicate-email and
username-edit settings explicit. The local export permits registration, uses
email as username, rejects duplicate emails and disables username editing.
LearnStack's offer-recipient mailbox matching does not change provider account
uniqueness. Use a newly registered, nonseed account and the actual verification
mail for qualification; setting `emailVerified` through Admin REST supplies no
replacement evidence. The five-minute sign-in/action lifetime can expire during
registration or mail handling; reopen the original invitation to start again.
Application account creation remains separately opt-in and subject to its
[existing allocation limits](../../docs/standards/11-security.md#native-scope-and-global-self-admission).

The [Phase 03 Status block](../../docs/roadmap/phase-03-identity-admin.md) owns
current implementation and source-bound verification evidence. These setup
requirements do not claim that either production sender has been qualified.

## Secret continuity and recovery

`KEYCLOAK_WEB_CLIENT_SECRET` is create-once local state, not a new value on every
seed. Before the first Keycloak import, set it in the selected private file.
Use the same value for Compose, reconciliation and the optional native BFF owner.
The API, public rendering contract and application Seeder never receive it.

- `missing_web_secret`: add the key explicitly before starting the stack, matching
  the existing imported client when present. A previously populated file is not
  supplemented with a fallback automatically.
- `secret_conflict`: stop the affected local consumers and inspect the selected
  confidential `learnstack-web` client privately in the Admin Console. Recover
  its existing secret into the selected private source if that source was lost
  or changed accidentally. Reconciliation will not overwrite the provider secret.
- If an import used the committed public development example, treat it as
  exposed. The operator must explicitly rotate that local client secret in the
  Admin Console and update the selected private source together; the reconciler
  does not perform this rotation. Restart only the owned affected consumers,
  then explicitly rerun convergence.

Do not reset users, delete the client, drop provider data or enable a public
client to bypass the refusal. Never put the recovered/rotated secret on argv,
in logs, in a URL or in committed configuration.

## Lock recovery

One local owner protects each selected container/realm. The default lock is
under `os.tmpdir()/learnstack-realm-<uid>/`, named
`sha256(<selected-container-id> + "/realms/learnstack").lock`. This is separate
from the demo lifecycle's project lock. The parent is current-user-owned `0700`;
the exclusive regular lock file is `0600`. No age or guessed PID proves a lock
is stale, and the tool never reclaims one automatically.

On `lock_busy`, first identify the exact selected project, container and realm,
and verify that every previous seed/demo/reconciler owner for that target has
finished and joined its children. Do not stop foreign processes. If cleanup is
uncertain, keep the lock and investigate; a timeout is not cleanup evidence.
Only after establishing that no owner remains may the local operator remove
that exact lock, after checking its directory, ownership, file type, permissions
and single-link status. Never remove the whole directory, glob locks or delete
a lock based only on elapsed time. Explicitly rerun convergence afterwards;
partial Admin REST writes remain durable and are re-read.

## Native back-channel logout

[Security 11](../../docs/standards/11-security.md#native-back-channel-logout)
owns protocol, capacity, replay/fence and failure policy. This local setup enables
the callback-only TLS listener inside the existing managed native child. It adds
no worker or application authority and does not widen the ordinary web listener.
The default `LEARNSTACK_BFF_BACKCHANNEL_ENABLED=false` keeps the listener and
provider reconciliation inactive; ordinary native/browser guards still apply.

Prepare the ordinary native TLS leaf and BFF settings first, following
[web sign-in](../../frontend/apps/web/README.md#optional-tenant-sign-in).
Supply the **public** root that verifies that existing leaf at `localhost`, for
example the `rootCA.pem` under `mkcert -CAROOT`. Never copy its private root key.
Then explicitly create the missing callback material:

```bash
make backchannel-tls
```

This one-shot command exclusively creates `.data/tls/backchannel/` with a
`host.docker.internal` leaf, private leaf key and public callback root. Its
temporary signing key is deleted after generation. It refuses existing or
partial output; inspect it privately instead of overwriting or rotating it.
It edits no environment file, hosts entry or machine trust store.
OpenSSL must be available on `PATH`. Failed generation and handled SIGINT/SIGTERM
join the signing child and remove that invocation's staging material before
returning; complete leaf/key/root output is published together. A hard kill or
machine loss can still leave private `.data/tls/.backchannel-setup-*` staging.
Follow the interruption recovery below before disposing of such material.

Add these explicit settings to the selected private root source. Preserve its
existing BFF secret, authority and ordinary certificate values. Any values also
present in web `.env.local` or the process environment must agree.

```dotenv
LEARNSTACK_BFF_ENABLED=true
LEARNSTACK_BFF_BACKCHANNEL_ENABLED=true
LEARNSTACK_BFF_BACKCHANNEL_URL=https://host.docker.internal:3443/api/auth/backchannel/keycloak
LEARNSTACK_BFF_BACKCHANNEL_BIND_ADDRESS=0.0.0.0
LEARNSTACK_BFF_BACKCHANNEL_TLS_CERT=.data/tls/backchannel/leaf.pem
LEARNSTACK_BFF_BACKCHANNEL_TLS_KEY=.data/tls/backchannel/leaf-key.pem
LEARNSTACK_BFF_BACKCHANNEL_CA=.data/tls/backchannel/ca.pem
LEARNSTACK_BFF_BACKCHANNEL_NATIVE_CA=/absolute/path/to/mkcert/rootCA.pem
```

Use an available callback port; the HTTPS URL must retain the exact path and
fixed authority. Only IPv4 `0.0.0.0` or `127.0.0.1` binding is supported. Docker
provider delivery uses `0.0.0.0` and `host.docker.internal`; loopback binding is
for a provider running on the workstation. The callback leaf must cover its URL
hostname, and its key must have owner-only permissions. Public certificates must
be current-user-owned regular, nonsymlink, single-link files without group/other
write permissions. The shared preflight validates callback and native trust,
including both key pairs and a real in-memory TLS server-purpose/chain/hostname
handshake, before stack start or any realm mutation; missing material and source
conflicts refuse. The native key uses the existing `LEARNSTACK_PUBLIC_TLS_KEY`
setting (default `.data/tls/public-key.pem`) and must also be owner-only.
Do not use `NODE_TLS_REJECT_UNAUTHORIZED=0` or copy any root private key.

Run `make seed`, then `make demo` for the managed production demo, or
`make public-api` and `make public-web` for separate development terminals.
`make dev`, seed and demo prepare the fixed `.data/keycloak-trust` directory
before Compose. When enabled they exclusively copy only the qualified public
callback root to `callback-root.pem`; an existing different root refuses. Compose
mounts that directory read-only at `/opt/keycloak/conf/truststores`, sets
`KC_TRUSTSTORE_PATHS` and maps `host.docker.internal:host-gateway`. Disabled first
start uses an empty directory, avoiding nonexistent file mounts. Existing trust
is preserved when disabled. The launcher binds the public-root SHA-256 to the
Keycloak service configuration; enabling after an empty-trust startup changes
that configuration and normal `make dev` / `make seed` / `make demo` recreates
the selected Keycloak container. Its database and accounts are retained. This
restart is required because Keycloak loads trust at startup. The digest is
computed from the qualified public file, never an operator override. Realm setup
refuses a running container whose startup label still identifies empty or
different trust, even when its current mount already contains the new file.

Fresh and warm convergence qualify effective RS256 with no ID-token encryption.
Only the web client's `backchannel.logout.url`,
`backchannel.logout.session.required=true`,
`backchannel.logout.revoke.offline.tokens=false` and top-level
`frontchannelLogout=false` are newly owned. A nonempty existing foreign callback
URL refuses before any write. API/Hub clients, secrets, IDs, accounts, admin/event
policy and unrelated fields remain under their existing owners. Default
`offline_access` on the web client refuses even with callback delivery disabled:
the ordinary BFF token profile rejects offline grants. Optional inventory is retained and
does not authorize the native client to request or accept it. Independent exact
readback and a zero-write converged pass are required for either setup population.

For `preflight/backchannel_configuration`, inspect private source agreement,
file ownership/permissions, certificate validity/SAN/pair, both public roots and
the selected container's actual mount/environment/host route. For
`plan/backchannel_conflict`, inspect the retained callback, default scopes and
signing/encryption profile; make an explicit operator correction after confirming
ownership. No automatic retargeting or private-file repair occurs. For an intentional
callback change, identify the selected realm's `learnstack-web` client and its
current callback owner in the Keycloak administration console. Stop if that
callback still belongs to another live consumer. After that owner approves the
handover, an operator may clear only `backchannel.logout.url` on that exact
client, preserving its ID, secret, scopes and unrelated attributes. Update the
agreeing private callback sources, then run `make seed`: it fills the now-empty
URL and its narrowly owned fields. Read the exact URL/flags back and run seed
again for a zero-write result. This manual correction is the explicit adoption
mentioned by ADR-0098; there is no adoption flag or silent overwrite. A token URL
alone does not prove provider-to-native reachability; exercise a real provider
logout against the running native family before claiming it.

For callback failures or saturation, use private diagnostics described by
[Security 11](../../docs/standards/11-security.md#native-back-channel-logout): closed
state, scalar occupancy and oldest held age distinguish pinned work from bad
trust, unavailable signing keys or an unreachable callback. Restore the failing
dependency first. If restart is required, stop the actual owning `make demo` or
`make public-web` process, join its whole managed native family and follow
[owner-loss recovery](../../docs/standards/07-frontend-architecture.md#frontend-runtime-owner-loss-recovery)
before clearing an ownership reservation. Then restart that same normal command.
Never evict replay/fence state, steal an old PID/lock by age, or kill an unrelated
process. Restart loses process-local sessions and signs users out. Provider
delivery has no durable retry guarantee; a missed notification relies on refresh
or expiry, and existing API JWT acceptance is unchanged. Phase 11 owns production
edge, distributed delivery and operational hardening.

An unsafe native session-store clock sample latches its unavailable state,
preventing new logout notifications and replay/fence retirement. Correcting the clock
alone does not restore targeted logout. Restart the managed native family using
the procedure above; never clear retained entries to bypass the latch.

### Callback TLS renewal and interrupted setup

This procedure uses the generated `.data/tls/backchannel/` paths above. The
generated root and leaf last 365 days; the signing key is not retained for
leaf renewal. Renew by explicitly replacing this owned development root and leaf
together before expiry, or use the same procedure after expiry. Keep the callback
URL unchanged; changing an existing provider URL requires the explicit ownership
correction above.

1. Stop and join the actual managed native family using the owner-loss procedure
   above. Stop the selected provider with
   `node scripts/compose.mjs selected stop keycloak`. Verify that the selected
   source and `.data/tls/backchannel/` belong to this setup. Inspect certificate
   dates with `openssl x509 -in .data/tls/backchannel/leaf.pem -noout -dates`.
2. Check that the mounted public root is the one being retired:
   `cmp .data/tls/backchannel/ca.pem .data/keycloak-trust/callback-root.pem`.
   A mismatch or partial file requires inspection using the recovery below.
   Choose a new, unused private backup directory, then move only the identified
   callback material and mounted public copy out of their active paths. For
   example, with an operator-chosen unused name:

   ```bash
   (
     set -eu
     callback_backup=.data/backchannel-retired-20261112T120000
     mkdir -m 700 "$callback_backup"
     mv .data/tls/backchannel "$callback_backup/tls"
     mv .data/keycloak-trust/callback-root.pem "$callback_backup/callback-root.pem"
     make backchannel-tls
     make seed
     make demo
   )
   ```

3. `make seed` publishes the new public root and its digest through the owned
   launcher and recreates the selected Keycloak service with that startup trust
   identity. The database and provider client URL remain under their existing
   owners. The native family starts with the new leaf/key; its independent native
   certificate/root settings still need to be valid. Renew an expired native
   certificate through the [local HTTPS recipe](../../README.md#3-prepare-local-https-and-start-the-applications)
   before these commands.
4. Sign in through the running native family, end that exact session in
   Keycloak's session administration, and verify the next protected navigation
   requires sign-in while an independent provider session remains usable. Inspect
   the closed callback diagnostics for accepted delivery. Successful generation,
   container startup or a matching digest alone does not prove delivery. Retire
   the private backup only after this check.

For an interrupted older setup, first establish that its owning process and
signing child have stopped. Inspect only the exact owned staging/destination
paths. A leftover signing key in an identified `.backchannel-setup-*` directory
(or the earlier `backchannel/.setup-*` layout) must be removed explicitly by the
operator; never copy it into the trust mount or a renewal backup. There is no
wildcard cleanup or automatic adoption. Move an inspected partial `backchannel/`
destination aside into an unused private backup before rerunning setup.

Trust publication never replaces an existing `callback-root.pem`. If a hard kill
leaves a public staging link under `.data/.keycloak-trust-*`, compare that exact
file to the retained target and configured public root before explicitly removing
the staging link and its empty directory. If the retained target is absent,
inspect the exact staging file against the configured public root instead.
After confirming it belongs to the stopped publication attempt, remove only that
identified staging file and its empty directory, then retry the owned launcher.
A zero-length or different retained
target requires stopping the selected provider and moving only that inspected
public file aside, then rerunning the owned launcher to publish the configured
root and recreate the provider. Keep `.data/keycloak-trust/` itself in place;
never remove unrelated files or repair unknown ownership by age.

## Tenant client contract

`learnstack-web` permits authorization code with S256 PKCE and a server-held
secret. Password grants, implicit flow, service accounts and browser CORS origins
are disabled. Only these exact callbacks are registered:

- `https://demo-english.learnstack.local:3000/api/auth/callback/keycloak`
- `https://demo-yoga.learnstack.local:3000/api/auth/callback/keycloak`
- `https://manage.demo-english.learnstack.local:3000/api/auth/callback/keycloak`
- `https://manage.demo-yoga.learnstack.local:3000/api/auth/callback/keycloak`

Post-logout redirects are the corresponding exact HTTPS roots on port 3000,
joined with Keycloak's `##` attribute separator. No wildcard or localhost HTTP
callback remains. Host-file and trusted development TLS setup are still needed
for a browser; P02b-7 owns the callback/session implementation. Provider tests
capture the redirect without following it and do not claim a browser session.
Their isolated provider uses HTTPS with a generated fixture CA and normal
hostname verification; this does not change the selected Compose issuer or
install certificates in the developer's trust store.

`learnstack-api` has no browser code flow or redirects. Its legacy service account
and secret are retained; its tokens cannot satisfy the API's user-token profile.
`learnstack-api` retains the `learnstack-tenant-api` default scope:

- `user_id`, optional `tenant_id` and optional `organization_id` are scalar String
  user-attribute claims in access and ID tokens. Profile view/edit permission for
  all three attributes is admin-only; organization is protected too.
- The explicit `learnstack-api` audience is added to access tokens only.
- The export includes the actual pinned built-in scope definitions, especially
  `basic` and its `sub` mapper. Listing a missing built-in name is insufficient
  when an import supplies its own `clientScopes` collection.

`learnstack-web` attaches the fixed `learnstack-native-session` default scope.
It retains only the scalar `user_id` compatibility mapper and access-only API
audience from the scoped declaration. Neither code nor refresh grants emit
`tenant_id` or `organization_id`; the native owner obtains application identity
and selects context through the [accepted native entry contract](../../docs/decisions/0078-native-session-scope-and-self-entry.md).
The scoped API declaration, its mapper IDs and its API attachment remain intact.
The web client cannot request the legacy scope optionally.

Warm reconciliation replaces only the web client's legacy default attachment.
It independently qualifies web direct, default and optional mappers before any
write. A foreign context emitter, an optional legacy attachment or a conflicting
pre-existing fixed native scope requires operator recovery. The reconciler
creates a missing native scope, verifies exact mapper/configuration readback,
and repeated converged passes perform no provider writes.

The configured tenant-realm access-token lifespan is 900 seconds, without
per-client overrides. [Security Standards](../../docs/standards/11-security.md#authentication)
owns the distinction between configured lifespan, observed timestamps and the
API acceptance bound. Previously issued tokens are not immediately revoked.
The Hub realm retains its own settings.

Existing realm roles and `fullScopeAllowed: true` remain a development posture;
the API derives no membership, permission or platform authority from them.
The web client's retained roles scope can still put eligible account roles into
its access token, but after ADR-0099 no persona and no registration default holds
`manage-account` or `manage-account-links`, and both account clients are disabled,
so such a token authorizes no owner self-service. P02b-7 owns server-side BFF token
custody.
Both fresh imports enforce a minimum of 12 characters and a five-password
history. Keycloak uses five failures, a 600-second failure reset interval
and a 900-second temporary lock. This counter resets after inactivity and
does not implement a sliding window. The local image has no HIBP integration.
The reconciler does not change password or lockout policies in existing realms.
Review these settings explicitly on retained volumes.

The tenant export permits registration with email as username, reset and
remember-me. Realm-wide verification stays off **only for the loopback demo**
to exercise [unverified invitation refusal and explicit verification](#invitation-email-and-recipient-verification).
Anyone with local access can reserve an unverified address or read the Mailpit
inbox. Never expose these fixtures to a shared environment. Outside the demo,
disable open registration or require verified email, supply a real verification
sender and enforce [Security § Authentication](../../docs/standards/11-security.md#authentication),
including breach screening.

ADR-0070 enables the selected development identity-event types
and a default seven-day retention while preserving qualified prior policy; this
is not production event capacity, retention or application-audit durability.
These are local development settings; production provisioning owns its own
hardened configuration.
Production client scope mapping, refresh rotation and MFA enforcement remain
Phase 11 work; Phase 03 owns tenant identity policy. Tenant MFA stays optional in
this development export; the operator realm keeps its declared TOTP action.

The ordinary Account REST profile update does not establish an email/login rename:
Keycloak's [email condition](https://github.com/keycloak/keycloak/blob/26.7.5/services/src/main/java/org/keycloak/userprofile/DeclarativeUserProfileProviderFactory.java#L159-L190)
makes email read-only in that context under the current realm settings. A 204 can
therefore leave email unchanged. Separate required-action or administrator
changes use different paths. If a reserved login is changed,
reconciliation refuses ownership instead of adopting another account or resetting
credentials. Verify the existing provider ID and protected actor privately before
restoring an intended reserved login; never repair a conflict by changing actor IDs.

## Fresh import and warm upgrade

Normally Keycloak starts with `start-dev --import-realm`, reading each committed
export only when its realm does not already exist. The
[shared password upgrade](#upgrading-a-shared-demo-password) starts Keycloak
without import. Restarting a populated database
does not apply export changes. Dropping the database or replaying a whole import
is not an upgrade procedure.

A pin change takes effect before any version guard runs: the next `make dev`,
`make seed` or `make demo` recreates the Keycloak container on the new image, and
its first start migrates the `keycloak` database irreversibly. If you may need to
return to the previous pin (26.6.2), take a `pg_dump` of the `keycloak` database
first.

P02b-6 Step 1 supplies the executable fresh import; Step 2 supplies the bounded
shared Admin REST reconciler. Both completed their local review rounds. Step 3
connects `make seed` and `make demo` to the same awaited operation after
application seed convergence. Its actual lifecycle qualification and reviews
are recorded in the [Step 3 delivery record](../../docs/roadmap/phase-02b-delivery-log.md#p02b-6-step-3--shared-seeddemo-lifecycle-2026-10-21).
The exact pre-P02b-6 export has a stock profile that hides identity values and
broader account-console assignments. The qualified correction handled these
prerequisites without inferring account ownership from a hidden projection;
since ADR-0099 retired the account clients (see
[Account self-service retirement](#account-self-service-retirement)), the
console-graph normalization is no longer run and the retired console keeps its
stock assignments.
[ADR-0068](../../docs/decisions/0068-development-warm-realm-qualification.md)
is Accepted — 2026-10-22 after verified review corrections under conditional
maintainer authority. Its three-step implementation and automatic-path proof
are tracked in the [acceptance record](../../docs/roadmap/phase-02b-delivery-log.md#adr-0068-acceptance-and-implementation-2026-10-22).
The [first correction step](../../docs/roadmap/phase-02b-delivery-log.md#adr-0068-step-1--qualified-stock-assignment-implementation-2026-10-22)
adds fixed historical graph qualification and assignment-only normalization,
with both independent review rounds complete. The
[second correction step](../../docs/roadmap/phase-02b-delivery-log.md#adr-0068-step-2--owned-visibility-preparation-2026-10-22)
completes automatic preparation and fresh complete planning after both independent
review rounds. The
[third correction step](../../docs/roadmap/phase-02b-delivery-log.md#adr-0068-step-3--complete-historical-path-qualification-2026-10-22)
completes local historical seed/demo, usable credential/MFA, signed API and stored
self-service proof after both review rounds. That record owns exact source-bound
hosted assignments and their evidence limits; merge remains separate.
Current identity-visibility guards remain active. Do not remove them, wipe the
database or silently normalize customized scopes by name.

The argument-free .NET Seeder remains an application-data tool; its identity
manifest is a read-only declaration. Both combined entries build its fresh
Release DLL and keep private realm credentials out of that child.

The [Identity foundation](../../docs/modules/identity/README.md#first-admin-and-seed-sequence)
adds a second owned child after final authenticated realm verification, while
the realm lock remains held. A private bounded stdin envelope carries only the
exact issuer and four declared actor/provider-subject pairs. The child separately
adopts bindings and applies finite Role/Membership/profile acts through their
ordinary app-role/audit owners. It must actually finish and dispose before the
lock is released. No Admin credential enters that child; the public reconciliation
result still reports mutation counts only. A completed rerun writes nothing;
conflicting or upgraded authority refuses without repair.

Before either combined entry, set both `Identity__AuthorityId` and
`Authentication__Tenant__Issuer` in the selected private environment. The
[environment example](../../.env.example) gives an explicit local pair. Retain
the same stable ID and exact issuer across reruns; an installed conflicting
registration is never overwritten. Combined seeding also requires the
[Audit witness key](../../docs/runbooks/data-export.md#provision-the-audit-witness-key)
for the migration installer. Direct [schema-only migration](../../docs/modules/identity/README.md#global-implementation-and-deployment)
omits both settings and the witness key.

Both content and identity-foundation Seeder children qualify the installed
authority before application dispatch. The seed/demo runtime environment helper
passes the selected Default and coupled authorization/evidence strings plus the
authority pair; it selects the existing `Deployment__Mode=Development` for its
owned direct-PostgreSQL local stack. Restore/build and credential-free manifest
children retain only process prerequisites. No provider-admin, migration,
platform or dispatcher credential is passed to either runtime child.

The CLI owns one two-slot evidence source for the run, checks its actual database
against the qualified business source and shares it across per-act providers.
It never creates a pool per command or installs an authority anchor. Direct CLI
use requires the authority pair and both auxiliary strings unless explicit
Development permits the supported direct-PostgreSQL derivation; PgBouncer still
requires the explicit pair and separate backend reservations. Follow
[the source topology contract](../../docs/standards/12-infrastructure.md#authorization-and-evidence-topology).
Startup configuration/qualification refusals emit fixed diagnostics without
provider details. Finite seed authority and its denial-evidence barrier grant no
human capability, HTTP route or production topology qualification.

An older private environment must add `KEYCLOAK_WEB_CLIENT_SECRET` explicitly
before either combined entry starts stack or database work. Do not wipe the
provider database to upgrade. The tool reports fixed refusal reasons, keeps
partial Admin changes durable and requires an explicit verified rerun. The
[accepted account-console adjustment](../../docs/roadmap/phase-02b-delivery-log.md#account-console-self-service-capability--proposal-2026-10-21)
is implemented; its actual stock-parity, warm-preservation, profile/API
qualification and both completed independent review rounds are recorded with
Step 4. Qualification applies only to the recorded source and scope; subsequent
corrections require their own validation and independent reviews. Merge remains
a separate maintainer action.

Fresh import declares both stock `account` and `account-console` definitions,
including the stock role/composite and scope-mapping baseline, and declares both
clients disabled (ADR-0099). Warm reconciliation does not replace these clients,
role definitions or composites; it retires them as described under
[Account self-service retirement](#account-self-service-retirement). The console's
fixed-account role emitter stays in the export and is inert while the console is
disabled; its graph is no longer qualified or normalized.

The accepted warm-upgrade contract preserves nonmanifest accounts, credentials,
provider IDs and all Hub state. Only known legacy seed attributes are migrated;
incompatible identities, effective mapper conflicts and private-source mismatch
refuse before ordinary writes. Independently observable conflicts refuse before
preparation too. Partial Admin REST changes are durable, without automatic
rollback. A later explicit run re-reads and resumes; a completed rerun makes no
mutating Admin calls. Use the packet's delivery records for implementation and
qualification status.

Admin user responses are profile projections, not raw attribute storage. Before
interpreting a missing identity as absent, the reconciler requires an
admin-readable definition without a default or selector, or an explicitly
admin-readable unmanaged policy. External user-storage profiles and independently
detectable configuration conflicts refuse before any write. When definitions
are missing and the unmanaged policy does not expose them, the reconciler first
qualifies all identity-independent preconditions. It may then append only the
missing admin-only scalar definitions in one `prepare` PUT, preserving existing
definitions, ordered arrays and the unmanaged policy. A separate GET verifies
the complete profile before a fresh full plan reads the revealed identities.
An existing hidden, defaulted or selector-based protected definition refuses
without preparation. An exposed conflicting UUID is never overwritten.

Preparation counts as a dispatched mutation even when its acknowledgement is
lost. Any later failure retains the fixed notice that profile metadata may
already be durable: inspect current realm state before an explicit rerun. No
automatic replay or rollback occurs. A separately planned ordinary profile PUT
is counted separately and requires the fresh full plan. Identity-dependent
conflicts may leave only preparation metadata; no ordinary mutation follows a
fresh-plan refusal. The shared five-second request and 120-second pass deadlines
are unchanged. Step 3 retains complete lifecycle and credential/token proof.

Protected claims must come from user attributes. Aggregation and inherited
group identity values are incompatible with that contract and refuse before
writes. Safe ordinary groups and memberships are preserved. The bounded group
inventory includes nested groups. Unpaginated membership reads follow the
mapper's group stream; any exposed membership outside that ordinary inventory
refuses before writes. The pinned cached model excludes Keycloak Organization
groups from that stream, including retained memberships after the feature is
disabled. Its actual-token control is separate from the defensive refusal for
unknown membership IDs. This is separate from LearnStack's own organization
IDs. The named single-user import does not inherit realm default groups;
new-account membership is independently checked as empty.

The entire projected change must also fit the existing bounded readers and
request bodies. Known overflow refuses before preparation. Payload growth revealed
only by preparation can still refuse the fresh plan, leaving that metadata durable
with no ordinary mutation. Every ordinary write requires the complete bounded plan.

## Federation administration client

[ADR-0099](../../docs/decisions/0099-confined-tenant-federation.md) adds
`learnstack-federation-admin`, the confidential service client the API's confined
federation adapter alone uses. It has no browser, password, implicit or full-scope
flow, no default or optional client scopes, one local mapper that emits only
`realm-management` roles into access tokens, and exactly the
`realm-management/manage-identity-providers` role as its role and scope binding.
The pinned provider's automatic `service_account` scope, default realm-role
assignment and default-group memberships are removed from a newly created client
only. That role is realm-wide;
LearnStack's adapter confines it to owned aliases (the
[provider specification](../../docs/modules/identity/providers.md#tenant-federation-adapter)).

- **Secret.** The export carries only the placeholder
  `${KEYCLOAK_FEDERATION_ADMIN_SECRET}`. Compose requires the variable
  (`:?`), and the selected private environment must declare
  `KEYCLOAK_FEDERATION_ADMIN_SECRET` exactly once: 16 to 1,024 bytes, not the
  provider's mask literal `**********`, not beginning `${`, and distinct from the
  web, admin and event-reader secrets. Reconciliation refuses with
  `missing_federation_secret` when it is absent. An existing private `.env`
  created before P03-8 Step 3 must add `KEYCLOAK_FEDERATION_ADMIN_SECRET` before
  `make dev` will start: compose's `:?` guard stops the provider without it. It
  should also add the same value as `Federation__ClientSecret`; nothing stops
  `make dev` without it, but the API then leaves the federation adapter unselected
  and every federation operation fails closed. Reconciliation refuses a different
  value.
- **API.** The API reads the same value as `Federation__ClientSecret`. When the
  private file declares both, they must be identical. Without the API value the
  adapter is not selected and every federation operation reports the dependency
  unavailable; nothing reaches the provider. The managed launcher behind
  `make public-api` and `make demo` hands the API a closed inventory that carries
  neither `Federation__*` nor `IdentityEvents__*`, so under it Studio federation
  reads unavailable; the real-provider proof runs against the test fixtures.
- **Continuity.** Reconciliation creates the client on a realm that lacks it and
  verifies an existing one exactly. An existing secret that differs refuses with
  `secret_conflict`; an extra role, scope, mapper or flow refuses too. Nothing is
  rotated, repaired or deleted. To rotate, change the provider secret and both
  private values together through the admin workflow, then rerun reconciliation.
- **Token.** The adapter refuses any token that is not from this client, this
  realm and exactly `manage-identity-providers`, before any Admin call.

### Federation realm invariants

Realm reconciliation owns, and the export declares, ADR-0099's realm invariants.
Each is created when absent, verified exactly when present and never overwritten:

- **`learnstack-first-broker-login`.** A basic top-level flow:
  `idp-detect-existing-broker-user` (REQUIRED), `idp-confirm-link` (REQUIRED), then
  the subflow `learnstack-first-broker-reauthentication` (REQUIRED) with
  `idp-username-password-form` (REQUIRED) and the subflow
  `learnstack-first-broker-conditional-otp` (CONDITIONAL) with
  `conditional-user-configured` and `auth-otp-form` (both REQUIRED). There is no
  create-user, review-profile, email-verification or auto-link step. An asserted
  address with no existing account ends in the provider's closed error and creates
  no user; a different existing definition refuses with `flow_conflict`.
- **`idp_link` disabled.** The application-initiated linking action cannot be
  started with `kc_action`. Declaring required actions in an import replaces the
  stock list, so the export declares the complete pinned 26.7.5 list with only
  `idp_link` changed.
- **`idp` ID-token claim.** `learnstack-web` carries the
  `learnstack-identity-provider` user-session-note mapper: note `identity_provider`
  to claim `idp`, in the ID token only. Any other emitter of `idp` refuses with
  `mapper_conflict`.
- **`federation.test_record` optional scope** ([ADR-0099 Amendment 6](../../docs/decisions/0099-confined-tenant-federation.md#amendment-6--host-alias-carrier-and-test-record-carrier-2026-11-14)).
  A client scope with no mappers and `include.in.token.scope=true`, attached to
  `learnstack-web` as optional only. The BFF requests it only in the administrator's
  `federation_test` authorization, so only that token can record a test result;
  ordinary sign-in tokens never carry it. Reconciliation creates the scope on a warm
  realm, retains an exact existing one, and refuses (`mapper_conflict`) a differing
  definition, any mapper on it, or its attachment as a default scope.
- **Retired account clients.** See below.

**Sign-in option.** While a tenant's connection is Active and entitled, the BFF
sign-in page offers "Sign in with {displayName}" and starts that sign-in with
`kc_idp_hint` set server-side to the tenant's alias. The broker stays `hideOnLogin`,
so the provider's own login page never lists it.

**Delegation.** Whoever controls a tenant's identity provider can sign in as any
account linked to it, and can then use Keycloak's credential and OTP actions to add
local credentials to that account; link-only is not a boundary against that
controller. A person with memberships in several tenants should link only an identity
provider whose controller they trust with all of them, as Studio says beside the
single sign-on form. There is no self-unlink; removal is account review
([ADR-0099 § Linking](../../docs/decisions/0099-confined-tenant-federation.md#linking-email-trust-and-mfa)).

**Interrupted creation.** The first-broker flow (a flow, its subflows and their
requirements) and the federation admin client (the client, its service-account
detachment and its mappings) are created in several requests, and reconciliation
never overwrites what it finds. A fault in the middle leaves a partial flow or client
that the next run refuses (`flow_conflict` or `readback_conflict`) and `make seed`
and `make demo` stop. Recovery is deliberate and manual: delete only that partial
flow or client in the Admin Console (or with `DELETE
/admin/realms/learnstack/authentication/flows/{id}` and
`DELETE /admin/realms/learnstack/clients/{id}`), then rerun reconciliation. A
recreated client takes its secret from `KEYCLOAK_FEDERATION_ADMIN_SECRET`; nothing is
rotated.

The pinned names (`idp-detect-existing-broker-user`, `idp-confirm-link`,
`idp-username-password-form`, `conditional-user-configured`, `auth-otp-form`, the
`idp_link` alias and the Admin flow-execution endpoints) were verified against the
26.7.5 image and sources; the Phase 03 delivery log records how.

### Account self-service retirement

The `account` and `account-console` clients are disabled, and `manage-account`
and `manage-account-links` are removed from `default-roles-learnstack` and from the
four development personas. Password change, profile editing, linked-account
self-service and the Account REST API are no longer available to any realm user;
credential recovery uses the provider's reset-credentials flow. There is no
self-unlink path.

On a warm realm, reconciliation disables both clients with a partial client update
that carries their web origins and resource-server flag, detaches the two roles
from the default role's composites and each persona's direct grants, and changes
nothing else on those clients, their roles or the console's scope graph. A retired
role reachable through a group or another composite refuses before any write
(`unsupported`). Registered accounts lose console access through the default role;
the development personas lose it on their next reconciliation.

### Operator egress allow-list

The API's guarded egress fetcher admits only public, globally routable HTTPS hosts
on port 443 for tenant-supplied discovery, JWKS and SAML metadata URLs. A tenant
IdP on a private network or a non-443 port is admitted only by naming it in the
API configuration `Federation__Egress__AllowedHosts__<n>`: exact `host` (port 443)
or `host:port`, no wildcard, scheme, path or IP literal, at most 64 entries. The
API refuses an invalid entry at startup. Tenant input never extends the list. An
entry admits that host for every tenant, and widens only two rules: the port, and
private addresses (RFC 1918 IPv4 and unique-local IPv6). Loopback, link-local
(including cloud metadata), IPv4-mapped or -compatible IPv6 and every other
reserved class still refuse for a listed host, and an internationalized host name
refuses; enter its ASCII (punycode) form
([ADR-0099 Amendment 5](../../docs/decisions/0099-confined-tenant-federation.md#amendment-5--step-3-review-egress-adapter-and-linking-decisions-2026-11-14)).
Keycloak's own later calls to the configured token and JWKS endpoints follow DNS;
production egress policy for the Keycloak process belongs to Phase 11.

## Account removal client

[ADR-0107 § 7](../../docs/decisions/0107-data-request-fulfillment-and-account-closure.md)
adds `learnstack-account-removal`, the confidential service client the API's confined
account-removal adapter alone uses, and only in the last step of a global account
closure. It has the same shape as the
[federation administration client](#federation-administration-client): no browser,
password, implicit or full-scope flow, no default or optional client scopes, one local
mapper that emits only `realm-management` roles into access tokens, and exactly the
`realm-management/manage-users` role as its role and scope binding. The pinned
provider's automatic `service_account` scope, default realm-role assignment and
default-group memberships are removed from a newly created client only.

**That role is realm-wide and is not only deletion.** `manage-users` can create and
update users, set their attributes and required actions, and reset their credentials,
in the one realm every tenant shares. A leaked secret therefore reaches every tenant's
users. The adapter confines what LearnStack sends (one DELETE of one validated user
identifier), not what the credential could do. The
[runbook](../../docs/runbooks/account-removal-client.md) owns the blast radius,
rotation and leak response.

- **Secret.** The export carries only the placeholder
  `${KEYCLOAK_ACCOUNT_REMOVAL_SECRET}`. Compose requires the variable (`:?`), and the
  selected private environment must declare `KEYCLOAK_ACCOUNT_REMOVAL_SECRET` exactly
  once. Local preflight requires at least 16 characters and at most 256 UTF-8
  bytes across seed, reconciliation and managed API launchers. It rejects
  control characters, the provider's mask literal `**********` and the `${` prefix.
  Seed, demo and reconciliation also reject reuse of web, admin, event-reader
  or federation admin secrets.
  Reconciliation refuses with `missing_account_removal_secret` when it is absent.
  An existing private `.env` must add it before `make dev` will start: compose's `:?`
  guard stops the provider without it. It should also add the same value as
  `AccountRemoval__ClientSecret`; nothing stops `make dev` without it, but the API then
  keeps the refusing default and refuses every first Begin of a closure. Reconciliation
  refuses a different value.
- **API.** The API reads the same value as `AccountRemoval__ClientSecret`. When the
  private file declares both, they must be identical. Without the API value the port
  keeps its fail-closed default and refuses every call; nothing reaches the provider.
  The managed launcher behind `make public-api` and `make demo` passes
  `AccountRemoval__ClientSecret` only to the API. Nonempty values from the root
  file, web projection and process environment must agree. The launcher rejects
  values over 256 UTF-8 bytes. Demo preflight checks this limit before local
  preparation, which also checks the open root file before writing it.
  The real-provider proof runs against the test fixtures.
- **Continuity.** Reconciliation creates the client on a realm that lacks it and
  verifies an existing one exactly. An existing secret that differs refuses with
  `secret_conflict`; an extra role, scope, mapper or flow refuses too. Nothing is
  rotated, repaired or deleted. A partial client left by a fault is deleted by hand
  in the Admin Console and recreated by the next run, as for the federation client.
- **Token.** The adapter refuses any token that is not from this client, this realm
  and exactly `manage-users`, before any Admin call.

## What does not live here

- Production realm configuration: Phase 11 provisioning owns it; these JSONs are
  local fixtures, not a production source of truth.
- Application `User`, membership, role, permission and invitation state: Phase 03
  owns it in LearnStack; the provider export supplies authentication only.
- BFF cookie/session custody, CSRF, callback and logout implementation: P02b-7,
  extended by Phase 03's bounded invitation journey. Phase 06 owns the broader
  browser automation suite.
