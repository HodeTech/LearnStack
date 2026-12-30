---
name: wire-cross-cutting-foundation
description: >
  Wire the LearnStack cross-cutting foundation in a backend host
  (`LearnStack.Api`, worker, background-service host) — `IExceptionHandler`,
  8-step MediatR pipeline, `Result<T>.ToActionResult()`, Serilog + OTel,
  `TenantContextSpanProcessor`, `IErrorTrackingProvider`,
  `IProviderResilience<TPort>`, and the scoped exception analyzers. USE
  FOR: standing up the foundation in Phase 02a (one-time wiring per host
  process), or restoring it after a composition-root refactor. DO NOT USE
  FOR: adding a new provider adapter ([add-provider-adapter](../add-provider-adapter/SKILL.md)),
  adding a single MediatR handler ([add-mediatr-handler](../add-mediatr-handler/SKILL.md)),
  or touching observability backends in Phase 11 (different scope —
  dashboard / alert / Sentry SaaS config).
---

# Wiring the cross-cutting foundation

## Purpose

Bring up the LearnStack error-handling + logging + observability foundation
in a backend host. The contract is bound by
[ADR-0032](../../../docs/decisions/0032-exception-handling-logging-and-observability.md).
This skill walks the canonical wiring step by step so the binding
sub-decisions land in the right composition-root order and the architecture
tests pass.

## When to use

- Phase 02a — first time the `LearnStack.Api` (or worker host) is stood up;
  every piece below has to land in one consistent pass.
- After a composition-root refactor that touched DI registration order; this
  skill is the checklist that verifies the pipeline still matches ADR-0032.
- Standing up a new host process (a future dedicated worker, a future
  background-service binary) that needs the same cross-cutting plumbing.

## When not to use

- Adding a single MediatR handler — use
  [add-mediatr-handler](../add-mediatr-handler/SKILL.md). The pipeline is
  already wired; new handlers participate automatically.
- Adding a new provider adapter — use
  [add-provider-adapter](../add-provider-adapter/SKILL.md). That skill
  handles the `IProviderResilience<TPort>` collaborator and `ProviderException`
  translation for a single adapter.
- Deploying / configuring an OTel Collector or a Sentry SaaS project — that
  is Phase 11 ops work, not application-code wiring.
- Adjusting a Resilience policy for a single port — edit
  `appsettings.Resilience:<port>:` and review the test; no need to re-walk
  the foundation.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Host project | Yes | `LearnStack.Api` for the main API, or the worker host name. |
| `DeploymentMode` | Yes | Determines `IErrorTrackingProvider` + OTLP exporter target. |
| Sentry DSN source | Conditional | If `DeploymentMode ∈ { SaaS, Dedicated, SelfHostedOnline }` and Sentry is enabled, the DSN comes from `ISecretProvider`. |
| OTel Collector endpoint | Yes (non-Dev) | OTLP gRPC endpoint; falls back to a local file exporter in `SelfHostedAirGapped`. |
| Module list | Yes | The modules the host loads. Their assembly markers go to `AddLearnStackMediatRPipeline` (one call, all modules) and their `DbContext`s to `AddModuleDbContext<T>()`. There is no `IModule` and no per-module `Add<Module>Module` extension; from Packet 9 a module also owns an `IAuditCatalogSource`. |

## Workflow

### Step 1: Read the binding contract

Open
[ADR-0032](../../../docs/decisions/0032-exception-handling-logging-and-observability.md)
and
[33-cross-cutting-concerns.md](../../../docs/architecture/33-cross-cutting-concerns.md).
You should be able to recite, before you write a line of code:

- The eight pipeline stages (seven behaviors plus the handler) and their order
  (`Validation → Logging → AuditLog → TenantContext → Authorization → Transaction → OutboxFlush → Handler`).
- Step 7's historical name denotes the producer enrollment/invariant guard,
  not a buffered flush. Enqueue inserts immediately in the ambient transaction;
  its owner drains domain events before MUST audit/commit under ADR-0057.
- The Sentry-vs-OTel boundary (`ShouldCapture(ex)` table).
- The Serilog + OTLP wiring rule (no `AddOpenTelemetry().WithLogging()` alongside).
- The composition-root branching for `IErrorTrackingProvider`.

### Step 2: Check the foundation NuGet packages

Use [Directory.Packages.props](../../../backend/Directory.Packages.props)
for the Serilog, OpenTelemetry, resilience and Sentry versions. Keep the
`Sentry` package in `LearnStack.Infrastructure.ErrorTracking`.
`Modules_Do_Not_Reference_Sentry_SDK_Directly` checks module dependencies.

### Step 3: Wire Serilog as the primary logger

Use `WireSerilog` in the [API foundation](../../../backend/src/LearnStack.Api/Composition/CrossCuttingFoundationExtensions.cs).
Resolve the correlation and redaction enrichers from DI. Preserve compact
console output and the mode and endpoint checks on the OTLP sink.

**Do not** also register `AddOpenTelemetry().WithLogging()` —
[ADR-0032 § Sub-decision 8](../../../docs/decisions/0032-exception-handling-logging-and-observability.md)
forbids it.

### Step 4: Register `ITenantContextAccessor` (singleton, AsyncLocal-backed)

Per [ADR-0032 § Sub-decision 10](../../../docs/decisions/0032-exception-handling-logging-and-observability.md),
OTel processors are singletons, and `ITenantContext` is registered transient and
resolved from the accessor on every access — a singleton that injected it directly
would pass DI validation and then pin one request's value for the process lifetime.
Register the singleton accessor *before* the OTel pipeline so
`TenantContextSpanProcessor` can resolve it:

```csharp
builder.Services.AddLearnStackObservabilityServices();
```

[ObservabilityRegistration](../../../backend/src/LearnStack.Infrastructure.Observability/ObservabilityRegistration.cs)
owns the singleton accessor. Its `AsyncLocal` context is set and restored by
`TenantResolverMiddleware` for HTTP, `JobExecutor` for validated durable jobs
and `InProcessEventBus` and `DeliveryExecutor` for integration events.
`PlatformOperatorActExecutor` owns the operator act scope. Modules never write it.
`HubCorrelationMiddleware` for `/api/internal/*` is a
[Phase 02c](../../../docs/roadmap/phase-02c-hub-foundation.md) target.

### Step 5: Wire OpenTelemetry tracing and metrics

Follow `WireOpenTelemetry` in the [API foundation](../../../backend/src/LearnStack.Api/Composition/CrossCuttingFoundationExtensions.cs).
Use the configured resource identity.

```csharp
var serviceName = builder.Configuration["Telemetry:Service:Name"] ?? "learnstack-api";
var serviceVersion = builder.Configuration["Telemetry:Service:Version"] ?? "0.0.0-dev";
```

Keep the `learnstack.*` source and meter filters, tenant and Identity span
processors, metric views and exemplar restrictions. Export over OTLP only
with a configured endpoint and a mode permitting network export.
`SelfHostedAirGapped` retains traces and metrics in process. Phase 11 owns the
file exporter.

### Step 6: Register `IErrorTrackingProvider`

Reuse [AddLearnStackErrorTracking](../../../backend/src/LearnStack.Infrastructure.ErrorTracking/ErrorTrackingRegistration.cs)
with the same secret provider and mode selected at the composition root.

```csharp
builder.Services.AddLearnStackErrorTracking(
    secretProvider, builder.Configuration, deploymentMode, builder.Environment.EnvironmentName);
```

Modules never reference `Sentry.SentrySdk`. The architecture test
`Modules_Do_Not_Reference_Sentry_SDK_Directly` enforces it.

### Step 7: Register the L1 `IExceptionHandler`

```csharp
services.AddProblemDetails();
services.AddExceptionHandler<LearnStackExceptionHandler>();
// in pipeline:
app.UseExceptionHandler();
```

`LearnStackExceptionHandler` (in `LearnStack.Api`) builds the Problem
Details body, calls `Activity.Current.RecordException + SetStatus(Error)`,
and dispatches to `IErrorTrackingProvider.CaptureAsync` only when
`ShouldCapture(ex)` returns true (see
[09-error-handling.md § Sentry vs OpenTelemetry — Error Capture Boundary](../../../docs/standards/09-error-handling.md)).

### Step 8: Use the shared MediatR registration (7 behaviors plus handler)

The foundation call in Step 12 invokes
`services.AddLearnStackMediatRPipeline(handlerAssemblies)` once. That shared
helper registers the audit, producer and transaction coordinators, validators
and `MediatRPipelineRegistration.CanonicalBehaviorOrder`. Do not reconstruct
the behavior chain with a separate `AddMediatR` call or call the helper again
after the foundation. A separate registration path can bypass shared services;
repeating the shared helper is idempotent but needlessly obscures ownership.
`Registering_The_Pipeline_Twice_Registers_It_Once` protects that idempotency.
`MediatR_Pipeline_Order_Matches_Canonical_Sequence` verifies
the actual order, including `OutboxFlushBehavior` at position seven.

Do **not** add an `ExceptionHandlingBehavior`. The `AuditLogBehavior` catches
handler exceptions, writes the failure audit, and rethrows via
`ExceptionDispatchInfo`; the L1 `IExceptionHandler` is the final catch site.

### Step 9: Register the `IProviderResilience<TPort>` extension

In `LearnStack.Infrastructure.Resilience`:

```csharp
public static class ProviderResilienceRegistration
{
    public static IServiceCollection AddProviderResilience<TPort>(
        this IServiceCollection services,
        IConfiguration configuration,
        string portName)
        where TPort : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);

        var options = configuration
            .GetSection($"Resilience:{portName}")
            .Get<ResilienceOptions>() ?? new ResilienceOptions();

        services.AddSingleton<IProviderResilience<TPort>>(
            _ => new ProviderResilience<TPort>(portName, options));

        return services;
    }
}
```

This is the shipped shape, verbatim from
`ProviderResilienceRegistration.cs`. It does **not** decorate the port: C# forbids a
type parameter as a base type, so no `ResilientProviderAdapter<TPort>` can satisfy
`: TPort`. Adapters take `IProviderResilience<TPort>` as a constructor collaborator
and route outbound calls through `Pipeline.ExecuteAsync` themselves. Registering the
base adapter (`AddSingleton<TPort, TImpl>()`) is the caller's job, not this helper's.

The composition root calls this extension once per provider port (see
[add-provider-adapter](../add-provider-adapter/SKILL.md) for the per-adapter
work).

### Step 10: Wire `Result<T>.ToActionResult()` extension

In `LearnStack.Api.Common`:

```csharp
public static class ResultExtensions
{
    public static IActionResult ToActionResult<T>(this Result<T> result)
        => result.IsSuccess
            ? new OkObjectResult(result.Value)
            : new ObjectResult(ProblemDetailsFactory.For(result.Error!))
            {
                StatusCode = HttpStatusMap.For(result.Error!.Code)
            };
}
```

Controllers stay thin:

```csharp
[HttpPost]
public async Task<IActionResult> Create(CreateCourseCommand cmd, CancellationToken ct)
    => (await _mediator.Send(cmd, ct)).ToActionResult();
```

No action filter, no `ResultUnwrapBehavior`. Explicit beats magic.

### Step 11: Preserve automatic analyzer wiring

`backend/src/Directory.Build.props` automatically references the in-tree
`backend/analyzers/LearnStack.Analyzers` project with
`OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"`. It is not
a NuGet package. New production C# projects inherit this wiring. Do not add
project-level
analyzer references or suppress these diagnostics with `NoWarn`.

- `LS0001` (`LearnStackException-DomainExceptionThrow`) retains its
  Domain/Application scope through the compiler-visible scope property.
- `LS0002` (`LearnStackException-SensitiveExceptionMessage`) covers bounded
  sensitive-name exception expressions in every production C# project. It is
  not data-flow analysis and covers no JavaScript/TypeScript.
- Use the severity and suppression rules in the linked catalogue.

[ADR-0032 Amendment 6](../../../docs/decisions/0032-exception-handling-logging-and-observability.md#amendment-6--sensitive-exception-message-diagnostic-2026-10-25)
and the [catalogue](../../../docs/standards/21-architecture-tests-catalogue.md#learnstackexception-sensitiveexceptionmessage-roslyn-analyzer)
own the exact scope, expression limits and proof obligations.

### Step 12: Pass all module assemblies to the host foundation

Module assemblies reach the foundation as arguments, not as separate registration
calls. `AddLearnStackCrossCuttingFoundation` discovers their integration-event
handlers and then hands the same assemblies to `AddLearnStackMediatRPipeline`
for the shared execution services, behavior chain and validator discovery. Keep
the complete assembly set in this one host call:

```csharp
// The shipped host entry point, called once: AddLearnStackCrossCuttingFoundation
// on the WebApplicationBuilder, taking the deployment mode and the assemblies whose
// integration-event handlers should be discovered.
builder.AddLearnStackCrossCuttingFoundation(
    deploymentMode,
    typeof(SomeConsumer).Assembly);
```

`AddCrossCuttingFoundation`, `AddModuleAudit`, `AddModuleTenancy`,
`AddModuleCustomization` and `AddModuleApi` do **not** exist — an earlier version of
this file named all five. What a module contributes today is its assembly marker and
one `AddModuleDbContext<T>()` line in `Composition/PersistenceCompositionExtensions.cs`
— `TenancyDbContext` since Packet 6, `CustomizationDbContext` since Packet 8 — which
`Program.cs` reaches through `AddLearnStackPersistence`, after the foundation call.

## Validation

- `dotnet build` succeeds for `LearnStack.Api`.
- Architecture tests pass:
  - `IExceptionHandler_Registered_AtStartup`
  - `MediatR_Pipeline_Order_Matches_Canonical_Sequence`
  - `OTel_Pipeline_Includes_TenantContextSpanProcessor`
  - `Logging_Goes_Through_Microsoft_Extensions_Logging`
  - `Modules_Do_Not_Reference_Sentry_SDK_Directly`
- Check `ValidationBehavior_DoesNotThrow_ValidationException` in the unit suite's
  `ValidationBehaviorTests` and its HTTP companion
  `CrossCuttingFoundationHttpTests` in the integration suite.
- Check `TenantContextSpanProcessor_DoesNotThrow_When_Context_Missing` in
  the unit suite's `TenantContextSpanProcessorTests`.
- Manual smoke: hit a known-bad endpoint, confirm Problem Details body
  carries the correct `code`, `correlationId`, and HTTP status; confirm the
  OTel span shows `SetStatus(Error)`; confirm Sentry receives the event in
  `Development` only as `NoOp` (no actual dispatch).
- Integration smoke: trigger a `Result.Fail(validation_failed)`, confirm
  the OTel span is `SetStatus(Ok)` and Sentry receives nothing.

## Common pitfalls

- **Adding `ExceptionHandlingBehavior` "just in case".** Forbidden by
  ADR-0032; `AuditLogBehavior` + L1 cover every path.
- **Registering both Serilog OTLP sink and OpenTelemetry `LoggerProvider`.**
  Duplicates every log line. The pipeline expects Serilog only.
- **Skipping `TenantContextSpanProcessor`.** Auto-instrumentation spans
  show up with no `tenant.id` and Tempo searches become useless.
- **Reading `DeploymentMode` from inside a module.** Forbidden — the
  composition root selects implementations once. Architecture test
  `Modules_Do_Not_Reference_DeploymentMode` catches it.
- **Capturing every exception to Sentry, including `OperationCanceled`
  and 4xx provider responses.** Sentry noise. The `ShouldCapture` switch is
  binding.
- **Hand-rolling retry / circuit breaker inside an adapter.** The policy comes from
  `IProviderResilience<TPort>.Pipeline`, built from configuration. The adapter
  *invokes* it via `Pipeline.ExecuteAsync`; nothing wraps the adapter on its behalf.

## References

- [ADR-0032 Exception Handling, Logging, and Observability Architecture](../../../docs/decisions/0032-exception-handling-logging-and-observability.md)
- [33-cross-cutting-concerns.md](../../../docs/architecture/33-cross-cutting-concerns.md)
- [09-error-handling.md](../../../docs/standards/09-error-handling.md)
- [10-observability.md](../../../docs/standards/10-observability.md)
- [02-backend-coding.md § Pipeline Behaviors](../../../docs/standards/02-backend-coding.md)
- [20-infrastructure-stack.md § Composition Root and Deployment Mode](../../../docs/standards/20-infrastructure-stack.md)
- [Phase 02a Roadmap](../../../docs/roadmap/phase-02a-kernel-tenancy.md)
- [add-provider-adapter](../add-provider-adapter/SKILL.md)
- [add-mediatr-handler](../add-mediatr-handler/SKILL.md)
