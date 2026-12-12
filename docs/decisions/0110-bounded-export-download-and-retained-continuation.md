# ADR-0110: Bounded Export Download and Retained Continuation

## Status

Accepted — 2026-12-12, with the maintainer's review corrections.

**Date:** 2026-12-12
**Deciders:** @cemil

## Decision Drivers

- A 64 MiB export currently requires 512 reads. The shared visitor quota
  permits 60 API requests per minute and the retained entry lasts five
  minutes from sign-in.
- Existing encrypted artifacts, ticket custody and old clients must work.
- A user needs enough time to navigate with a keyboard or screen reader.
  Continuing on a shared device must verify the person at the keyboard.

## Considered Options

1. **Bounded batches and an untimed preparation page with interactive
   re-entry** (chosen). Retain the stored chunks and short authorization.
2. **Higher shared quotas or unbounded streaming**. This weakens bounds on
   shared API capacity.
3. **Extend with the existing refresh credential**. A visitor at the
   same browser can use that credential without proving user presence.
4. **Lower the artifact ceiling**. This removes access to larger exports.

## Decision

LearnStack reads up to eight existing chunks per API call on explicit live
and retained subject operations. A relay belongs to one authorization.
Retained consent and data requests offer untimed, non-personal navigation
and preparation. Their Continue action requires freshly verified
interactive authentication before reopening a personal view.

## Context

### Download contract

Add `POST /api/v1/identity/me/data-requests/{id}/artifact/chunk-batches`
and `POST /api/v1/identity/data-request-entry/chunk-batches`, with separate
closed operation descriptors sharing the existing live and retained ticket
admission respectively. The body carries the existing opaque ticket, start
index and count from one to eight. The retained operation also requires its
existing exact group admission. Each call uses one visitor and peer permit.
Existing single-chunk paths, schemas and policy ceilings remain in force.

Preserve 128 KiB encrypted storage chunks and their associated data.
Eight chunks bound plaintext at 1 MiB and require at most 64 reads for
64 MiB. Their Base64 JSON payload is at most 1,398,112 bytes before the
envelope, leaving headroom within 1.5 MiB. A sixteen-chunk response would
exceed that cap. The final batch may be shorter. The API response writer,
SDK parser and the native API transport allow 1.5 MiB only on those two
operations. All other response limits remain in force. The API, Security
and Frontend Architecture Standards own the additive census and the
transport configuration.

Validate subject, group, ticket binding, range and artifact state for
the whole batch. A corrupt or refused chunk yields no plaintext from that
batch. Consume the final ticket only after the entire final batch has
been obtained. No plaintext is written before the owner transaction and
required audit have committed. The BFF bounds concurrent buffers to one
batch and one backpressured write. It retries the same unconsumed batch
on a retryable 429 or 503 within the current authorization. Release owned
plaintext and wire buffers after use.

The single exact-length attachment streams after the first verified batch.
A later error aborts it and the browser must report the transfer failed,
never as a completed file. A browser may retain temporary partial bytes.
Restart explicitly from the beginning after reauthentication if needed.
No relay moves between owners. Continuation mints no export ticket and
retired BFF handles abort their relays. The old credential and ticket
retain only their pre-existing effective expiry for direct API validation.
A new owner requires a changed, validated access-credential digest, so
old tickets fail there. The three open tickets per binding and twenty
per artifact remain the limits. A binding limit points to expiry/retry,
and exhausted artifact quota points to a new export.

### Retained activity and fresh authorization

Keep the five-minute authorization cap for each retained owner. Provide a
fixed, accessible, untimed page for public instructions and safe activity
preparation. It carries no record, selected group, previous result, ticket,
consent value or pending action. At expiry the personal view is withheld
and the same safe navigation is available. Use the live session's
two-minute warning pattern against effective expiry when that lead time
exists, plus usable navigation arriving later or without JavaScript.

Add the closed native-only
`POST /api/auth/entry/continue` for the `__Host-ls-entry` owner. Require
exact Origin and CSRF. The owner creates a one-use short-lived challenge
bound to the browser, independently verified host and prior subject.
Use OIDC state, nonce, PKCE, `prompt=login`, `max_age=0`, and require
verified fresh interactive authentication with `auth_time` at or after
challenge issuance and the same issuer and subject. A broker must prove
fresh user authentication under its accepted assurance contract. A
provider session or refresh alone gives no continuation. Failed or
unprovable presence yields fixed safe sign-in without carrying prior state.
Publishing the new owner retires the prior BFF owner and its responses.
The existing native and API retained admission modes remain authoritative.
The native continuation is a BFF auth operation in its closed route census,
not a new API data-request purpose or permission.

The activity shell has no time limit or repeat-entry counter. Fresh
authorizations each get their own short deadline and reach the existing
retained data and consent views after revalidation. Live session idle and
absolute limits do not transfer between owner modes. Do not count repeated
interactive logins as time extensions for WCAG 2.2.1. Qualify the untimed
preparation and the minimum security-critical timed part separately, with
actual keyboard and assistive-technology evidence before C20 acceptance.

### Retained organization label

`ReadRetainedDataRequestScopeLabel` maps
`GET /api/v1/identity/data-request-entry/scope-label`. The existing
retained exact-group witness must be established by
`fn_identity_own_data_request_scopes` before calling the Tenancy-owned
`IRetainedOrganizationLabelReader` application contract. Only the witnessed
organization is read with the announced scope. Return the display name
alone, or null for the tenant-wide group or an unavailable name. Use a
localized fallback. Require the closed own retained read policy and a MUST
sensitive read. Keep the legacy two-field response and regenerate the SDK
for the new operation.

## Consequences

- A maximum-size download can finish during one retained authorization at
  the tested bandwidth and quotas.
- Personal entry requires interaction at renewal. Public instructions and
  fresh sign-in remain reachable independently of the previous owner.
- New bounded native and API paths require closed route, audit,
  permission and request-purpose censuses where applicable.

## Implementation Notes

- Test a stored old artifact, actual 64 MiB, short/final batches, the BFF
  cap, corruption with zero writes from that batch, 429/503 retry, ticket
  limits, expiry, independent actors and stalled clients. Run native HTTPS,
  app-role PostgreSQL, pinned Keycloak and real browser interrupted download
  evidence. Verify cleanup, exact length and digest on success.
- Qualify real interactive and same-device SSO negative controls, wrong
  subject/host, stale/short authenticated time, expired/spent challenge,
  distinct new credential, old ticket, log/response isolation,
  non-JavaScript navigation and the late-warning path. Record the manual
  English/Turkish keyboard, focus and screen-reader evidence.
- This replaces the single-chunk-only retrieval rule of ADR-0107 § 4 for
  the named new routes and extends the retained entry of ADR-0095 and
  ADR-0106 § 9. It adds one bounded native transport exception under
  ADR-0079. Standard 07 owns response bounds and route inventory. Standard
  11 owns admission, credential renewal and the owned operation census.
  ADR-0064 visitor and peer quotas and existing ordinary BFF lifetime
  policies apply to their current subjects.

## References

- [ADR-0064](0064-tenant-api-authentication-boundary.md)
- [ADR-0070](0070-owned-tenant-bff-sessions.md)
- [ADR-0078](0078-native-session-scope-and-self-entry.md)
- [ADR-0079](0079-bounded-identity-administration.md)
- [ADR-0095](0095-revision-pinned-membership-custom-fields.md)
- [ADR-0106](0106-subject-data-requests-authority-and-status.md)
- [ADR-0107](0107-data-request-fulfillment-and-account-closure.md)
- [Frontend Architecture Standards](../standards/07-frontend-architecture.md)
- [Security Standards](../standards/11-security.md)
- [Audit Coverage](../standards/18-audit-coverage.md)
- [Data export capacity](../runbooks/data-export.md#capacity)
- [Accessibility Standards](../standards/16-accessibility.md#time-based-content)
- [WCAG 2.2.1 Timing Adjustable](https://www.w3.org/WAI/WCAG22/Understanding/timing-adjustable)
