# `@learnstack/web`

The LearnStack Next.js product app houses localized institution sites, Studio and
learner account surfaces. The proposed marketplace uses the single-app approach
in [ADR-0009](../../../docs/decisions/0009-frontend-single-app-first.md). The Hub
operator portal lives in the separate `learnstack-hub` repository.

## Route Groups

Route groups organize files without changing URLs. These are the existing
route families and their planned extensions.

| Route group                           | URL prefix                   | Scope                                                                                                                                       |
| ------------------------------------- | ---------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------- |
| `(public)/[locale]/courses/`          | `/{locale}/courses`          | Localized institution catalog, course and lesson pages.                                                                                     |
| `(public)/[locale]/status/not-found/` | `/{locale}/status/not-found` | Localized fixed 404 recovery page.                                                                                                          |
| `(studio)/studio/`                    | `/studio`                    | Protected tenant administration. Phase 06 adds full content and media authoring.                                                            |
| `(portal)/portal/`                    | `/portal`                    | Protected account surfaces. Phase 06 owns the shared learner and instructor foundation. Phase 07 builds the enrolled curriculum experience. |
| `api/`                                | `/api/healthz`               | Exact infrastructure health route.                                                                                                          |

Phase 09a owns the decisions on marketplace host and route admission, listing
projection and session authority. Institution routes use the tenant-scoped
contracts described in this document.
[Pilot decisions](../../../docs/roadmap/phase-09a-course-marketplace-pilot.md#decision-register)

The closed `/api/auth/*` protocol runs in native middleware under ADR-0070;
there is no general `/api/*` proxy or browser-to-backend bearer forwarding.

Only `/_next/` resources and the exact `/api/healthz` and `/favicon.ico` paths
bypass the middleware matcher. Files in `public/` have no blanket exemption.
Before adding one, specify its exact path and caching rules at ingress and
in the matcher, with positive and negative route tests. Keep all other requests
behind tenant and locale admission.

Studio and Portal await native admission and render recovery copy in the admitted
page locale. Their forms arrive in the visible document, outside a route loading
boundary, so even large profiles remain usable when JavaScript is disabled.
A protected retry reloads the document to obtain a fresh snapshot and form keys.
A client error without a layout falls back to a small English or Turkish recovery
message, with English as the default when no document language is available.

### Custom field submissions

Member and Studio editors use the same immutable schema to interpret positional
controls. A native post carries short names such as `answer_0_2_6` and opaque
option indices such as `c10`. An enhanced post sends the compact patch instead.
Both paths keep the 16 KiB encoded request and 4 KiB patch limits. A page opened
before the name change can still submit the previous spelling. A submission
cannot mix the two sets of control names.

Validation identifies the first active answer that needs attention. The message
links to that control, which retains its hint and the submitted value. Opening
the link expands a collapsed group. No answer is copied to browser storage.
Structural edits in Studio, including deleting a choice before typing anything,
participate in the same unsaved-change warning as text edits.

## Optional tenant sign-in

Optional provider-driven logout uses the callback-only TLS listener in the same
managed native child. It defaults disabled. Follow the
[realm setup recipe](../../../infra/keycloak/README.md#native-back-channel-logout)
for explicit `LEARNSTACK_BFF_BACKCHANNEL_*` values, `make backchannel-tls`, the
public callback CA mounted into Keycloak and the separate public root verifying
the existing native `localhost` certificate. Normal `make seed`/`make demo` and
development watch use this setup. The ordinary web listener remains loopback.
[Security 11](../../../docs/standards/11-security.md#native-back-channel-logout)
owns limits and outage behavior; the recipe also covers actual managed-family
restart and session loss. Never use a TLS bypass or clear retained fences to
recover saturation.

First complete the root [HTTPS Quickstart](../../../README.md#quickstart), start
the selected infrastructure with `make dev`, and converge it with `make seed`.
Keep the API running through `make public-api`. On the default development
stack, the BFF issuer is `http://localhost:8080/realms/learnstack`; it must exactly
match the tenant API's configured issuer, including scheme, port and path. A
different selected provider port needs the same explicit change in both owners.

[ADR-0070](../../../docs/decisions/0070-owned-tenant-bff-sessions.md) selects a
native openid-client session owner. Set `LEARNSTACK_BFF_ENABLED=true`, a canonical
`LEARNSTACK_BFF_ISSUER` in `/realms/learnstack`, and the existing confidential
`KEYCLOAK_WEB_CLIENT_SECRET`. Enabled native mode also requires the API-matching
stable `Identity__AuthorityId` and `Identity__NativeSession__CurrentSecret`: a
separate, canonical base64url encoding of 32 random bytes. This native source
secret differs from the public hop secret; both remain server-only. Root `.env`, optional web `.env.local` and process
values must agree. To enable sign-in, change the root example's existing `false`
to `true` and make every supplied process/web projection match; a web value does
not override the root source. The optional web `.env.local` is unnecessary and
can be omitted. A web/process projection declaring `Identity__AuthorityId` also
replicates the matching `Authentication__Tenant__Issuer` when used by the local
API launcher; its existing issuer/authority pair rule remains atomic. Enabled mode requires regular, single-link, owner-private
source files (`chmod 600`); startup never repairs permissions or rotates secrets.
Existing source files must always be regular, nonsymlink, valid bounded files,
including in public-only mode; unsafe input is refused rather than ignored.
Next may load `.env.local` values into its server process environment. That file
does not hide a secret from server code; never use a `NEXT_PUBLIC_` alias or pass
credentials into client configuration.
`make public-web` permits a loopback HTTP development issuer. Production web
requires HTTPS and normal certificate verification. Both modes discover the
provider lazily, without a startup network dependency.

The native process suppresses Next's automatic request/fetch logs and development
performance trace events before importing the framework. This covers public
requests too: raw callback/logout query values must not enter `.next/trace` or
console output. The separately invoked production build keeps its build traces;
API/business telemetry is unchanged. Requalify the pinned threshold seam and its
real development canary/counter-control whenever Next changes.

Absent/false opt-in keeps the anonymous renderer independent of Keycloak. Auth
paths then return 404; `/studio` and `/portal` return a localized unavailable
document with 503. Enabled mode exposes the closed `/api/auth` actions in native
middleware and requires a session for those two shells. The shells show the
AccountSite projection; the selected administration and profile screens use the
separately admitted operation snapshots described below.

[ADR-0078](../../../docs/decisions/0078-native-session-scope-and-self-entry.md)
separates the verified provider identity from API-admitted application scope.
Callback publishes a five-minute entry cookie, and explicit context confirmation
obtains the audited admission and AccountSite witness before a tenant session.
Tenant-wide management uses the exact `manage.demo-english.learnstack.local` and
`manage.demo-yoga.learnstack.local` mappings/callbacks; public Yoga retains its
branch mapping. Creation is opt-in at the API and creates neither Membership nor
session. Ordinary refresh rechecks self association and the existing scope; it
never dispatches the admission POST.

[ADR-0079](../../../docs/decisions/0079-bounded-identity-administration.md)
confines native administration to generated operations under the current
credential owner, exact forms and same-origin/CSRF controls. Protected page results must be loaded by the native response owner before streaming;
RSC may consume only the admitted immutable snapshot, and `auth()` remains a read-only
session projection. Authorization/evidence database connection strings
remain API-only. The [Phase 03 Status block](../../../docs/roadmap/phase-03-identity-admin.md)
owns implementation and qualification, including the selected screen work.

Under [ADR-0070](../../../docs/decisions/0070-owned-tenant-bff-sessions.md), a
qualifying same-host document GET carrying a session counts as activity even
on a public page. Native admission revalidates AccountSite and may refresh a
near-expiry token before sliding idle expiry. The read has a ten-second limit.
Public requests without a session skip that call. HEAD and prefetch requests
are passive and do not extend the session.

The browser receives only host-only opaque cookies and a safe session projection.
The warning uses the actual effective expiry; an explicit extension refreshes the
provider and reports an unchanged deadline honestly. Logout revokes locally first;
other institution tabs sharing provider SSO may need to sign in again. Ordinary
document anchors and a pre-navigation history veil require fresh admission when
returning to a protected document. `TenantBffSessionTests` owns the real warm
Keycloak/native BFF/application-role API journey and the separate actual HTTPS
browser cookie/history proof. The browser case uses fake grants/API, observes
natural persisted restores separately and kills a copied history-reload removal
with an explicit persisted-event control. It does not claim a full browser OIDC
journey, a universal browser cache or a new assistive-technology result.

With JavaScript enabled, edits made before hydration also trigger the navigation
warning. Submitting one form still warns about other edited forms. Choosing
to stay or cancelling a submission during validation keeps every draft and
its warning until the protected page expires or is replaced. If a profile and its consent history exceed
the combined document allowance, the profile offers the separate consent
history page for that membership. A new sign-in may be required. Granting
consent uses an enabled authored language. Earlier evidence remains readable in
the language of the original notice.
[Form and consent rules](../../../docs/standards/07-frontend-architecture.md)

The guarded frontend test entry compiles current native web and authenticated SDK
sources first. Docker execution uses the same explicit preparation, then builds
the copied current native and Next sources in its owned temporary directory.
Fixture IPC carries private configuration and responses only between owning test
processes; retained results contain closed outcomes, counts and timings. No
application test route, provider transport override or system trust installation
is added.

To return to public-only operation, set `LEARNSTACK_BFF_ENABLED=false` in every
supplied configuration source and restart the native web process. This removes
the volatile sessions; it does not undo development provider-event storage or
other reconciled realm settings.

Restart signs users out. One native process owns the session store; deploying
multiple web instances requires the distributed adapter and qualification owned
by Phase 11. [Security 11](../../../docs/standards/11-security.md#tenant-bff-sessions)
owns limits, custody and ongoing rules.

The qualified environment uses the private native listener and pinned tenant
development realm. Accepting an HTTPS issuer in a production web build is a
transport requirement, not a production-readiness claim; Phase 11 owns that
qualification. Pending sign-in limits count canonical verified visitor IPs,
not IPv6 prefixes or people. Different addresses can fill the global allowance;
a reverse proxy sharing one socket peer can instead share one source allowance.

P02d-4 delivers the API reads; P02d-5 delivers live bootstrap and membership-first
entry under [ADR-0053](../../../docs/decisions/0053-trusted-public-server-rendering.md).
`/` redirects through live default-locale admission; it is not a placeholder page.
Exact scaffold roots continue only after bootstrap; enabled locale membership takes
precedence. P02d-6 implements localized catalog/course/lesson pages, ordered
plain-text presentation, safe four-color themes and G40 page states. Its
[product closeout](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-6-step-4-product-proof-and-accessibility-closeout)
records completed verification, reviews and scoped browser/VoiceOver observations.
P6 is complete and merged through PR #27 on 2026-10-10; its
[merge closeout](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-6-merge-and-closeout-2026-10-10)
owns final verification. P7's shared demo/browser package was approved on
2026-10-11, together with ADR-0056. The shared local/CI lifecycle and narrow
Playwright library proof are delivered: nine seeded pages and 27 Lighthouse audits.
The [Step 3 record](../../../docs/roadmap/phase-02d-delivery-log.md#p02d-7-step-3--browser-and-audit-proof-2026-10-11)
owns local execution and reviews; the packet's Step 4 record and CONTRIBUTING own
real CI receipts and required-check activation. Phase 06 retains the broader
Playwright Test/axe suite.

There is **no `extensions/` folder for vertical-provided components** — per
[ADR-0018](../../../docs/decisions/0018-tenant-driven-customization-model.md),
tenant-specific renderers are composite renderer keys resolved by
[`src/lib/customization/`](src/lib/customization/) against a closed set.

## Invitations

[ADR-0093](../../../docs/decisions/0093-verified-invitation-acceptance-and-handoff.md)
adds the bounded invitation experience to the native owner. The
[Phase 03 Status block](../../../docs/roadmap/phase-03-identity-admin.md) records
implementation and qualification. Its exact routes, private custody and
publication rules live in
[Frontend Architecture](../../../docs/standards/07-frontend-architecture.md#verified-invitation-experience).

- Studio invitation forms use the current admitted tenant or branch. Create
  queues automatic email; it does not return a link for the administrator to
  share. Reissue explicitly replaces the code. An old message may still arrive
  and unresolved old work retains capacity.
- Queueing, SMTP submission acceptance and membership acceptance are different
  outcomes. SMTP acceptance does not mean inbox delivery. Already-member
  acceptance preserves the existing Roles and profile; the displayed Role is
  the offered Role, not evidence of an assignment change.
- The email opens `/invitations` with its code only in the fragment. The minimal
  native landing removes the fragment before capture and precedes Next/RSC.
  For JavaScript-disabled use, open the clean `/invitations` address and paste
  the separately supplied code. No-JavaScript navigation cannot itself scrub
  an existing fragment.
- Signin, explicit application-account creation, email verification, invitation
  acceptance and tenant-session admission are separate steps. A wrong live
  account is not silently replaced. After a lost result, use the explicit
  original-result recovery; reopening the email recovers lost volatile custody.

The API requires the operator-configured
[invitation SMTP settings and key ring](../../../docs/modules/identity/providers.md#configuration-surface-and-source-bindings).
Keycloak's verification sender is separate; complete its
[verification setup](../../../infra/keycloak/README.md#invitation-email-and-recipient-verification)
as well. A working login with an unverified seed account or a configured
invitation sender does not qualify a real new-user verification journey.

## Customization Runtime (ADR-0018)

[`src/lib/customization/`](src/lib/customization/) resolves a built-in descriptor
with `resolveRendererKey({ key, schemaVersion })`. All current primitive and
composite keys support version 1. The result identifies the key and version or
reports `unknown-key` or `unknown-version`. The
[Phase 04 CMS](../../../docs/roadmap/phase-04-cms-media-pages.md) renderer
owns the two fallback components specified in
[ADR-0013](../../../docs/decisions/0013-page-block-schema-versioning.md).
A tenant's own block key and version must be resolved separately before
choosing the built-in descriptor. Tenant-specific names such as
`english.vocabulary-list` and `yoga.asana-card` cannot register components.

The current public catalog uses API-resolved plain text. The
[Phase 04 CMS](../../../docs/roadmap/phase-04-cms-media-pages.md) owns the
first page-block renderer. Before enabling `markdown` or `embed-html`, route
all generated markup through a reviewed allowlist sanitizer covering elements,
attributes and URL schemes. Keep direct `dangerouslySetInnerHTML` forbidden.

## Frontend test prerequisites

The web suite uses a POSIX host with `/bin/bash`, `sh`, `awk`, `git`, `make`,
`openssl` and `mkfifo` in addition to the root toolchain. These executables
support real child processes, TLS fixtures, file-type checks and build tests.
Tool dependencies are pinned in the manifest and frozen lockfile.

The lint census and runtime tests cover the JavaScript scripts. The
`scripts/*.d.mts` files are hand-written declarations. TypeScript checks typed
consumers against those declarations but has no `checkJs` project verifying
the implementations against them. Change declarations, consumers and runtime
tests together. Migrate the shared preset, web lint command and rule fixtures
to ESLint flat config with the Next 16 upgrade, keeping the existing blocking
accessibility, import and transport rules.

## Local Run

```bash
# from the repository root, after the documented hosts/certificate preparation
make demo          # production API + native web; Ctrl+C joins owned processes
# For the default HTTP development issuer, use separate terminals:
# make public-api
# make public-web
```

Follow the root [HTTPS Quickstart](../../../README.md#quickstart) for dependencies,
manual host/CA trust steps and leaf certificate paths. The native ingress binds
IPv4 loopback port 3000 and serves configured hosts over HTTPS. `/api/healthz` is
the exact web health path. The listener allows ten seconds for a TLS handshake,
fifteen seconds for headers and thirty seconds to receive a request. It checks
for incomplete requests every second. Headers are limited to 16 KiB and 128
fields, with one extra field retained by the parser to detect overflow before
dispatch. The paired API origin comes from private local
configuration, never from the visitor's URL. Direct stock `next dev/start` does
not establish trusted provenance and is unsupported.

For the isolated browser/Lighthouse proof, use a fresh checkout without root
`.env`, web `.env.local` or `artifacts/public-demo`:

```bash
(cd frontend && pnpm install --frozen-lockfile)
(cd frontend && pnpm exec playwright install --with-deps chromium)
make demo DEMO_MODE=ci
```

Run these commands from the repository root with Docker and the documented
toolchain available and fixed application/Compose ports free. CI mode generates
private disposable TLS/configuration, uses certificate-specific browser trust and
stops its Keycloak before the product proof. Review the sanitized
`artifacts/public-demo/receipt.json`, 27 JSON/HTML report pairs and browser
screenshots; proof and owned cleanup must both pass. See
[Running tests locally](../../../.claude/skills/run-tests-locally/SKILL.md#public-demo-managed-browser-and-lighthouse)
for artifact freshness and cleanup rules. Local success alone does not establish
required-check activation or a new manual accessibility pass.
