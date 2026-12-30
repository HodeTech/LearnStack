---
name: wire-dapr-pubsub
description: >
  Wire transport-independent subscription metadata for a cross-module
  integration event and, only after Phase 11's trigger fires, its Dapr pub/sub
  adapter, with the
  `learnstack.{module}.{aggregate}` topic-name convention, Kafka as the broker, and
  `InProcessEventBus` default. USE FOR: registering a consumer of a declared topic
  or implementing/verifying the Phase 11 Dapr adapter after its trigger fires.
  DO NOT USE FOR: declaring a new integration event shape
  (use `add-integration-event`), Dapr service invocation / workflow / bindings /
  actors (out of scope per ADR-0038), or direct `KafkaProducer` usage (forbidden).
---

# Wiring a Dapr pub/sub topic

## Purpose

Register a new consumer against the current transport-independent contract. If
ADR-0035's Phase 11 trigger has fired, also wire the Dapr adapter without changing
that contract. The wiring contract is in
[ADR-0038](../../../docs/decisions/0038-cross-cutting-port-and-event-contracts.md) and
[29-dapr-integration.md](../../../docs/architecture/29-dapr-integration.md);
this skill is the **mechanical** check-list. Accepted
[ADR-0046](../../../docs/decisions/0046-durable-event-delivery-and-recovery.md)
adds construction-free stable subscription identities, Pending/Active readiness
and durable acceptance, implemented by P02b-3 with independent execution/retries
and both real default subscribers. Phase 11 must preserve these contracts rather
than reintroduce handler-owned deduplication.

## When to use

- A new integration event needs a new topic (the topic-name comes from the event).
- A second consumer module wants to subscribe to an existing topic.
- The `InProcessEventBus` test fixture needs a registration for a new event.
- Phase 11's Dapr pub/sub trigger has fired and its adapter is being implemented
  or extended.

## When not to use

- Declaring the event shape itself — use
  [add-integration-event](../add-integration-event/SKILL.md).
- Dapr service invocation, workflow, bindings, actors — out of scope per ADR-0038.
- Direct `KafkaProducer` / `ConsumerBuilder` usage — forbidden by
  [20-infrastructure-stack.md](../../../docs/standards/20-infrastructure-stack.md).
- Hub-side pub/sub (lives in `learnstack-hub` repo).

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Event type | Yes | The fully-qualified C# event type (`Module.IntegrationEvents.<Name>V1`). |
| Producing module | Yes | Owns the aggregate. |
| Consuming module(s) | Yes | At least one. |
| Topic | Declared | The event's `Topic` override; normally `learnstack.{module}.{aggregate}`. |
| Partition key | Declared | The event's `PartitionKey` override; normally the aggregate id. |

## Workflow

### Step 1: Topic naming

Format: `learnstack.{module}.{aggregate}`. Examples:

| Topic | Use |
|-------|-----|
| `learnstack.identity.user` | User created / updated / GDPR-deleted |
| `learnstack.identity.membership` | Membership grants / revocations |
| `learnstack.tenancy.tenant` | Tenant lifecycle |
| `learnstack.tenancy.organization` | Organization lifecycle |
| `learnstack.enrollment.enrollment` | Enrollment created / completed / cancelled |
| `learnstack.classroom.session` | Session opened / ended / participant joined |
| `learnstack.hub.entitlement` | Hub → core entitlement projection refresh |
| `learnstack.hub.custom-domain.activated` | Hub → core host mapping update |
| `learnstack.cache.invalidation` | Cross-instance L1 cache invalidation |

Architecture test `Integration_Event_TopicNames_FollowConvention`
(`CrossCuttingFoundationTests`) is the source of truth for the pattern, and this skill
deliberately does **not** restate it. A copy of the regex lived here and had already
drifted: it collapsed the two shapes into one optional trailing group, so it accepted
`learnstack.identity.user.created` — a four-segment core topic the test rejects. Two
things to know, and the test for the rest:

- LearnStack-core topics are **three** segments: `learnstack.{module}.{aggregate}`.
- A **fourth** segment is accepted only when the second is `hub`.

The fourth segment exists for **Hub-side event-name suffixes**
(`learnstack.hub.custom-domain.activated`, `learnstack.hub.custom-domain.deactivated`,
`learnstack.hub.custom-domain.revoked`). LearnStack-core topics stay 3-segment
(`learnstack.{module}.{aggregate}`); the 4-segment shape is reserved for the Hub-side
naming exception. Do not restate the pattern here or anywhere else: the architecture
test is the source of truth, and the copy that used to live in this file is what drifted
away from it.

### Step 2: Dapr component YAML

The pub/sub component lives once per deployment in `infra/dapr/components/`:

```yaml
# infra/dapr/components/pubsub-kafka.yaml
apiVersion: dapr.io/v1alpha1
kind: Component
metadata:
  name: pubsub
spec:
  type: pubsub.kafka
  version: v1
  metadata:
    - name: brokers
      value: "kafka:9092"
    - name: consumerGroup
      value: "learnstack-api"
    - name: authType
      value: "none"
```

You **do not** declare topics in the component YAML; topics are first-class on
Kafka and created on demand by the broker config (or by an ops-time script). Adding
a new topic requires no change to this file.

If you're adding a Hub-only topic that the Hub repo subscribes to, that
subscription lives in `learnstack-hub`'s components.

### Step 3: Producer side

In the producer module's command handler (already covered by
[add-mediatr-handler](../add-mediatr-handler/SKILL.md) +
[add-integration-event](../add-integration-event/SKILL.md)):

```csharp
await outbox.EnqueueAsync(new EnrollmentCreatedIntegrationEventV1 { ... }, ct);
await db.SaveChangesAsync(ct);
```

The API-host `OutboxProcessor` BackgroundService implemented in P02b-2 Step 3 polls
`outbox_messages`, constructs an
`IntegrationEventEnvelope`, and calls `IEventBus.PublishAsync(envelope)`.
Today `InProcessEventBus` handles that call. When the
[ADR-0035](../../../docs/decisions/0035-demand-gated-infrastructure.md) trigger
fires, the Phase 11 adapter `DaprEventBus.PublishAsync` must publish to
`envelope.Topic` with the envelope's delivery fields as metadata. See
[15-event-and-outbox.md § Ordering](../../../docs/architecture/15-event-and-outbox.md)
for the full metadata set, which is more than the partition key.

**Never hand `envelope.Event` to a generic publish overload.** It is declared
`IIntegrationEvent`, so `TData` is inferred as the interface and the publish emits
its five members with every concrete field silently dropped — valid JSON, no
exception, a fact that arrives empty. The payload is
`((IntegrationEventBase)envelope.Event).ToPayloadJson()`, the same bytes the outbox
row holds.

The topic is declared by the event's `Topic` override and checked by the
architecture test; the transport never re-derives or renames it.

### Step 4: Consumer side — current subscription metadata

`InProcessEventBus` discovers handler types from assemblies passed at the
composition root. Ensure the consumer assembly is included and let the registry
register the concrete handler type. This abridged assembly-registration example
uses the shipped public module marker; retain the other module assemblies in the
actual composition root:

```csharp
builder.AddLearnStackCrossCuttingFoundation(
    deploymentMode,
    typeof(LearnStack.Modules.Customization.Application.AssemblyMarker).Assembly);
```

There is no shipped `AddDaprSubscription<T>` helper or `[Topic]` attribute. Do
not invent one. The event declares its topic and the construction-free handler
registry supplies the current subscription metadata.

P02b-2 implements the declared manifest: stable versioned subscription IDs, compatible
aliases, and required Pending/Active readiness. Pending subscriptions hold producer
rows before acquisition. P02b-3 adds durable acceptance: Active publish returns only
after every matching delivery is durably accepted. A separate executor owns
independent per-subscription retries,
terminal state and targeted replay. Neither publication nor replay invokes healthy
sibling business handlers again. No current registration helper is claimed here.

The future Phase 11 subscription pipeline must preserve the accepted behavior:

1. The sidecar **discovers** subscriptions with `GET /dapr/subscribe`, which returns
   the topic-to-route table; it then **delivers** each event with an HTTP `POST` to the
   route that table named. They are two different calls, and there is no endpoint
   called `/dapr/subscribe-endpoint`.
2. The adapter validates the envelope and durably accepts deliveries before
   acknowledging the broker; transport acceptance is separate from business work.
3. The executor opens the common app-role transaction, restores tenant and
   envelope organization, and acquires the shared inbox claim before resolving
   `IIntegrationEventHandler<T>`. Inbox completion, business state, produced
   outbox, MUST audit and fenced delivery completion commit atomically.

### Step 5: Current transport (`InProcessEventBus`)

Every deployment-mode value currently resolves `InProcessEventBus`. Do not add a
mode switch to a nonexistent adapter. After ADR-0035's trigger fires, Phase 11
changes this single composition-root selection site:

```csharp
// Current: SelectEventBus(...) returns InProcessEventBus for every mode.
// Phase 11: select DaprEventBus only for the deployment(s) whose trigger fired.
```

`InProcessEventBus` reads construction-free subscription metadata, creates one
async DI scope per subscription, and resolves exactly that subscription's
concrete `IIntegrationEventHandler<T>`. MediatR is not involved: there is no
`IPublisher` or `INotificationHandler`, and registering a second interface is
precisely the mistake the single consumer contract exists to prevent.

The handler code is the **same** on both transports; the bus is the only
difference. Implement the handler once as
`IIntegrationEventHandler<TIntegrationEvent>` and expose its assembly to the
registry as shown in Step 4.

### Step 6: Cross-instance L1 cache invalidation

Cross-instance invalidation is Phase 11 work, because it requires more than one
process. Do not add a current `AddDaprSubscription` call. When the trigger fires,
the adapter-owned `learnstack.cache.invalidation` consumer may evict one exact
tenant-qualified key; generation keys remain the mechanism for set invalidation.

### Step 7: Ordering (rare)

Every event declares its ordering domain by overriding `PartitionKey` — normally
the aggregate id. Never pass a second key while enqueuing and never call
`DaprClient` directly. `IOutbox.EnqueueAsync` copies the declared key to the row;
the processor reconstructs the envelope and the Dapr adapter forwards the same
value as publish metadata:

```csharp
public override string PartitionKey => EnrollmentId.ToString();
```

In Phase 11, `DaprEventBus.PublishAsync` translates this into the equivalent Dapr
metadata (`partitionKey`) on the `PublishEventAsync` call:

```csharp
// LearnStack.Infrastructure.Messaging.DaprEventBus (Infrastructure only — never
// call DaprClient from a module). Abridged: the full metadata set is in
// 15-event-and-outbox.md, and dropping the rest of it breaks the trace chain.
var payload = Encoding.UTF8.GetBytes(
    ((IntegrationEventBase)envelope.Event).ToPayloadJson());

await daprClient.PublishByteEventAsync(
    "pubsub", envelope.Topic, payload, "application/json",
    metadata: new Dictionary<string, string>
    {
        ["partitionKey"] = envelope.PartitionKey,
    });
```

ADR-0046 guarantees deterministic eligible selection by availability, occurrence
and ID within one processor. It promises no enqueue, commit, retry or cross-process
order. Kafka partition ordering cannot strengthen the producer guarantee; document
any future broker-specific bound in Phase 11.

### Step 8: Observability

[Observability Standards](../../../docs/standards/10-observability.md#required-metrics)
owns event metric names, bounded dimensions, snapshot gauges and health deadlines.
P02b-2 implements producer dispatch diagnostics; P02b-3 implements subscriber
execution/dedup diagnostics and minimizes the existing transport diagnostics.
Phase 11 adds adapter binding evidence. Do not move these producer/subscriber
obligations to the adapter or infer delivery from a registered metric name.

## Validation

- `dotnet build` and `dotnet test` pass.
- Current architecture tests
  `Integration_Event_TopicNames_FollowConvention` and
  `Modules_Do_Not_Inject_IEventBus_Directly` pass.
- When doing Phase 02b consumer work, extend its implemented inheritance and
  inbox-guard rules. When doing Phase 11 adapter work, add/keep the Dapr binding
  and direct-provider boundary rules owned by that phase.
- P02b-3 implements durable acceptance and the shared inbox. Extend the real
  delivery proofs for atomic inbox/business completion, concurrent duplicates,
  independent sibling retries, sticky timeout and uncertain-COMMIT recovery.
- When Phase 11's adapter exists, its Dapr/Testcontainers binding test and
  transport metrics pass as additional validation.

## Common pitfalls

- **Inventing a topic name.** The convention is `learnstack.{module}.{aggregate}`
  for LearnStack-core topics (3 segments). Hub-side events may add a 4th
  event-name segment (`learnstack.hub.custom-domain.activated`). Architecture
  test `Integration_Event_TopicNames_FollowConvention` rejects anything else today;
  Phase 11's Dapr binding test checks the component copy too.
- **Direct `DaprClient` / `KafkaProducer` injection.** Both forbidden. Use
  `IEventBus`.
- **Publishing `envelope.Event` through a generic overload.** The declared type is
  the interface, so the concrete event's fields are dropped without an error. Publish
  `ToPayloadJson()`'s bytes — Step 3.
- **Subscribing in the wrong module.** A subscription declared in the producer
  module's startup runs *on the producer side*, which is almost always wrong.
- **Switching on deployment mode before the trigger.** All modes use
  `InProcessEventBus` today. Add the Dapr branch only with the Phase 11 adapter
  and its integration suite.
- **Assuming partition keys prove publish order.** The producer promises only
  deterministic eligible selection. Retries and concurrent commits can reorder
  delivery even when the future broker preserves its own partition order.
- **Component YAML drift between dev and prod.** Keep one canonical YAML in
  `infra/dapr/components/`; environment overrides only via Vault-injected
  metadata fields (broker URL, auth).
