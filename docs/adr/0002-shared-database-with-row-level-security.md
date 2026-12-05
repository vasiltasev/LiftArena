# 0002. Shared database with `GymId` and row-level security

Status: Accepted · Date: 2026-12-05

## Context

LiftArena is multi-tenant: every gym is a tenant, and one gym must never see another gym's members, payments or
schedules. A data leak between gyms would be the most serious bug the product could have. The platform also has to
stay cheap to run and simple to migrate while there are few tenants.

## Decision

- **One shared PostgreSQL database.** Every tenant-scoped table has a `GymId` column, **child tables included**, so isolation never depends on joins.
- **Layer 1: EF Core global query filters** add `WHERE GymId = @currentGym` to every query automatically.
- **Layer 2: Postgres row-level security** on every tenant table: `USING (gym_id = current_setting('app.current_gym_id')::uuid)`. The current gym is set per transaction with `set_config('app.current_gym_id', ..., true)`, which is safe with connection pooling.
- The current gym comes from the route (`/api/v1/gyms/{gymId}/...`) and is checked against the user's roles at that gym before anything runs.
- **Integration tests** prove that a user of Gym A gets nothing from Gym B, for every module.
- Not tenant-scoped on purpose: `User` and other per-person data (tokens, push devices, preferences, workouts), plus system tables (`PlatformPlan`, outbox, Stripe inbox).

## Alternatives

- **Schema per tenant.** Stronger isolation, but every migration runs once per gym, and the number of schemas grows with customers.
- **Database per tenant.** Strongest isolation, but expensive and operationally heavy for a small SaaS.
- **Query filters only.** Simple, but one raw SQL query or a forgotten filter would leak data. RLS catches what the application misses.

## Consequences

- Cheap and simple: one database, one set of migrations.
- Defense in depth: even a bug in application code cannot read another gym's rows.
- Every new tenant table must get a `GymId` and an RLS policy; a test checks that none is missing.
- Background jobs that work across gyms must set the tenant explicitly per gym, or run as a dedicated role that bypasses RLS, used only by the worker.
- A very large tenant could later be moved to its own database if needed; the `GymId` design doesn't prevent it.
