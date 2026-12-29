# LearnStack Backend

The .NET 10 modular monolith provides the shared education foundation for
institution sites and the proposed live lesson marketplace. The marketplace
plan defines the public projection of approved listings, seller scope and commerce
authority on top of that foundation.
[Marketplace contracts](../docs/architecture/34-course-marketplace-scoping.md)

The [architecture standard](../docs/standards/01-architecture-standards.md)
defines module layout. The [module boundaries](../docs/architecture/03-module-boundaries.md)
describe the dependency direction enforced in the source.

## Layout

```
backend/
  LearnStack.slnx                          # solution (modern XML format)
  Directory.Build.props                    # net10.0, nullable, CI warnings-as-errors
  Directory.Packages.props                 # central package management
  global.json                              # SDK pin

  analyzers/LearnStack.Analyzers/          # internal build analyzer, never packaged
  src/
    LearnStack.SharedKernel/               # ids, results, kernel primitives
    LearnStack.Domain/                     # core domain (cross-module shared)
    LearnStack.Application.Contracts/      # cross-module contracts root
    LearnStack.Application/                # composition pipeline (MediatR + validators)
    LearnStack.Infrastructure/             # EF + cross-cutting infra
    LearnStack.Infrastructure.Audit/       # ADR-0033 audit pipeline plumbing
    LearnStack.Infrastructure.ErrorTracking/
    LearnStack.Infrastructure.Observability/
    LearnStack.Infrastructure.Resilience/
    LearnStack.Infrastructure.Validation/
    LearnStack.Api/                        # ASP.NET host
    LearnStack.Tools.IdentityAuthorityInstaller/ # deployment-only identity anchor and Audit witness key
    LearnStack.Tools.IdentityAuthorityRebind/    # offline controlled issuer rebind (ADR-0104)
    LearnStack.Tools.Seeder/               # finite development data/adoption

    Modules/
      Tenancy/                             # 4-package layout per module
      Identity/                            # global binding + scoped foundation
      Customization/                       # ADR-0018 tenant customization aggregates
      Audit/                               # AuditEntry aggregate (ADR-0033)
      Content/
      Media/
      Education/
        LearnStack.Modules.Education.Application/
        LearnStack.Modules.Education.Application.Contracts/
        LearnStack.Modules.Education.Domain/
        LearnStack.Modules.Education.Infrastructure/

  tests/
    LearnStack.Tests.Unit/
    LearnStack.Tests.Integration/          # offline HTTP + real Postgres/Keycloak
    LearnStack.Tests.Architecture/         # NetArchTest + filesystem invariants
    LearnStack.Tests.Contract/
    LearnStack.Tests.*Probe/               # isolated process proofs
    Fixtures/                              # shared fixture source
    AuthorizationEvidenceProof/            # shared barrier harness
```

**No `Verticals/` folder** — ADR-0018 supersedes ADR-0011. Tenant-specific shapes live as
**tenant customization data** owned by the `Customization` module, not as code. The
`No_Source_Folder_Named_Verticals` architecture test enforces this.

## Prerequisites

- [global.json](global.json) pins the minimum .NET SDK for local and CI builds.
  The `rollForward: latestFeature` policy allows newer SDKs in the 10.0 line.
  Install the .NET 10 SDK from <https://dotnet.microsoft.com/download/dotnet/10.0>
  before `dotnet build`.
- A local infrastructure stack — see [../infra/compose/dev.yml](../infra/compose/dev.yml).
- Install the matching identity authority before API startup, following
  [Identity deployment](../docs/modules/identity/README.md#global-implementation-and-deployment).
  Runtime uses application credentials; the migration credential stays deploy-only.

## Common Commands

```bash
# Restore + build
dotnet build LearnStack.slnx

# Run the API with its runtime configuration already supplied
# (defaults to http://localhost:5080)
dotnet run --project src/LearnStack.Api

# Tests by suite
dotnet test tests/LearnStack.Tests.Unit
dotnet test tests/LearnStack.Tests.Architecture
dotnet test tests/LearnStack.Tests.Integration       # needs docker for Testcontainers
dotnet test tests/LearnStack.Tests.Contract
```

The direct API command reads process/.NET configuration, not the root `.env`.
For the owned local API and native HTTPS web lifecycle, run `make demo` from
the repository root; it projects the selected private environment. The
[root quick start](../README.md#quickstart) owns setup, and
[test guidance](../.claude/skills/run-tests-locally/SKILL.md) owns suite selection.
