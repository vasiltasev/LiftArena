# LiftArena: System Architecture

How the parts of LiftArena fit together: clients, the backend, the database, external services, and how it all
runs and gets deployed. The data model is in [`diagrams/erd.md`](diagrams/erd.md); the reasons behind the biggest
decisions are in [`adr/`](adr/README.md).

- [1. The big picture](#1-the-big-picture)
- [2. The backend](#2-the-backend)
- [3. The frontends](#3-the-frontends)
- [4. Running and deploying](#4-running-and-deploying)

## 1. The big picture

```mermaid
flowchart LR
    subgraph Clients
        mob["Mobile app<br/>Expo / React Native<br/>members, trainers, specialists"]
        web["Web app<br/>React SPA<br/>owners, managers, front desk"]
        kiosk["Kiosk<br/>web app in kiosk mode"]
    end

    subgraph Cloudflare
        pages["Cloudflare Pages<br/>static web files"]
    end

    subgraph Azure
        api["API container<br/>ASP.NET Core<br/>REST + SignalR hub<br/>+ jobs while awake"]
        worker["Worker job<br/>same image, worker mode<br/>every 5 min"]
        db[("PostgreSQL<br/>one database,<br/>one schema per module")]
        blob["Blob Storage<br/>logos, photos,<br/>signatures, PDFs"]
        kv["Key Vault<br/>secrets"]
        ai["Application Insights<br/>logs, traces, alerts"]
    end

    subgraph External
        stripe["Stripe"]
        brevo["Brevo email"]
        expo["Expo Push"]
    end

    web --> pages
    mob -- "HTTPS + WebSocket" --> api
    web -- "HTTPS + WebSocket" --> api
    kiosk -- "HTTPS + WebSocket" --> api
    mob -. "upload with short-lived link" .-> blob
    web -. "upload with short-lived link" .-> blob
    api --> db
    worker --> db
    api --> kv
    worker --> kv
    api --> ai
    worker --> ai
    stripe -- webhooks --> api
    api --> stripe
    worker --> brevo
    worker --> expo
```

| Part | Technology | Hosting |
|---|---|---|
| Mobile app | React Native + Expo, TypeScript | Expo Go / Android APK (EAS Build) |
| Web app (dashboard, front desk, kiosk, public gym pages, platform admin) | React + TypeScript + Vite | Cloudflare Pages |
| API + SignalR hub | ASP.NET Core (.NET 10), Minimal APIs | Azure Container Apps (scales to zero) |
| Worker | Same image as the API, started with `--mode worker` | Azure Container Apps Job, every 5 minutes |
| Database | PostgreSQL | Azure Database for PostgreSQL Flexible Server |
| Files | Azure Blob Storage | Uploaded directly by clients with short-lived SAS links |
| Secrets | Azure Key Vault | Read through a managed identity (no passwords) |
| Monitoring | OpenTelemetry → Application Insights | |
| Payments | Stripe (test mode) + manual cash / bank transfer | |
| Email / push | Brevo / Expo Push | |

**Key points**
- **One backend codebase, one Docker image, three modes.** `api` serves requests and runs background jobs while it's awake. `worker` wakes every 5 minutes, runs anything due (reminders, outbox, expiries), and exits, so time-based work happens even while the API is scaled to zero. `migrate` applies every module's migrations and exits; it runs once before each release with a database role that may change the schema (the API's role can't).
- **Uploads skip the API.** The API hands out a create-only link valid for a few minutes to the `uploads` staging container; the client uploads straight to Blob Storage. The API then checks the file (size, real type by its first bytes, owner folder), because a signed link can't limit size or type, and copies the checked bytes to the final container under a name it chose, with the detected content type (so rewriting the upload later changes nothing). Unconfirmed uploads are deleted hourly after an hour; upload links are rate-limited per user. Containers are private; files are read through short-lived links that fix the content type and `inline` disposition. The exception is the **public `branding` container** (gym logos and cover photos, #23): they are public anyway and emails embed the logo, where a signed link would expire, so files there have permanent unsigned addresses (anonymous read of single files, no listing; random names; `Cache-Control: immutable` because a new upload gets a new name). In Azure the storage account must allow public blob access for that container (Terraform, #12). Modules use `IFileStorage` (SharedKernel); the Azure Blob adapter lives in the host (Azurite locally, managed identity with user delegation SAS in Azure).
- **Secrets never live in environment variables or the repo.** Containers prove their identity to Azure (managed identity) and read Key Vault.

## 2. The backend

### Solution layout

```
apps/api/
├─ src/
│  ├─ LiftArena.Host/                 Program.cs, middleware, auth, SignalR hub, --mode api|worker|migrate
│  ├─ BuildingBlocks/
│  │  └─ LiftArena.SharedKernel/      base entity, Result type, Money, domain events,
│  │                                  outbox, inbox, tenant context, audit log writer, clock
│  └─ Modules/
│     ├─ Tenancy/        gyms, locations, branding, settings, staff, invitations
│     ├─ Identity/       users, login, tokens
│     ├─ Billing/        services, offers, entitlements, CanUse, member plans, payments, Stripe
│     ├─ Scheduling/     spaces, classes, bookings, waitlist, appointments, facilities
│     ├─ CheckIn/        QR, kiosks, check-ins, time clock
│     ├─ Notifications/  email now (#18); notifications, deliveries, preferences, announcements in Phase 3
│     ├─ Messaging/      conversations, messages
│     ├─ Training/       exercises, workouts, body measurements
│     ├─ Waivers/        templates, signed waivers, PDFs
│     ├─ Audit/          the append-only audit log table (schema audit) and its page
│     ├─ Sales/          products, stock ledger, front desk sales, cash drawer
│     └─ Analytics/      summary tables, dashboard queries
└─ tests/
   ├─ <Module>.UnitTests/
   ├─ LiftArena.IntegrationTests/     real API + real Postgres (Testcontainers)
   └─ LiftArena.ArchitectureTests/    enforces module boundaries
```

### Module boundaries

Every module is two projects:

| Project | Contains | Visibility |
|---|---|---|
| `<Module>.Contracts` | Public interfaces (e.g. `IBillingApi.CanUse(...)`), request/response types, integration events (e.g. `PaymentFailed`) | Public: other modules may reference it |
| `<Module>` | Domain, features, persistence, endpoints | `internal`: nobody else may reference it |

**Architecture tests** run in CI and fail the build if a module references another module's implementation or
tables. The monolith stays modular by rule, not by good intentions. See [ADR 0001](adr/0001-modular-monolith.md).

### Inside a module: vertical slices

Each feature lives in one folder with everything it needs, instead of being spread across layers:

```
Scheduling/
├─ Domain/              ClassSession, ClassBooking, ... (business rules live in the entities)
├─ Features/
│  ├─ BookClass/        BookClassEndpoint.cs, BookClassHandler.cs, BookClassValidator.cs
│  ├─ CancelBooking/
│  └─ ...
├─ Persistence/         SchedulingDbContext, entity configurations, migrations
└─ SchedulingModule.cs  registers the module's services and endpoints
```

| Concern | Choice |
|---|---|
| HTTP endpoints | **Minimal APIs**, grouped with route groups (`/api/v1/gyms/{gymId}/...`); tenant resolution and auth configured once per group |
| Use cases | Plain handler classes injected into endpoints (no MediatR) |
| Validation | FluentValidation |
| Errors | ProblemDetails (RFC 7807) |
| Data access | EF Core, one DbContext per module |
| Time | Injected `TimeProvider`, so tests use a fixed clock |
| API docs | Built-in OpenAPI document; a TypeScript client is generated from it into `packages/shared` |
| Versioning | URL prefix `/api/v1` |

### Database layout

- **One PostgreSQL database, one schema per module** (`tenancy`, `identity`, `billing`, `scheduling`, `checkin`, `notifications`, `messaging`, `training`, `waivers`, `sales`, `analytics`). Each module owns its migrations (history table in its own schema); `--mode migrate` applies them all, module by module, before a release. (EF migration bundles cover one DbContext each, so with a DbContext per module a migrate mode of the same image replaces a bundle per module.)
- **No foreign keys across modules.** A cross-module reference (e.g. `ClassBooking.MemberPlanId`) is an ID whose correctness is guaranteed through the owning module's contract. Inside a module, full foreign keys.
- **Consistency:** when one request touches two modules whose data must agree (Scheduling books a class, Billing records the usage), both run **in the same database transaction**. Side effects that may lag (notifications, analytics) go through the **outbox** and happen afterwards. See [ADR 0004](adr/0004-transactional-outbox-and-stripe-inbox.md).
- **Tenant isolation:** EF Core global query filters plus Postgres row-level security on every tenant table. See [ADR 0002](adr/0002-shared-database-with-row-level-security.md).

### The request pipeline

```mermaid
flowchart TB
    req["HTTP request"] --> rl["Rate limiter<br/>(strict on login, QR scan, public pages)"]
    rl --> authn["Authentication<br/>(JWT: who is the user)"]
    authn --> tenant["Tenant resolution<br/>gymId from route → user's roles + locations at this gym (short cache)"]
    tenant --> authz["Authorization policy<br/>(role + location)"]
    authz --> val["Validation<br/>(FluentValidation)"]
    val --> handler["Handler"]
    handler --> ef["EF Core<br/>query filter: GymId = current gym<br/>RLS: set_config('app.current_gym_id', ..., true)"]
    ef --> save["SaveChanges interceptors<br/>audit columns + domain events → outbox (same transaction)"]
    save --> resp["Response<br/>(or ProblemDetails error)"]
```

**Also part of the pipeline**
- **Idempotency keys** on booking and payment requests: a retried request (bad mobile connection) is recognized and not executed twice. Built as an endpoint filter (`.WithIdempotency<TContext>()`, #33): the key is claimed with an insert into the module's `idempotency_keys` table (unique per person + endpoint + key), a 2xx answer is stored as text and replayed byte for byte for 24 hours (`Idempotent-Replayed: true`), refusals release the key, a parallel duplicate gets 409, the same key with a different body 422. Daily cleanup with the outbox.
- **Outbox and inbox processing** use `SELECT ... FOR UPDATE SKIP LOCKED`, so the API and the worker never process the same message twice. Hangfire uses Postgres locks the same way for jobs. Each module has its own outbox / inbox tables; the API polls them every 2 s, worker mode drains them and then runs due Hangfire jobs (details in [ADR 0004](adr/0004-transactional-outbox-and-stripe-inbox.md)). Hangfire dashboard: `/admin/jobs` (platform admins).

### Real-time

One SignalR hub (`/hubs/live`) authenticated with the same JWT. The server authorizes every group join. Messages are
**hints**: clients react by refetching from the REST API, which stays the source of truth. One instance for now; a
Redis backplane would be added only when scaling out to several instances.

## 3. The frontends

| | Web | Mobile |
|---|---|---|
| Framework | React + TypeScript + Vite, React Router | Expo + Expo Router |
| Server data | TanStack Query | TanStack Query |
| Forms | React Hook Form + Zod | React Hook Form + Zod |
| Styling | Tailwind + shadcn/ui, gym branding through CSS variables | NativeWind, gym theme loaded per selected gym |
| Languages | react-i18next (mk / en) | react-i18next + expo-localization |
| Real-time | SignalR client | SignalR client |
| Secure storage | Access token in memory (see below) | Expo SecureStore (tokens, QR secret) |
| Push | — | expo-notifications |
| Payments | Stripe Checkout / Elements | Stripe React Native Payment Sheet |

**Shared code (`packages/shared`):** the TypeScript API client generated from the OpenAPI document, Zod validation
schemas, translations and constants. UI components are not shared (web and mobile draw screens differently).

**SignalR + TanStack Query:** a hint such as `SpotsChanged(sessionId)` invalidates that query, and TanStack Query
refetches it. Missed messages can't leave a screen showing wrong data.

**Login tokens:** mobile keeps them in SecureStore. On the web, the access token lives only in memory and the
refresh token is protected by rotation and reuse detection; `httpOnly` cookies come once LiftArena has its own domain.
See [ADR 0007](adr/0007-token-storage-web-vs-mobile.md).

## 4. Running and deploying

### Local development

`docker compose up` (repository root, settings in `.env`, template `.env.example`) starts:

| Service | Purpose |
|---|---|
| `db` | PostgreSQL (same major version as Azure) |
| `migrate` | Applies all module migrations, then exits |
| `api` | The backend in API mode |
| `mailpit` | Fake inbox for every email the app sends |
| `azurite` | Azure Blob Storage emulator for uploaded files (port 10000) |
| `stripe-cli` | Forwards Stripe test webhooks to the local API (Compose profile `stripe`: needs a Stripe test key) |

Web and mobile run with their own dev servers (`pnpm dev`, `npx expo start`). Push uses Expo's test setup.

### CI/CD (GitHub Actions)

| Workflow | Trigger | Steps |
|---|---|---|
| `ci-api` | Changes in `apps/api` | Build (warnings are errors), vulnerability scan, unit + architecture + integration tests |
| `ci-web` | Changes in `apps/web` or `packages/` | Lint, type-check, tests, build |
| `ci-mobile` | Changes in `apps/mobile` or `packages/` | Lint, type-check, tests |
| `infra` | Changes in `infra/` | `terraform plan` on the pull request; `apply` after merge, with manual approval |
| `deploy` | CI green on `main` | Build image → apply migrations → update API and worker → wait for `/health/ready` → build web → Cloudflare Pages |
| `mobile-release` | Version tag (`v*`) | EAS build → Android APK attached to a GitHub Release |

Azure login uses OIDC (no stored passwords). Deployments run one at a time.

### Observability

- **OpenTelemetry traces** follow a request from the API through the database and **into the outbox, the worker and the email or push provider**: the trace ID travels inside each outbox message.
- **Serilog** structured logs → Application Insights.
- **Health checks:** `/health/live` (process is up) and `/health/ready` (database reachable), used by Azure's startup, liveness and readiness probes.
- **LiftArena metrics** (meter `LiftArena`, #209): `liftarena.messages.parked`, `liftarena.webhooks.rejected`,
  `liftarena.jobs.runs` / `liftarena.jobs.duration` (by recurring job, counted by a Hangfire server filter). They exist
  for the alerts: a message that gave up, refused webhooks, a job that failed or stopped running.
- **Alerts** on 5xx spikes, the ready check, and the metrics above; an external uptime check once real gyms use it.
  What to do when one fires: `docs/runbook.md`.

### Security checklist

| Area | Measure |
|---|---|
| Tenant isolation | Query filters + row-level security + isolation tests |
| Authentication | Short-lived JWT access tokens, rotated refresh tokens with reuse detection |
| Authorization | Policies combining role and location |
| Secrets | Key Vault via managed identity |
| Abuse | Rate limiting on login, QR scans, public endpoints |
| Web | Strict Content Security Policy and security headers (Cloudflare `_headers`), CORS limited to the web app's origin |
| Uploads | Type and size limits, short-lived upload links |
| Audit | Append-only audit log for sensitive actions |
| Payments | Stripe webhook signatures verified; webhooks are the only source of payment status |
