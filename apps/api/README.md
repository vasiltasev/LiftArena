# apps/api

The ASP.NET Core (.NET 10) backend: a modular monolith with one module per business area, plus unit, integration
and architecture tests. Layout and conventions: [`docs/architecture.md`](../../docs/architecture.md).

## Run

```bash
cd apps/api
dotnet build                                   # warnings are errors
dotnet test                                    # Microsoft.Testing.Platform runner (set in /global.json)
dotnet test --coverage --coverage-output-format cobertura --results-directory TestResults   # + coverage, as CI does
dotnet run --project src/LiftArena.Host -- --mode migrate   # create/update the database (+ demo gyms in Development)
dotnet run --project src/LiftArena.Host -- --mode demo      # replace the demo gyms with three months of sample data
dotnet run --project src/LiftArena.Host        # API on http://localhost:5080
dotnet run --project src/LiftArena.Host --launch-profile worker   # worker mode: run due work, exit
```

In development:

| URL | What |
|---|---|
| http://localhost:5080/scalar | Interactive API docs |
| http://localhost:5080/openapi/v1.json | OpenAPI document (source of the TypeScript client) |
| http://localhost:5080/health/live · `/health/ready` | Health checks |
| http://localhost:5080/api/v1/public/gyms/iron-peak | Example endpoint (demo gym seeded by migrate mode) |

## Layout

```
LiftArena.slnx
Directory.Build.props          net10.0, nullable, warnings as errors, analyzers (all projects)
Directory.Packages.props       every NuGet version, in one place (Central Package Management)
src/
  LiftArena.Host/              Program.cs, --mode api|worker|migrate|demo
    Persistence/               shared NpgsqlDataSource, database health check, MigrationRunner
    Platform/                  JSON, ProblemDetails, OpenAPI, health checks, route groups, Serilog, OpenTelemetry
    Worker/                    worker mode
  BuildingBlocks/LiftArena.SharedKernel/
    Domain/                    Entity (UUID v7), Result + Error(code), Money, IDomainEvent
    Web/                       ApiGroups, Error → ProblemDetails, validation endpoint filter
    Persistence/               ModuleDbContext (conventions), AuditInterceptor, IVersioned (xmin), AddModuleDbContext
  Modules/Tenancy/
    LiftArena.Tenancy.Contracts/   public: ITenancyApi, GymSummary, GymStatus
    LiftArena.Tenancy/             internal: Domain/, Features/<UseCase>/, Persistence/ (DbContext, migrations), TenancyModule.cs
tests/
  LiftArena.ArchitectureTests/  module boundary rules (ADR 0001), ArchUnitNET
  LiftArena.IntegrationTests/   real PostgreSQL 17 via Testcontainers (Docker must be running)
  LiftArena.SharedKernel.UnitTests/
```

## Database and migrations

PostgreSQL 17, EF Core (Npgsql), **one DbContext and one schema per module** (`tenancy`, `billing`, ...), all on one
shared connection pool. Local connection strings are in `appsettings.Development.json` (port 5433). Start the local
database and apply migrations with Docker Compose from the repository root (see the root README):

```bash
docker compose up -d db migrate
```

Conventions are applied by `ModuleDbContext`, so modules don't repeat them (and integration tests check them on the
real schema): snake_case names, UUID v7 IDs created in code, enums as `text`, `DateTimeOffset` as `timestamptz`,
`Money` as `<name>_amount bigint` + `<name>_currency char(3)`, audit columns `created_at` / `updated_at` /
`created_by` filled by `AuditInterceptor`, and `IVersioned.Version` mapped to Postgres's `xmin` for optimistic
concurrency (ETags).

Add a migration after changing a module's entities (`dotnet ef` is pinned in `/dotnet-tools.json`; run
`dotnet tool restore` once):

```bash
dotnet ef migrations add <Name> --project src/Modules/<Module>/LiftArena.<Module>   --startup-project src/LiftArena.Host --context <Module>DbContext --output-dir Persistence/Migrations
dotnet run --project src/LiftArena.Host -- --mode migrate
```

The API never changes the schema on startup. `--mode migrate` applies each module's migrations in registration
order using `ConnectionStrings:Migrations`; the API and worker use `ConnectionStrings:Database`. If a model change
has no migration, EF refuses to migrate and an integration test fails.

## Demo data (#206)

`--mode demo` replaces the two demo gyms (Iron Peak: Macedonian, two locations, Pro; Zen Flow: English, Starter) with
about three months of history relative to today: ~50 people, plans in every state (active, frozen, overdue, ending,
cancelled, expired, none), classes with bookings and no-shows, appointments incl. a weekly series, sauna slots,
check-ins with busy hours, staff hours, desk sales with daily cash drawers, workouts, messages and an announcement,
then rebuilds the analytics. It runs again safely (the nightly reset): the demo gyms' rows and the demo people's own
rows are deleted first; accounts are kept. Every demo account's password is `LiftArena-demo-1`, e.g.
`owner@ironpeak.local`, `marija.ilievska@ironpeak.local` (front desk), `marko.trajkovski@ironpeak.local` (trainer),
`elena.stojanovska@ironpeak.local` (member), `owner@zenflow.local`.

Accounts go through Identity's contract (real password hashing); the rest is written as fixture rows by
`Demo/DemoWriter.cs` in one transaction, with derived counts kept consistent. `DemoDataTests` runs it against the real
schema and reads the result through the API, so a migration that breaks it fails the tests.

## Multi-tenancy (ADR 0002)

Every route under `/api/v1/gyms/{gymId}` needs a signed-in user (401 otherwise; until #19 nobody can sign in, so
these routes answer 401 outside tests). The Tenancy module's `TenantResolutionFilter` then checks the user is part of
that gym (`gym_users`, not `Left`; cached 30 s) and fills `ITenantContext` with the gym, roles and locations. Not part
of the gym → **404 `tenancy.gym_not_found`**, exactly like a gym that doesn't exist.

Two layers keep gyms apart:

1. **EF query filter**: every `ITenantScoped` entity automatically gets `WHERE gym_id = <current gym>`; with no gym
   selected it matches nothing.
2. **Postgres row-level security**: the API connects as `liftarena_app`, and each tenant table has a policy on
   `app.current_gym_id`, which `TenantConnectionInterceptor` sets whenever EF opens a connection. Raw SQL or a
   forgotten filter still can't cross gyms.

Adding a tenant table: implement `ITenantScoped` (or `INotTenantScoped` if it belongs to no gym), and in its migration
call `migrationBuilder.EnableTenantIsolation("<schema>", "<table>")` (a module's first migration also calls
`GrantAppAccess("<schema>")`). Integration tests fail if any of this is missing.

Locally, `--mode migrate` creates the `liftarena_app` role and (Development only) gives it the password from
`ConnectionStrings:Database` (`.env` in Docker Compose, `appsettings.Development.json` with `dotnet run`). On a brand-new database EF logs one harmless error while it checks for its history
table before creating it.

## Permissions (#25)

- Endpoints under `/gyms/{gymId}` say **what** they need, never which role: `.RequirePermission(Permissions.LocationsManage)`.
  `SharedKernel/Authorization/Permissions.cs` maps every permission to roles in one table (from the roles column of
  `docs/api-design.md`); several roles add up. A unit test checks the table against the role rules, and an integration
  test fails if any gym endpoint (other than `GET /me`) declares no permission.
- It's an endpoint filter, not an ASP.NET policy: roles are per gym and only known after the tenant filter (a group
  filter, which always runs first). Missing permission → 403 `common.forbidden`; not in the gym at all → 404.
- **Location scope:** after the permission, handlers check `tenant.CanActAt(locationId)` (Owner = everywhere, others
  only their `StaffLocation`s), e.g. a Manager edits opening hours only at their own locations.
- `GET /gyms/{gymId}/me` returns the caller's `permissions`, so the apps hide what isn't allowed without copying the
  table. `/admin/*` needs the `PlatformAdmin` policy (`platform_admin` claim in the JWT).

## ETags and branding (#23)

- Editable config uses `IVersioned` (Postgres `xmin`, mapped for every entity type, including `Audited` 1:1 rows).
  `ETags` in SharedKernel: GET sets `ETag: "<xmin>"`; PUT must send `If-Match` (missing → 428
  `common.precondition_required`, stale → 412 `common.precondition_failed`), and EF also checks `xmin` in the UPDATE.
- `GET/PUT /gyms/{id}/branding`: three `#RRGGBB` colors + one of the DESIGN.md heading fonts; a gym that never saved
  gets LiftArena's neutral brand at version 0. The public gym endpoint includes the branding and its version (the phone's
  theme cache key). Logo / hero uploads are not built yet.

## Events, outbox and background jobs (ADR 0004)

- **Raise** an event in an entity: `Raise(new GymCreated(...))`. The event type needs `[EventName("module.something_happened")]`
  and lives in the module's `.Contracts` when other modules may react to it.
- **Saved automatically**: on `SaveChanges` an interceptor writes the module's events to its own `outbox_messages`, in
  the same transaction as the change.
- **Subscribe** from any module: `services.AddDomainEventHandler<GymCreated, SendWelcomeEmail>()`. Handlers run after
  commit, in their own scope with the event's gym as tenant, at least once (make them safe to repeat). A failing handler
  is retried with backoff (30 s, 1 min, 2 min, ... max 1 h, 10 attempts); handlers that succeeded aren't run again.
- **Incoming webhooks**: `db.StoreInboxMessageAsync("stripe", eventId, type, json, now, ct)` stores (duplicates are
  ignored); an `IInboxHandler` for that source and type handles it in the background.
- **Recurring / scheduled jobs**: Hangfire, registered in `Jobs/BackgroundWork.cs` (`RecurringJobs`). Dashboard:
  http://localhost:5080/admin/jobs (Development: open from this computer; elsewhere platform admins only).
- **Who runs it**: the API polls outbox + inbox every 2 s and runs a Hangfire server; `--mode worker` drains outbox +
  inbox, runs due Hangfire jobs and exits (Azure: a Container Apps Job every 5 minutes). `--mode migrate` installs
  Hangfire's tables in the `hangfire` schema.

## Accounts and login (Identity module, #19)

- `POST /api/v1/auth/register` → confirmation email (Mailpit locally) → `POST /auth/confirm-email` → `POST /auth/login`
  returns `{ accessToken, accessTokenExpiresAt, refreshToken, refreshTokenExpiresAt }`. Send `Authorization: Bearer <accessToken>`;
  renew with `POST /auth/refresh` (rotates). Sessions: `GET /api/v1/me/sessions`, `DELETE /me/sessions/{id}`.
- **Demo accounts** (Development, created by `--mode migrate`): `admin@liftarena.local` (platform admin) and
  `owner@ironpeak.local`, password `LiftArena-demo-1`.
- Settings `Auth:*`: `SigningKey` (32+ bytes; Development has one in appsettings, Azure reads Key Vault), lifetimes,
  `WebBaseUrl` for email links. Validated at startup.
- Rate limits per IP (`RateLimits:{policy}:PermitLimit|Window`): login 5/min, register 3/h, account emails 5/min.
- In integration tests the `X-Test-User` header still signs a user in directly; without it the real JWT is checked.

## Profile and account (#20)

- `GET /api/v1/me`, `PATCH /me` (only the fields sent change), `POST /me/change-password` (logs out other devices),
  `GET /me/gyms` (my gyms and roles, read through the "own rows" RLS policy), `DELETE /me` (password required;
  refused for a gym's only Owner; anonymizes, and `UserDeleted` lets every module clean up its own data).
- **Photo:** `POST /me/photo/upload-url` → `PUT` the file to the returned link with header `x-ms-blob-type: BlockBlob` →
  `POST /me/photo { fileName }` (the API checks size ≤ 2 MB and that it really is JPEG / PNG / WebP) → `DELETE /me/photo`.
- **Files locally:** Azurite (`docker compose up -d azurite`, Blob on http://localhost:10000). `Storage:ConnectionString`
  (Development: `UseDevelopmentStorage=true`), `Storage:PublicEndpoint` when clients reach storage at another address.
  Browser uploads need CORS on storage: locally the API sets it on Azurite at startup from
  `Storage:CorsAllowedOrigins` (Development and Compose: `http://localhost:5173`); in Azure it is left empty and
  Terraform (#12) sets the rule, so the API's identity never needs the right to change storage settings.

## Email (Notifications module, #18)

- **Send** from an outbox handler only: `IEmailService.SendAsync(new EmailRequest(to, name, "mk", gymId, new ReceiptContent(...), dedupeKey))`.
  Inside an HTTP request it throws. Create secret links (confirm / reset tokens) in the handler, never in the event.
- **Templates** are Razor components in `Modules/Notifications/.../Email/Templates` (shared `EmailLayout`, `EmailButton`),
  rendered with `HtmlRenderer`; texts in `Email/EmailText.resx` (English) and `EmailText.mk.resx` (Macedonian), same
  keys (tested). A plain-text part is generated from the HTML.
- **Preview** in Development: http://localhost:5080/dev/emails (`?lang=en`, `&brand=%23B91C1C`, `&text`).
- **Providers** (`Email:Provider`): `Smtp` (Mailpit locally: inbox at http://localhost:8025, SMTP on 1025; start it with
  `docker compose up -d mailpit`) or `Brevo` (HTTP API, `Email:Brevo:ApiKey` from Key Vault). Settings are validated at
  startup.
- **Delivery log** `notifications.email_messages`: one row per dedupe key; a retry never re-sends a `Sent` email.

## Docker

```bash
docker build -t liftarena-api apps/api
docker run --rm -e ConnectionStrings__Migrations="Host=..." liftarena-api --mode migrate
docker run -p 8080:8080 -e ConnectionStrings__Database="Host=..." liftarena-api
```

Multi-stage build, non-root user, port 8080. A new module adds its two `.csproj` COPY lines to the restore layer.

## Adding a module

Copy the shape of `Modules/Tenancy`:

1. `LiftArena.<Module>.Contracts` (public interfaces, DTOs, events other modules may subscribe to) and `LiftArena.<Module>` (everything
   `internal` except `<Module>Module`).
2. `<Module>Module.Add<Module>Module(services)` registers services, validators and the module's DbContext
   (`services.AddModuleDbContext<<Module>DbContext>("<schema>")`);
   `Map<Module>Endpoints(ApiGroups)` adds endpoints to the shared route groups.
3. One folder per use case in `Features/`: request + validator, handler (returns `Result<T>`), endpoint.
4. Error codes are namespaced by module (`scheduling.class_full`) and returned as `Error`, not thrown.
5. Call both registration methods in `Program.cs`. Modules reference only other modules' `.Contracts`
   (enforced by the architecture tests below).
6. Add both projects to `LiftArena.slnx`, the Host's references, and the restore step of the `Dockerfile` (it copies
   each `.csproj` first so restores are cached). Create the first migration with `migrationBuilder.GrantAppAccess("<schema>")`.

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
