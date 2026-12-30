---
name: add-feature-gated-ui
description: >
  Plan Phase 06 UI for effective feature flags, limit displays and localized
  recovery in apps/web. Use for entitlement-aware navigation and actions.
  The SDK has no entitlement hooks today. Use the existing authentication and
  permission workflow for protected pages.
---

# Planning feature-gated UI

## Purpose

Plan the [Phase 06 UI](../../../docs/architecture/14-frontend-architecture.md#entitlement-aware-ui)
against the [feature catalogue](../../../docs/architecture/21-feature-flags.md).
The current [SDK exports](../../../frontend/packages/sdk/package.json)
provide no entitlement read, hooks or change stream.

## When to use

- A feature or numeric allowance changes which controls a user can see.
- An authorized operator needs guidance after a hard limit blocks an action.

## When not to use

- For authentication or permission checks, follow the
  [protected route workflow](../add-frontend-route/SKILL.md#step-5-authentication--permission-gating).
- For a new backend key, follow [add-feature-key](../add-feature-key/SKILL.md).
- A protected page alone creates no requirement for an entitlement transport.

## Inputs

| Input | Required evidence |
|-------|-------------------|
| Feature or limit | Registry entry, source, fallback and any named killswitch |
| Operation | Consumer, API enforcement and applicable permissions |
| Surface | Affected navigation, action or usage display and recovery destination |

## Workflow

### Step 1 — Verify the read contract

Check the [Phase 06 plan](../../../docs/roadmap/phase-06-renderer-admin-studio.md)
and the actual API, SDK and BFF operations. Require the approved contract
before implementing a consumer. Use the server's effective answer through
`IFeatureFlags`. The provider owns the plan projection and storage.
A descriptor can name a killswitch that overrides an enabled feature.
See [ADR-0045](../../../docs/decisions/0045-entitlement-and-feature-flag-socket.md).

### Step 2 — Choose a display

- Hide unavailable features. A false result alone cannot tell the user
  which policy or switch caused it.
- For an unlimited allowance (`-1`), omit a percentage meter. For a denied
  allowance (`0`), show the applicable restriction. For a positive allowance,
  display the current value and maximum with an accessible label. Pair the
  warning at 80% and danger at 95% with text.
- Allow the operation at a soft limit and explain the usage. Each feature
  owns enforcement and tests for its hard limit at the API.

### Step 3 — Handle the response

Use the selected SDK operation's typed result. Map a verified HTTP 403
`limit_exceeded` to local translations. Keep a permission refusal and a
temporary outage distinct. Offer plan management only to an authorized
operator using an approved Hub link or Self-Hosted support channel.
Keep the user's work available on refusal.

Follow the [server freshness contract](../../../docs/architecture/24-learnstack-hub.md#cache-ttl).
A stale client view cannot authorize an action.

## Validation

- Prove a disabled feature is absent from navigation and keyboard order.
- Exercise the named killswitch independently of the plan and the permission.
- Check both sentinels, warning thresholds, soft and hard outcomes and
  localized recovery with and without a plan link.
- Test an already-open page when the server refuses a previously available action.

## Common pitfalls

- Inferring effective access from the purchased plan or an SDK session.
- Computing a percentage with zero or a negative denominator.
- Rendering a server-supplied detail string or trusting an arbitrary upgrade URL.
- Assuming a browser event stream, a fixed refresh delay or an unexported SDK hook.
