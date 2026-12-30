# Live Classroom Cost Model

This model compares LiveKit Cloud, the initial production target, with
self-hosted LiveKit OSS and a custom WebRTC stack. [Phase 08c](../roadmap/phase-08c-classroom.md#deployment-posture-which-livekit-and-when)
owns the deployment decision.

> **Pricing & rate baseline.** All figures below were derived on **2026-05-14** from:
>
> - LiveKit Cloud public pricing page (Build / Ship / Scale plan tiers, included
>   quotas, overage rates).
> - **Hetzner** Cloud / dedicated server tier pricing (CX / CCX / EX series; 20 TB
>   included monthly egress on most VM tiers).
> - **AWS** EC2 / EBS / S3 list pricing (egress $0.09/GB after the first 100 GB
>   pooled monthly free tier).
> - **Internal salary blend** for the "engineering amortised" line: senior
>   engineer fully-loaded cost ≈ $12k–$18k/month; the custom-Mediasoup row assumes
>   2× FTE for 6 months ramp, then 0.5–1.0 FTE ongoing.
>
> Numbers must be rechecked before any production commitment; the production release
> checklist in [Phase 11](../roadmap/phase-11-production-hardening.md) explicitly
> includes this recheck. Compare these estimates against the
> [Phase 09 cost report](../roadmap/phase-09-billing-integrations-analytics.md#live-classroom-usage-analytics)
> once measured usage is available.

## Three Operating Modes

### 1. LiveKit OSS Self-Hosted

LearnStack runs the LiveKit media server itself, with no LiveKit Cloud fees.

LearnStack owns:

- Compute for the SFU and Egress workers.
- Outbound bandwidth (often the largest single line item).
- TURN/STUN infrastructure (Coturn).
- Valkey for multi-node coordination.
- Object storage for recordings.
- Monitoring, alerting, scaling, regional deployment, incident response.

**When this wins:** when bandwidth pricing is controlled (Hetzner, OVH, Contabo, or bandwidth-included colo), when recording volume is non-trivial, when long-term cost predictability matters, or when compliance requires private infrastructure.

### 2. LiveKit Cloud

Managed by LiveKit Inc, billed on usage.

Primary cost drivers:

- WebRTC participant minutes.
- Downstream data transfer.
- Recording / egress / transcoding minutes.
- Optional AI, transcription, telephony, or agent features.

**When this wins:** very early pilot, no DevOps capacity, unpredictable usage spikes, multi-region requirement before LearnStack is ready to operate multi-region.

### 3. Custom WebRTC Stack (Not on the table)

This would mean building a custom SFU on top of an open-source WebRTC library (Mediasoup, Pion, Janus). We explicitly chose against this; see [ADR 0005](../decisions/0005-live-classroom-media-stack.md). The cost arithmetic is in the comparison below.

## Cost Comparison: Same Usage Across Three Modes

**Workload:** 1,000 learners × 4 sessions per month × 60 minutes × 2 participants (1-on-1) = 480,000 participant minutes, ~3.4 TB downstream bandwidth, no recording.

| Line item | LiveKit Cloud (Ship plan) | LiveKit OSS self-hosted (Hetzner) | LiveKit OSS self-hosted (AWS) | Custom Mediasoup (Hetzner) |
|---|---|---|---|---|
| Base / minutes | $50 + $165 overage | $0 | $0 | $0 |
| Bandwidth | $381 | ~$0 (in plan) | ~$310 | ~$0 (in plan) |
| Compute (SFU + Valkey + TURN) | included | ~$150 | ~$200 | ~$150 |
| Storage (recordings) | included up to 600 min | $5 | $5 | $5 |
| Ongoing engineering after launch | ~$0 | ~$300/mo SRE slice | ~$300/mo SRE slice | ~$6,000–18,000/mo maintenance |
| Initial build spread over first 12 months after launch | — | — | — | ~$12,000–18,000/mo |
| **Monthly total during amortisation** | **~$596** | **~$455** | **~$815** | **~$18,155–36,155** |
| **Monthly steady-state** | **~$596** | **~$455** | **~$815** | **~$6,155–18,155** |

Notes:

- Both self-hosted totals include the stated $300 monthly SRE allocation.
  Under these assumptions the Cloud estimate falls between Hetzner and AWS.
- Two engineers for six months at $12,000–18,000 per engineer-month cost
  $144,000–216,000 upfront. Allocating that cost across 12 months adds
  $12,000–18,000 per month. Ongoing staffing of 0.5–1.0 FTE adds
  $6,000–18,000 per month to the $155 infrastructure estimate.
  The steady-state row excludes the initial build.
- Hetzner bandwidth quota includes 20 TB on most VM tiers; LiveKit traffic at this scale fits comfortably. AWS charges egress at roughly $0.09/GB after the first 100 GB, which is where the AWS column climbs.
- LiveKit Cloud numbers come from the LiveKit Cloud pricing page (see snapshot below).

## LiveKit Cloud Plan Snapshot (2026-05-14)

| Plan | Base | Included WebRTC minutes | Overage / min | Included downstream | Overage / GB | Concurrent connections |
|---|---|---|---|---|---|---|
| Build | $0/mo | 5,000 | n/a | 50 GB | n/a | 100 |
| Ship | $50/mo | 150,000 | $0.0005 | 250 GB | $0.12 | 1,000 |
| Scale | $500/mo | 1,500,000 | $0.0004 | 3 TB | $0.10 | 5,000 |

Recording/egress (same plans):

- Build: 60 included video transcode minutes.
- Ship: 600 included, then $0.02 / video minute.
- Scale: 8,000 included, then $0.015 / video minute.

## Formulas

Participant minutes:

```text
participant_minutes = participants × session_duration_minutes
```

Approximate downstream bandwidth (GB):

```text
bandwidth_gb = (avg_downstream_mbps_per_participant × session_duration_seconds × participants) / 8 / 1024
```

Recording transcode minutes:

```text
recording_minutes = recorded_session_duration_minutes
```

Self-hosted SFU compute estimate (rough):

```text
sfu_cores_needed ≈ ceil(concurrent_participants / 250)
sfu_ram_gb       ≈ 4 × sfu_cores_needed
```

Egress (recording) compute estimate (rough):

```text
egress_cores_needed ≈ ceil(concurrent_recordings × 1.5)
```

A single 4-core SFU node comfortably handles ~250 concurrent participants for typical education video bitrates. Egress is CPU-bound; one composite recording is roughly 1.5 cores at 720p.

## Scenarios

### Scenario A: 100 one-on-one sessions per month

- 100 sessions × 60 min × 2 participants = 12,000 participant minutes.
- Downstream at 1 Mbps each: ~84 GB.
- No recording.

| Mode | Estimated monthly cost |
|---|---|
| LiveKit Cloud Ship | $50 (well within included quota) |
| LiveKit OSS Hetzner | ~$130 (1 small SFU + Valkey + TURN) |
| LiveKit OSS AWS | ~$140 |

At this scale, **LiveKit Cloud is cheaper** because the fixed infra cost of self-
hosting is not yet amortised.

> **Derivation (2026-05-14 rates).** Cloud: 12,000 minutes / 150,000 included = 8% of
> quota, 84 GB / 250 GB = 34% — both inside Ship plan; $50 base only.
> Hetzner self-host: CX21 SFU (~$5) + CX11 Valkey (~$3) + CX11 TURN (~$3) ≈ $11
> infra; remaining ~$120 is the SRE-slice amortised cost (~10% of a senior engineer's
> on-call rotation at this small workload).
> AWS: same compute (~$30 t3.medium × 3) + ~$0 egress (84 GB inside 100 GB pooled
> free tier) + SRE amortised ≈ $140.

### Scenario A: cost-rate sources

- LiveKit Cloud Ship plan: $50/mo base, 150k included WebRTC minutes, 250 GB
  included downstream (LiveKit pricing page, snapshot in this doc).
- Hetzner Cloud VM list price: cx21 €5.18/mo, cx11 €3.79/mo (rounded to USD at
  parity for legibility).
- AWS EC2 t3.medium: $30.37/mo on-demand (us-east-1, 2026-05).
- AWS S3 / EBS egress: 100 GB pooled free, then $0.09/GB.

### Scenario B: 1,000 one-on-one sessions per month (no recording)

- 1,000 × 60 min × 2 = 120,000 participant minutes.
- Downstream: ~840 GB.
- No recording.

| Mode | Estimated monthly cost |
|---|---|
| LiveKit Cloud Ship | $50 base + ~$71 transfer overage ≈ **$121** |
| LiveKit OSS Hetzner | ~**$150** |
| LiveKit OSS AWS | ~$220 |

Roughly break-even between Cloud and self-host at this scale.

### Scenario C: 100 four-person group sessions per month

- 100 × 60 min × 4 = 24,000 participant minutes.
- Downstream at 1.5 Mbps: ~251 GB.
- No recording.

| Mode | Estimated monthly cost |
|---|---|
| LiveKit Cloud Ship | ~**$50** (just barely over transfer quota) |
| LiveKit OSS Hetzner | ~**$150** |

Cloud still wins at this volume.

### Scenario D: 1,000 one-on-one sessions + recording every session

- 1,000 sessions × 60 min recorded = 60,000 recording minutes.
- Ship plan includes 600 minutes. Overage: 59,400 × $0.02 = **$1,188**.
- Cloud total: ~$121 (live) + $1,188 (recording) = **~$1,309/mo**.

| Mode | Estimated monthly cost |
|---|---|
| LiveKit Cloud Ship | ~$1,309 |
| LiveKit OSS Hetzner | $150 SFU + $80 dedicated Egress node + $25 storage ≈ **$255** |

**This is where self-hosting pays back massively.** Recording is the line item that
flips the decision.

> **Derivation (2026-05-14 rates).** Cloud Ship: live cost matches Scenario B
> ($121); recording overage = (60,000 − 600) × $0.02/min ≈ $1,188. Hetzner:
> SFU cost ≈ $150 SRE-slice (unchanged from B); 1 CCX13 Egress node ≈ $30 hardware +
> $50 SRE-slice; recording storage ≈ 60,000 min × 60 MB/min ≈ 3.4 TB at ~$7/TB-month
> (Hetzner Storage Box / S3-equivalent) ≈ $25. Total ≈ $255.

### Scenario D: cost-rate sources

- LiveKit Cloud recording overage: $0.02 / video minute on Ship (snapshot above).
- Per-minute recording size: ~60 MB at 720p H.264 with composite egress (LiveKit
  Egress documentation, default profile).
- Hetzner Storage Box pricing: BX21 (1 TB) €3.81/mo (linear scaling above).

### Scenario E: 5,000 one-on-one sessions + recording every session

- 5,000 × 60 = 600,000 participant minutes.
- Downstream: ~4.2 TB.
- Recording: 300,000 minutes.

| Mode | Estimated monthly cost |
|---|---|
| LiveKit Cloud Scale | $500 base + ~$120 transfer overage + $4,380 recording overage ≈ **$5,000** |
| LiveKit OSS Hetzner | 3× SFU + 2× Egress + Valkey + TURN ≈ **$650–800** compute. Recording storage at 300,000 min × 60 MB/min ≈ **18 TB** → ~€70/mo on Hetzner BX21-tier (€3.81/TB-month linear above 1 TB). **Total ≈ $720–870** |

By this scale, the self-hosted advantage is ~6×.

## Where the Custom-WebRTC Math Falls Apart

The non-engineering cost of a custom Mediasoup or Pion stack is similar to self-hosted LiveKit. The engineering cost is the killer:

- 6–12 months of senior engineering to reach feature parity (signaling, room state, simulcast, reconnection, recording, web/iOS/Android SDKs).
- Ongoing maintenance — WebRTC moves, browsers ship breaking changes, simulcast strategies evolve.
- LearnStack's product surface is large enough already. WebRTC infrastructure is not a competitive moat for an education platform.

This is the basis for the firm decision in [ADR 0005](../decisions/0005-live-classroom-media-stack.md).

## Product Implications

- Recording is **off by default**, per session and per tenant.
- Each tenant can enable recording, with retention configurable up to a tenant-level cap.
- [Phase 08c](../roadmap/phase-08c-classroom.md#cost-instrumentation) instruments
  participant time, bandwidth, recording and egress CPU from the first deployment.
- Default retention: 30 days. Long-term retention requires explicit tenant action.
- Recording files live in S3/SeaweedFS; metadata lives in PostgreSQL. Deletion is a two-step process.
- Bandwidth provider choice for the SFU node is a real architectural decision. Default to a bandwidth-friendly provider; only run the SFU on AWS/GCP when there is a regulatory or proximity reason.

## Recommendation

1. Develop locally against LiveKit OSS in [Compose](../../infra/compose/dev.yml).
2. Start production on **LiveKit Cloud**. Recalculate break-even from measured
   recording minutes and live usage. When either crossing justifies
   self-hosting, change the endpoint and credentials of the same
   [`LiveKitProvider`](../roadmap/phase-08c-classroom.md#provider-abstraction).
3. Keep recording opt-in. Use [Phase 09](../roadmap/phase-09-billing-integrations-analytics.md#live-classroom-usage-analytics)
   for usage and cost dashboards. [Phase 11](../roadmap/phase-11-production-hardening.md)
   verifies the production target and budget alerts before launch.

## Recheck cadence

Every figure in this document is a **snapshot**, not a contract. The recheck cadence:

| Trigger | What to verify | Owner |
|---------|----------------|-------|
| Phase 11 production-launch checklist | All scenarios A-E with the latest pricing pages; SRE-slice cost reconciled with real on-call data | Production Hardening lead |
| Quarterly | LiveKit Cloud plan tiers (Build / Ship / Scale rates) and Hetzner / AWS egress rates | Live Classroom owner |
| Vendor price-change announcement | Affected scenarios; if Cloud overage rates change by >10%, re-run the break-even point | Live Classroom owner |
| Recording mix change (e.g. tenant policy shift to 1080p) | Per-minute recording size formula; storage line | Live Classroom owner |

Replace the snapshot tables in this document each time a recheck completes; do **not**
delete the old number — keep the prior value in a small "history" footnote so price
drift is visible. The cost dashboards in Phase 09 are the runtime counterpart and
should agree with these estimates within a budget margin documented in
[Phase 11](../roadmap/phase-11-production-hardening.md).
