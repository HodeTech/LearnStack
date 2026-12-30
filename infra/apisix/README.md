# APISIX Gateway (Dev)

LearnStack's demand-gated gateway, per
[ADR-0015 (API Gateway: APISIX)](../../docs/decisions/0015-api-gateway-apisix.md).
The current native development ingress runs without it; Phase 11 owns activation
on [ADR-0035's gateway trigger](../../docs/decisions/0035-demand-gated-infrastructure.md#the-gated-set).
File-driven standalone mode — `apisix.yaml` is the only source of truth,
hot-reloaded on file change. No etcd, no Admin API, no dashboard.

## Access

| Endpoint | Address | Purpose |
|----------|---------|---------|
| HTTP gateway | `http://localhost:9080` | Public + authenticated routes (per `apisix.yaml`) |
| HTTPS gateway | `https://localhost:9443` | TLS-terminated routes (no cert in dev) |
| Prometheus metrics | `http://localhost:9091` | Per-route + plugin metrics scraped by Prometheus (Phase 11) |

### TLS termination

Phase 11 must configure and test `Strict-Transport-Security` at the HTTPS
terminating edge before enabling a production gateway. Verify success and
error responses. The API sets HSTS on direct production HTTPS requests.
It does not trust forwarded scheme headers on internal HTTP hops. Keep HSTS
off the certificate-free local HTTP routes.

### Why no Admin API and no dashboard?

APISIX 3.2+ moved file-driven standalone behind `deployment.role:
data_plane`, which **does not expose an Admin API**. The companion
`apisix-dashboard` reads routes from etcd; without etcd it cannot show
anything. Both are intentionally out of this compose stack because
ADR-0015 commits to "standalone YAML hot-reload, no etcd dependency."

`apisix.yaml` is therefore the only place a developer changes routes;
diff-review of that file replaces the dashboard for dev workflow. The
etcd-backed deployment is reconsidered when a real admin-UI requirement
appears, behind its own ADR.

## Plugin chain

`infra/apisix/config.yaml` declares the universe of plugins; routes pick
from it per-request order:

```text
real-ip → cors → openid-connect → limit-req → request-id → proxy-rewrite → upstream
                                                                            ↓
                                                              prometheus (response)
```

Hub internal traffic uses the separate backend mTLS listener under the
[API Gateway topology](../../docs/architecture/30-api-gateway.md#1-topology).

## Routes shipped today (`apisix.yaml`)

| Priority | URI | Methods | Plugin chain | Upstream |
|----------|-----|---------|--------------|----------|
| 400 | `/healthz` | GET | `cors`, `limit-req` (10 r/s), `prometheus` | `host.docker.internal:5080` |
| 200 | `/api/v1/*` | OPTIONS | `cors` only (preflight bypass) | `host.docker.internal:5080` |
| 100 | `/api/v1/*` | GET/POST/PUT/PATCH/DELETE | `cors`, `limit-req` (100 r/s), `request-id`, `prometheus` | `host.docker.internal:5080` |

The catch-all sends requests to the backend's JWT owner. Phase 11
qualifies route-level OIDC against the `learnstack` Keycloak realm before
activation. The scaffold contains no route-level OIDC configuration.

The three routes share an explicit CORS allowlist for the local HTTPS web
listener and the public and management demo origins. Credentialed CORS is
disabled. Browser preflight is separate from backend authentication.

## Upstream addressing — `host.docker.internal:5080`

The .NET API host runs **outside the container network** during active
dev (`dotnet run` on the developer's workstation). Docker Desktop's
`host.docker.internal` alias resolves to the host loopback; the
`extra_hosts: host.docker.internal:host-gateway` entry on the `apisix`
service (via the `*host-gateway` YAML anchor in `dev.yml`) makes the
alias available on Linux too — **no manual override needed**.

When the .NET host moves inside compose in a later environment profile,
the upstream nodes shift to `learnstack-api:5080` — same `apisix.yaml`,
single one-line change.

## Hot-reload

APISIX watches `apisix.yaml` and re-applies the route table on file change.
Phase 11 owns production route lint and the reviewed allowlist.

## Dev posture

No credentials live in this directory — file-driven standalone mode has
no Admin API to protect, no dashboard to log into. The only sensitive
surface is the SSL cert pair that Phase 11 introduces when TLS lands.

## What does NOT live here

- etcd-backed deployment shape — reconsidered behind its own ADR if /
  when a UI-driven admin requirement appears.
- `apisix-dashboard` companion — see "Why no Admin API and no dashboard?"
  above.
- Production TLS cert (Let's Encrypt via the same adapter family ADR-0022
  picks for custom domains) — Phase 11.
- Hub-side APISIX route block (`hub.learnstack.dev`) — Phase 02c, lives in
  the separate `learnstack-hub` repo.
- The .NET `AddJwtBearer` middleware (the backend's defence-in-depth
  JWT validation) — delivered in Phase 02b, independently of this gateway.
- Operator recovery uses the application API decided by
  [ADR-0103](../../docs/decisions/0103-operator-recovery-of-asynchronous-work.md).
