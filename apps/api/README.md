# apps/api

The ASP.NET Core (.NET 10) backend: a modular monolith with one module per business area, plus unit, integration
and architecture tests. Layout and conventions: [`docs/architecture.md`](../../docs/architecture.md).

## Run

```bash
cd apps/api
dotnet build                                   # warnings are errors
dotnet test                                    # Microsoft.Testing.Platform runner (set in /global.json)
dotnet run --project src/LiftArena.Host        # API on http://localhost:5080
dotnet run --project src/LiftArena.Host --launch-profile worker   # worker mode: run due work, exit
```

In development:

| URL | What |
|---|---|
| http://localhost:5080/scalar | Interactive API docs |
| http://localhost:5080/openapi/v1.json | OpenAPI document (source of the TypeScript client) |
| http://localhost:5080/health/live · `/health/ready` | Health checks |
| http://localhost:5080/api/v1/public/gyms/iron-peak | Example endpoint (demo data until the database exists) |

## Layout

```
LiftArena.slnx
Directory.Build.props          net10.0, nullable, warnings as errors, analyzers (all projects)
Directory.Packages.props       every NuGet version, in one place (Central Package Management)
src/
  LiftArena.Host/              Program.cs, --mode api|worker
    Platform/                  JSON, ProblemDetails, OpenAPI, health checks, route groups, Serilog, OpenTelemetry
    Worker/                    worker mode
  BuildingBlocks/LiftArena.SharedKernel/
    Domain/                    Entity (UUID v7), Result + Error(code), Money, IDomainEvent
    Web/                       ApiGroups, Error → ProblemDetails, validation endpoint filter
  Modules/Tenancy/
    LiftArena.Tenancy.Contracts/   public: ITenancyApi, GymSummary, GymStatus
    LiftArena.Tenancy/             internal: Domain/, Features/<UseCase>/, Persistence/, TenancyModule.cs
tests/
  LiftArena.ArchitectureTests/  module boundary rules (ADR 0001), ArchUnitNET
  LiftArena.SharedKernel.UnitTests/
```

## Adding a module

Copy the shape of `Modules/Tenancy`:

1. `LiftArena.<Module>.Contracts` (public interfaces, DTOs, integration events) and `LiftArena.<Module>` (everything
   `internal` except `<Module>Module`).
2. `<Module>Module.Add<Module>Module(services)` registers services and validators;
   `Map<Module>Endpoints(ApiGroups)` adds endpoints to the shared route groups.
3. One folder per use case in `Features/`: request + validator, handler (returns `Result<T>`), endpoint.
4. Error codes are namespaced by module (`scheduling.class_full`) and returned as `Error`, not thrown.
5. Call both registration methods in `Program.cs`. Modules reference only other modules' `.Contracts`
   (enforced by the architecture tests below).

## Architecture rules

`tests/LiftArena.ArchitectureTests` turns ADR 0001 into tests, so `dotnet test` (and CI) fails when a boundary is
broken. Modules are discovered from the Host's references, so a new module is checked without editing the tests.

| Rule | How it's checked |
|---|---|
| A module uses only itself, SharedKernel and other modules' `.Contracts` | Compiled type dependencies (ArchUnitNET) |
| Module projects reference only SharedKernel and `*.Contracts` | The `.csproj` files (also catches unused references) |
| Implementation types are `internal`, except `<Module>Module` | Type visibility |
| `.Contracts` don't depend on implementations, EF Core or ASP.NET Core | Type dependencies + `.csproj` package references |
| SharedKernel doesn't depend on any module or the Host | Type dependencies |

A failing test names the offending type or reference, e.g.
`LiftArena.Tenancy.BoundaryBreaker → LiftArena.Probe.ProbeSecret`.
