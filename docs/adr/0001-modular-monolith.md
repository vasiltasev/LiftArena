# 0001. Modular monolith instead of microservices

Status: Accepted · Date: 2026-12-05

## Context

LiftArena has many distinct areas: tenancy, identity, billing, scheduling, check-in, notifications, messaging,
training, waivers and analytics. It is built and operated by one developer, hosted on a small budget, and must stay
easy to change while the product is still taking shape. At the same time, the areas should not turn into one tangle
where everything reads everything else's tables.

## Decision

Build **one deployable ASP.NET Core application** made of **strictly separated modules**:

- Each module has a public `<Module>.Contracts` project (interfaces, DTOs, integration events) and an `internal` implementation project.
- Modules may only reference other modules' `.Contracts`. **Architecture tests in CI** fail the build otherwise.
- Each module owns its own PostgreSQL schema and DbContext. No foreign keys across modules.
- Modules talk synchronously through contracts when data must agree (in the same transaction), and asynchronously through outbox events for side effects.
- The same image runs as the API and as a scheduled worker (`--mode api|worker`; `--mode migrate` applies migrations before a release).

## Alternatives

- **Microservices.** Independent deployment and scaling per service, but for one developer it means many pipelines, network calls instead of method calls, distributed transactions, service discovery and much higher hosting cost. None of the benefits are needed at this scale.
- **Traditional layered monolith** (one project per layer, as in the previous Ride Fixer project). Simple to start, but boundaries between business areas are not enforced, and features are spread across every layer.

## Consequences

- One deployment, one database, one debugger session: fast to build and cheap to host.
- Boundaries are enforced by the compiler (`internal`) and by architecture tests, not by discipline alone.
- A module could later be extracted into a service: it already has its own schema, contract and events.
- Cross-module queries need care: a module can't join another module's tables, so it asks through the contract or keeps its own read model (as Analytics does).
- The whole application scales as one unit. That's acceptable until load proves otherwise.
