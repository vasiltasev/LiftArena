# 0002. Shared database with `GymId` and row-level security

Status: Accepted · Date: 2026-12-05

## Context

LiftArena is multi-tenant: every gym is a tenant, and one gym must never see another gym's members, payments or
schedules. A data leak between gyms would be the most serious bug the product could have. The platform also has to
stay cheap to run and simple to migrate while there are few tenants.

## Decision

- **One shared PostgreSQL database.** Every tenant-scoped table has a `GymId` column, **child tables included**, so isolation never depends on joins.
- **Layer 1: EF Core global query filters** add `WHERE GymId = @currentGym` to every query automatically.
- **Layer 2: Postgres row-level security** on every tenant table: `USING (gym_id = nullif(current_setting('app.current_gym_id', true), '')::uuid)`, same `WITH CHECK` for writes. An unset or empty value matches no rows, so a missing tenant shows nothing, never everything.
- **How the current gym reaches Postgres** (revised while implementing, #9): EF runs most queries without an explicit transaction, so a per-transaction `set_config(..., true)` would vanish after one statement. Instead an EF connection interceptor writes the session setting `set_config('app.current_gym_id', <gym or ''>, false)` every time EF opens a connection. That is safe with connection pooling because the value is overwritten on every open.
- **Two database roles.** The API and worker connect as `liftarena_app` (data access only, RLS applies). Tables are owned by the migrations role, which RLS doesn't restrict (no `FORCE`): it is the dedicated bypass role for migrations and, later, deliberate cross-gym jobs. Superusers and owners skip RLS, so the API must never connect as one.
- The current gym comes from the route (`/api/v1/gyms/{gymId}/...`) and is checked against the user's roles at that gym before anything runs (an endpoint filter on the route group, cached for 30 seconds). Not being part of a gym returns **404**, identical to a gym that doesn't exist.
- **Integration tests** prove that a user of Gym A gets nothing from Gym B, for every module.
- Not tenant-scoped on purpose: `User` and other per-person data (tokens, push devices, preferences, workouts), plus system tables (`PlatformPlan`, outbox, Stripe inbox).

## Own rows (#20)

A person's own data across gyms (`GET /me/gyms`) has no gym to select. A second, **read-only** policy `own_rows`
allows rows of the current user: the connection also sends `app.current_user_id` (set from the JWT, or by background
handlers acting for a person). Postgres combines permissive policies with OR, so tenant isolation still governs every
other read and all writes. In EF the tenant query filter is skipped for that one query (`IgnoreQueryFilters`) and
replaced by an explicit `user_id = me`. Tests check, as the restricted app role, that each user sees exactly their own
rows and nobody's else. Helper: `migrationBuilder.AllowReadingOwnRows(schema, table, condition)`.

## Public read (#27)

Gym search reads every gym's open locations and logos, which are public anyway (they are on each gym's public page).
Two tables get a third, **read-only** policy `public_read`: `tenancy.locations` (only `is_active` rows) and
`tenancy.gym_brandings`. Writes stay gym-scoped, and every other table (people, roles, offers, payments) stays fully
isolated. A test checks this as the restricted app role: with no gym selected it sees the open locations of a gym but
none of its people, roles or offers, and can't update its locations. Helper:
`migrationBuilder.AllowPublicRead(schema, table, condition)`.

## Alternatives

- **Schema per tenant.** Stronger isolation, but every migration runs once per gym, and the number of schemas grows with customers.
- **Database per tenant.** Strongest isolation, but expensive and operationally heavy for a small SaaS.
- **Query filters only.** Simple, but one raw SQL query or a forgotten filter would leak data. RLS catches what the application misses.

## Consequences

- Cheap and simple: one database, one set of migrations.
- Defense in depth: even a bug in application code cannot read another gym's rows.
- Every entity must declare `ITenantScoped` (has `GymId`, gets the query filter automatically) or `INotTenantScoped`. Every tenant table needs `migrationBuilder.EnableTenantIsolation(...)` in its migration. Integration tests fail if an entity is undecided, a tenant table lacks a filter or policy, or a table has `gym_id` without being tenant-scoped.
- Background jobs that work across gyms must set the tenant explicitly per gym, or run as a dedicated role that bypasses RLS, used only by the worker.
- A very large tenant could later be moved to its own database if needed; the `GymId` design doesn't prevent it.

## Access rules in the tenant filter (#77)

Besides "is this person part of the gym", the filter enforces two gym-wide rules before any endpoint runs:

- **Only `Active` people get in.** `Left` (or never joined) answers 404 like any other gym; `Suspended` answers 403
  `tenancy.membership_suspended`, because the person already knows the gym exists and the app should explain.
- **A gym that is suspended, cancelled or past its trial is read-only:** GET works, other methods answer 403
  `tenancy.gym_read_only`, except endpoints marked `.AllowWhenGymReadOnly()` (e.g. paying the subscription, later).
  `GET /gyms/{id}/me` returns `gymReadOnly` so the apps can show a banner.

The filter caches each person's access for 30 seconds. `TenancyDbContext.SaveChangesAsync` drops a gym's cached
entries whenever it saves a change to the gym, its people, roles or staff locations (a per-gym generation number in
the cache key), so such changes apply on the next request. With several API instances the other instances catch up
within the 30 seconds.
