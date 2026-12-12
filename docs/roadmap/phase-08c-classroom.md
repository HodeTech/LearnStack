# Phase 08c: In-App Live Classroom

## Goal

Deliver the in-app WebRTC classroom on top of [Phase 08b](phase-08b-scheduling.md):
a provider-agnostic room runtime behind `ILiveClassProvider`, scoped join tokens,
attendance computed from classroom events, and consent-gated recording. Prove
standalone session delivery for [Phase 09a](phase-09a-course-marketplace-pilot.md)
first and use the same classroom for course-linked delivery.

Phase 08c is the highest-density architectural milestone in the roadmap. It is split
out from the original combined "08B: Scheduling and In-App Classroom" so that
scheduling failures and classroom failures do not blend into a single risk surface.

This phase is also where LiveKit actually arrives.
[ADR-0035](../decisions/0035-demand-gated-infrastructure.md) lists it, but names it a
**deliberate exception** to demand-gating rather than an instance of it:
`ILiveClassProvider` ships with **no default implementation**, because a null classroom
is not a degraded classroom — it is no product. There is nothing to default to before the
feature exists, so the block is *scheduled* rather than gated, and its trigger is stated
as the product fact — live classes become a requirement — rather than the circular "the
classroom phase begins". This is that phase.

Decisions consumed here:

- [ADR-0005 — Live Classroom Media Stack](../decisions/0005-live-classroom-media-stack.md)
  — LiveKit is the SFU; self-hosted OSS and LiveKit Cloud are both supported paths
  behind one abstraction.
- [ADR-0035 — Demand-Gated Infrastructure](../decisions/0035-demand-gated-infrastructure.md)
  — the port ships early, the adapter ships when the trigger fires.
- [07-in-app-live-classroom.md](../architecture/07-in-app-live-classroom.md)
- [08-livekit-cost-model.md](../architecture/08-livekit-cost-model.md)
- [16-media-pipeline.md](../architecture/16-media-pipeline.md) — recording, consent,
  retention.
- [18-webrtc-build-vs-adopt.md](../architecture/18-webrtc-build-vs-adopt.md)

## Scope

Before the first person-referencing participant or attendance writer, classify the
records and register the participant and locator under
[ADR-0107 § 1](../decisions/0107-data-request-fulfillment-and-account-closure.md#1-participants).
Qualify scoped export, erasure and retained evidence for delivery adjudication.
Recording activation brings its own data and consent obligations.

### Deployment posture: which LiveKit, and when

The cost model in
[08-livekit-cost-model.md](../architecture/08-livekit-cost-model.md) does not agree
with itself. Its Recommendation section says the first production deployment should be
self-hosted LiveKit OSS. Its own scenarios say otherwise at the volumes LearnStack will
actually see first:

| Cost-model scenario | Workload | Cheaper mode |
|---|---|---|
| A — 100 one-on-one sessions / month, no recording | pilot | **LiveKit Cloud** |
| C — 100 four-person group sessions / month, no recording | pilot | **LiveKit Cloud** |
| B — 1,000 one-on-one sessions / month, no recording | growth | roughly break-even |
| D — 1,000 sessions / month, every session recorded | growth + recording | **self-hosted**, by ~5× |
| E — 5,000 sessions / month, every session recorded | scale | **self-hosted**, by ~6× |

The scenarios are right and the recommendation is stale. Self-hosting pays back on
**recording volume and bandwidth**, not on existing. At pilot volume a self-hosted
deployment buys a TURN server, a Valkey node, an Egress node and an on-call rotation in
exchange for saving nothing, and it buys them during the phase with the most novel
failure modes. [ADR-0005](../decisions/0005-live-classroom-media-stack.md) does not
force the issue either way: it names self-hosted OSS "a supported path" and Cloud "an
optional managed path", and leaves the sequencing to the roadmap. This phase sets it.

**The decision rule.**

1. **Start on LiveKit Cloud**, behind `ILiveClassProvider`. It is the fastest path to a
   working classroom, it removes SFU and TURN operations from the phase that already
   carries WebRTC reconnection, token scoping, consent and webhook idempotency, and at
   pilot volume it is also the cheaper one.
2. **Emit the cost counters from day one** — participant-minutes, downstream bytes,
   recorded minutes, concurrent peak — so the crossing is measured rather than guessed.
   See § Cost instrumentation below.
3. **Move to self-hosted when measured volume crosses the break-even the cost model
   computes.** Two independent crossings, either of which is sufficient:
   - **Recorded minutes.** Cloud bills recording per minute past a small included
     quota; a self-hosted Egress node plus its storage is a flat monthly cost. This
     crossing arrives first and arrives at a volume well below the live-minute one —
     the cost model's Scenario D is already past it by roughly 5×.
   - **Participant-minutes and downstream transfer.** The live-only crossing sits
     around the cost model's Scenario B.
4. **The move is a configuration change, not a code change.** That is the entire reason
   `ILiveClassProvider` exists, and it is the claim this phase must make true rather
   than assume.

The cost model owns the arithmetic and the recheck cadence; this phase owns the rule
and the measurement. Re-derive the crossing at each recheck rather than treating a
2026-05-14 snapshot as a constant — LiveKit Cloud plan tiers and Hetzner / AWS egress
rates both move.

`ManualMeetingLinkProvider` is a third path and is neither of these. It exists so a
tenant with no LiveKit account at all can still schedule a session against an external
meeting URL. It is an escape hatch, not a deployment posture: attendance, recording and
in-room events are all unavailable behind it, and the classroom UX degrades to a link.

### Provider abstraction

- `ILiveClassProvider` — the port. Domain and application code reference only this.
- One `LiveKitProvider` adapter in `Infrastructure.LiveClassroom.LiveKit`. Cloud and
  self-hosted are the **same adapter against a different server URL and credential**,
  because LiveKit OSS and LiveKit Cloud speak the same API. Two adapter classes that
  differ only in configuration would mean two code paths to test and a "one-switch
  fallback" that is not actually one switch.
- `ManualMeetingLinkProvider` as the explicit escape hatch described above.
- The `LiveRoomProvider` discriminator records **which target served each room**, so a
  recording's provenance and a session's cost attribution survive the migration from
  Cloud to self-hosted. Rooms opened before the switch keep pointing at where their
  media actually lived.
- LiveKit SDK types stay inside the adapter namespace; SDK exceptions are translated to
  `ProviderException` subclasses at the boundary, per
  [21-architecture-tests-catalogue.md](../standards/21-architecture-tests-catalogue.md).
- The adapter is wrapped in `IProviderResilience<ILiveClassProvider>` with retry,
  timeout and circuit breaker read from `appsettings.Resilience:liveClassProvider:`.

### Runtime domain concepts

- `LiveRoom` — runtime room bound 1:1 to a `LiveSession` while open.
- `LiveRoomProvider` — discriminator (`livekit_self_hosted`, `livekit_cloud`,
  `manual_link`).
- `LiveRoomToken` — short-lived join token (≤ 5 min TTL), scoped per user + room +
  role.
- `LiveAttendance` — computed participation record per participant.
- `LiveRecording` — recording metadata + consent + retention.
- `LiveSessionEvent` — append-only event stream (`room_opened`, `participant_joined`,
  `screen_share_started`, …).

All six are `[TenantOwned]`; `LiveRoom` and `LiveAttendance` inherit the
`[OrganizationScoped]` marker from the `LiveSession` they hang off. Each gets an EF
global query filter and a Row Level Security policy from the canonical template in
[Database Standards](../standards/05-database.md).

### Classroom UX (MVP)

The target experience is an embedded classroom inside the LearnStack portal, not an
external Zoom or Google Meet link.

- Instructor joins from the portal.
- Learner joins from the portal.
- Backend issues scoped join tokens only for authorised participants.
- Role-based room permissions (instructor publishes by default; learner can request).
- Audio, video, screen sharing.
- Participant list.
- In-room chat via LiveKit data channels.
- Session start / end tracking from provider webhooks.
- Reconnection state visible to the user.
- Recording indicator visible to all participants whenever recording is active.

### Authorization surface

Approve the standalone admission contract before its first booking-to-access writer
or room-token consumer. It must identify the trusted tenant and organization source,
the authorized membership creation or admission path, the active authority required at
join time, and which domain supplies current booking and participant facts. Coordinate
this decision with [Phase 03](phase-03-identity-admin.md) and
[Phase 09a](phase-09a-course-marketplace-pilot.md#decision-register).

For either offer type, joining a live session requires, in order:

1. Authenticated user ([Phase 02b](phase-02b-events-auth.md) +
   [Phase 03](phase-03-identity-admin.md)).
2. Tenant and organization authority through the accepted admission path for this offer
   type. Existing tenant-scoped admission checks verified context and live Membership.
   Qualify any new operation under its own accepted admission contract. Resolve that
   authority independently of platform login, offer identifiers and payment status.
3. Permission to join the session. On a standalone offer, use the accepted booking-backed
   path. On a course-linked offer, also check the applicable
   [Phase 07](phase-07-enrollment-learner-portal.md) course access. Each path uses
   the authorization facts of the actual purchased offer.
4. Resource-scope match on **this** session. The learner's reservation is still
   confirmed, or the instructor is currently assigned. Recheck current facts on token
   reissue, including a cancellation or reassignment.
5. Recording consent, if recording is enabled for this session.

Failures at any layer produce a Problem Details response with a specific `code`
(`unauthorized`, `forbidden`, `recording_consent_required`); the classroom UI maps
these to actionable copy. Every issuance re-runs all five checks. Before enabling a
provider target, qualify how cancellation, reassignment or loss of authority ends an
active connection and affects room access with an already issued or provider-refreshed
token. Record the maximum time until access is withdrawn under the chosen provider and
configuration, the control that enforces it and the action if removal fails.
[LiveKit's token lifecycle](https://docs.livekit.io/frontends/reference/tokens-grants/#token-revocation)
distinguishes removal and reconnect behavior by deployment. Test both the active
connection and reconnect from a token issued before revocation on the target in use.

### Standalone session delivery readiness

For the [approved standalone booking](phase-08b-scheduling.md#standalone-session-booking-readiness),
prove an actual one-to-one lesson in the portal from two networks, including connection
recovery, a trusted attendance result, and signature-verified, idempotent provider
events. Before paid checkout is wired, use the authorized non-commerce reservation
path named under M7 in the pilot test environment. It creates a real Phase 08b
booking and exercises the same admission checks that the paid booking will use.
P09a-5 repeats the proof with an attributable purchase. Unconfirmed, expired and
cancelled bookings, unrelated users and foreign tenant or organization contexts
are refused token issuance. Include the active-connection and reconnect controls
above, session cost counters and the provider recovery evidence needed by
[Phase 11's pilot gate](phase-11-production-hardening.md#marketplace-pilot-production-readiness).
Keep recording disabled in the first marketplace pilot. Recording activation and
course-linked deliveries retain their own evidence below.

Verify the experience from each participant's booking.

1. **Before class**, show the local start time and when entry opens. Let both
   parties check microphone, speaker, camera and connection before joining.
   Distinguish a device permission problem from a closed room. Give a retry
   and a route to help. A device check creates no attendance.
2. **During class**, start from the practice goal in the booked offer. Verify
   two-way conversation, including how a learner obtains speaking permission.
   Have the instructor and learner review what they practised and agree on
   a next step before leaving. This requires no recording or transcript.
   Test a late instructor, denied microphone,
   a drop and rejoin, and a switch to a weaker connection. Show a clear
   waiting or reconnecting state, current mute status and a way to report
   a problem without leaving the lesson. Exercise keyboard and assistive
   controls on the supported browsers, including mobile.
3. **After class**, return both people to the booking. Distinguish a normal
   end, an interrupted lesson and a result still under review. Send unresolved
   cases to [Phase 09a support](phase-09a-course-marketplace-pilot.md#checkout-and-aftercare).
   Prove that a room outage or a party waiting alone cannot silently count as
   successful teaching. An external meeting link cannot discharge the pilot's
   in-app delivery requirement.

### Attendance

- Computed from `LiveSessionEvent` streams (`participant_joined`, `participant_left`,
  `network_drop`).
- Configurable rules per tenant: minimum duration, late join tolerance, rejoin
  coalescing. These are tenant configuration values, not tenant DSL — attendance is a
  platform computation with tenant-supplied thresholds.
- Attendance status drives no-show notifications via the
  [Phase 08a](phase-08a-assessment-notifications.md) notification engine, closing the
  loop [Phase 08b](phase-08b-scheduling.md) left open.
- Missing or conflicting provider evidence leaves attendance or delivery unresolved.
  Before the first marketplace delivery consumer, approve reconciliation or audited
  review, the evidence needed to resolve the outcome and the owner of that decision.
  A missing join or terminal event alone establishes neither a no-show nor a completed
  lesson. Phase 09a uses the resolved outcome under the accepted settlement policy.
- Under M7/M8 agree how much overlapping learner and assigned-instructor
  presence qualifies as delivery and what needs review. Test disjoint presence,
  duplicate connections, a short shared interval and an outage during the
  lesson. Coalesce intervals per participant before comparing them. Keep
  attendance, a disputed delivery and learner feedback distinct.

### Recording and consent

Recording is **opt-in**, off by default per tenant. The consent flow is part of the
join path, not a separate setup step. See
[16-media-pipeline.md](../architecture/16-media-pipeline.md) § Recordings.

- Per-tenant recording policy.
- Per-session recording flag.
- Per-participant consent state captured **before** the room is joined; absence blocks
  the join. Consent is not a checkbox the UI can skip past — the token is not issued
  without it.
- Recording metadata persisted: storage key, duration, consent state, retention
  deadline.
- Recording can be configured at policy / metadata level even when execution is
  disabled — for tenants that want the audit trail without the bandwidth.
- Consent grant and withdrawal are MUST-class audit operations per
  [ADR-0033](../decisions/0033-audit-durability-model.md): the row is written as
  durable intent inside the same transaction as the consent state change, so a crash
  cannot leave a recording whose consent trail is missing.
- LiveKit Egress writes the recording to S3 / SeaweedFS; LearnStack does not transcode
  in this phase. Transcoding and the media pipeline proper belong to
  [Phase 04](phase-04-cms-media-pages.md).

### Provider webhooks

- Verify [LiveKit's signed callback and body integrity](https://docs.livekit.io/intro/basics/rooms-participants-tracks/webhooks-events/)
  for the configured endpoint and provider deployment. Deduplicate within that verified
  provider scope using the accepted event identity.
- Before the first callback writer, bind the verified provider deployment and stored
  room identity to the exact LearnStack session and tenant/organization. Check the
  participant against the stored assignment when applicable. A provider account can
  serve multiple delivery scopes. Refuse unknown, ambiguous or mismatched mappings
  without a room, attendance or settlement change. Prove refusal with a correctly
  signed wrong-room or wrong-participant event as well as an invalid signature.
- Provider-confirmed facts drive room transitions. The admitted reconciliation path
  resolves missing or conflicting callbacks. Browser observations are diagnostic.

### Cost instrumentation

The decision rule above is unactionable without measurement, so the counters ship in
this phase even though the reporting surface does not:

- Emitted here: per-session participant-minutes, downstream bytes, recorded minutes,
  concurrent-participant peak, egress CPU-seconds, and provider error counts — all
  carried on `LiveSessionEvent` and on OpenTelemetry metrics per
  [10-observability.md](../standards/10-observability.md).
- Reported in [Phase 09](phase-09-billing-integrations-analytics.md): the classroom
  usage and cost report that turns those counters into the monthly figures the
  break-even rule reads.
- Alerted in [Phase 11](phase-11-production-hardening.md): budget thresholds, and the
  cost-model recheck on the production-launch checklist.

A classroom that runs without these counters cannot answer "should we self-host yet?",
which means the answer defaults to "no" forever.

### Operational readiness

- LiveKit and Coturn have been in the dev compose file since
  [Phase 01](phase-01-repository-tooling.md).
  [ADR-0035](../decisions/0035-demand-gated-infrastructure.md) leaves them out of the
  default local loop until a phase can call them; this is that phase, and it turns them
  back on. Local development runs against LiveKit OSS in compose regardless of which
  target production uses — the adapter is the same.
- Coturn (TURN / STUN) configured and reachable, and verified from a network that
  blocks UDP, which is where TURN either works or silently does not.
- LiveKit Cloud credentials live behind `ISecretProvider`, not in configuration files.

## Deliverables

- `LearnStack.Modules.Classroom` scaffolded — `{Domain, Application, Application.Contracts, Infrastructure}`,
  its `IModule` registration, `docs/modules/classroom/audit.md`, and its
  permission-catalogue rows.
- `ILiveClassProvider` port and the `LiveKitProvider` adapter, target-selectable by
  configuration, wrapped in `IProviderResilience<ILiveClassProvider>`.
- `ManualMeetingLinkProvider` escape hatch.
- In-app classroom UX MVP with audio / video / screen share / chat / participant list.
- Token issuance pipeline with TTL and role scoping.
- Attendance computation from event streams, and no-show notifications through the
  [Phase 08a](phase-08a-assessment-notifications.md) engine.
- Recording consent flow, recording metadata model, and the provider webhook handler.
- Classroom cost counters emitted and surfaced to
  [Phase 09](phase-09-billing-integrations-analytics.md)'s analytics pipeline.
- A written record of which LiveKit target production runs on, and the measured numbers
  that justify it.

## Completion Criteria

- Instructor and learner can join a scheduled session inside the portal.
- Token issuance is < 200 ms p95; classroom join time is < 1.5 s p95 (per
  [15-performance.md](../standards/15-performance.md)).
- Cross-tenant join attempt — identity `{tenantA}:{userId}` against a room owned by
  tenant B — is rejected, and the rejection is tested rather than assumed.
- Attendance reflects participant join / leave streams correctly across reconnections,
  including the case where a participant drops and rejoins inside the coalescing
  window.
- Recording cannot start without consent; consent state is recorded in `LiveRecording`
  and audited durably.
- Recording, when enabled, writes to S3 / SeaweedFS with the correct key prefix.
- Signed provider callbacks affect only their bound room and participants, including on
  a shared provider account. Duplicate and wrong-scope callbacks and missing attendance
  evidence follow the [provider and attendance contracts](#provider-webhooks).
- Switching the LiveKit target from Cloud to self-hosted is a configuration change with
  no recompile, demonstrated at least once in a non-production environment. Untested,
  this claim is a hope.
- The cost counters produce non-zero, plausible values for a real session.

## Risks

- **Treating live classes as meeting links** instead of a product capability. The
  `ManualMeetingLinkProvider` exists to serve a tenant edge case; if it becomes the path
  most sessions take, the phase failed.
- **The cost model's stale recommendation gets followed anyway.** Self-hosting at pilot
  volume costs more money and far more attention than Cloud, during the phase least able
  to spare either. The decision rule in this document overrides that recommendation
  until the cost model is rechecked.
- **The provider switch is never exercised.** A one-switch fallback that has never been
  switched is not a fallback. The completion criterion above exists because this failure
  is silent until the day it matters.
- **Cost counters slip to Phase 09.** They are cheap here and expensive to retrofit —
  they hang off `LiveSessionEvent`, which this phase defines. Without them the migration
  decision has no input.
- **Coupling core session logic to LiveKit SDK types**, guarded by the architecture test
  forbidding provider SDK imports in Domain / Application, and by the
  `ProviderException` translation rule at the adapter boundary.
- **Enabling recording without a consent and retention policy.** Recording is the single
  highest-consequence capability in the platform: it produces a durable artefact of
  identifiable people, often minors. Consent blocks the join; retention has a tenant-
  level cap; deletion is two-step.
- **Underestimating TURN / STUN and bandwidth operations** — see
  [08-livekit-cost-model.md](../architecture/08-livekit-cost-model.md). TURN failures
  look like "the app is broken" to the user and like nothing at all in the logs.
- **Treating this phase as demo-quality.** Institution sites and the proposed
  marketplace both depend on reliable classroom entry, delivery and attendance.
  Exercise the actual provider path in the
  [standalone delivery handoff](#standalone-session-delivery-readiness).

## Phase Exit Decision

The [standalone delivery handoff](#standalone-session-delivery-readiness) gates
[Phase 09a's live offer delivery](phase-09a-course-marketplace-pilot.md). Phase 08c
closes when the classroom completion criteria are proven, including audio, video,
screen share, chat and reconnection, and the course-linked and recording paths in
scope. [Phase 09's classroom reporting](phase-09-billing-integrations-analytics.md#live-classroom-usage-analytics)
consumes actual classroom usage events. Its payment capability has its own entry.

The provider question does not gate the exit. Running on LiveKit Cloud is the expected
state at exit; what gates the exit is that the switch to self-hosted has been performed
once outside production and the counters that will call for it are live.
