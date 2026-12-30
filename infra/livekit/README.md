# LiveKit OSS + Coturn (Dev)

Local development uses LiveKit OSS and standalone Coturn.
[Phase 08c](../../docs/roadmap/phase-08c-classroom.md#deployment-posture-which-livekit-and-when)
starts the hosted classroom on LiveKit Cloud and owns the trigger for
self-hosting. The planned .NET adapter uses `ILiveClassProvider` under
[ADR-0005](../../docs/decisions/0005-live-classroom-media-stack.md).

## Access

| Endpoint | Address | Purpose |
|----------|---------|---------|
| WebSocket signaling | `ws://localhost:7880` | LiveKit client connects here for room join + signaling |
| TCP fallback | `tcp://localhost:7881` | WebRTC TCP fallback when UDP is blocked |
| WebRTC media | UDP `50000-50100` | LiveKit media plane |
| STUN/TURN (Coturn) | `udp/tcp://localhost:3478` | NAT reflexive-address + media relay |
| Relay range (Coturn) | UDP `49152-49200` | TURN relay port range (dev: narrowed from production) |

## Dev API key

[Compose](../compose/dev.yml) supplies the `LIVEKIT_KEYS` map from
`LIVEKIT_API_KEY` and `LIVEKIT_API_SECRET`. The local defaults are

| Key | Secret |
|-----|--------|
| `devkey` | `devsecret-32-byte-min-length-padding-xyz` |

The secret padding satisfies LiveKit's >= 32-byte requirement. Production
key/secret pairs come from Vault via `ISecretProvider` per
[Standards 12 § Secrets Management](../../docs/standards/12-infrastructure.md);
do not reuse these strings.

## Dev Coturn credentials

| User | Password |
|------|----------|
| `devuser` | `devsecret` |

Compose renders `COTURN_USER` and `COTURN_PASSWORD` into the `coturn-local`
file. [Local credential rules](../compose/README.md#dev-credentials-are-dev-credentials)
apply to both services. Standalone Coturn denies multicast, loopback,
private, shared and link-local peer addresses. Local TURN has no certificate,
so TLS and DTLS listeners are disabled. LiveKit's built-in TURN is also disabled.
Phase 08c owns per-session credentials and production relay addressing.
Keep IPv6 loopback as a single denied address (`::1`). In the pinned image
a range starting at `::` also rejects public IPv4 peers. Use the
[relay check](../compose/README.md#live-media-phase-01-packet-5) after changing this policy.

## How LearnStack uses LiveKit

The full integration arrives in Phase 08c. Summary:

- **`ILiveClassProvider`** abstraction in `LearnStack.Application.Contracts`;
  LiveKit-specific implementation in `LearnStack.Infrastructure.LiveClassroom.LiveKit`.
- **Token issuance** happens server-side from `learnstack-api` using the dev
  key above; tokens scoped per `(tenant_id, session_id, user_id)` with a
  short TTL.
- **Recording** consumes LiveKit Egress (separate service, lands in
  Phase 08c) writing to SeaweedFS via the existing storage provider abstraction.
  Recording is **tenant-configurable** and **consent-aware** per ADR-0005 +
  [16-media-pipeline.md](../../docs/architecture/16-media-pipeline.md).
- **Cost metrics** (participant minutes, bandwidth, recording minutes)
  surface in the Phase 09 analytics pipeline.

## What does NOT live here

- LiveKit Egress (recording) — Phase 08c.
- Production TLS cert provisioning — ADR-0022 + the same Let's Encrypt
  adapter family APISIX uses.
- Custom WebRTC SFU — explicitly out of scope per ADR-0005 + ADR-0018.
- LiveKit Cloud credentials and production configuration.
