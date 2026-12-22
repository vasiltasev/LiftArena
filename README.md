# LiftArena

[![ci-api](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-api.yml/badge.svg)](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-api.yml)
[![ci-web](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-web.yml/badge.svg)](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-web.yml)
[![ci-mobile](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-mobile.yml/badge.svg)](https://github.com/vasiltasev/LiftArena/actions/workflows/ci-mobile.yml)

A multi-tenant SaaS platform for gyms. Each gym gets its own branded web dashboard and a place in one shared mobile
app, and builds its own offers: memberships, training with a trainer, personal training, group classes, sauna,
massage and more.

**Features:** service catalog with configurable offers, Stripe and manual payments, class booking with a waitlist,
1:1 appointments, rotating QR check-in with kiosks, staff time clock and shifts, real-time updates and notifications,
workout logging, digital waivers, owner analytics. Macedonian and English.

**Status:** design complete, Phase 1 (Foundation) in progress. See the
[roadmap board](https://github.com/users/vasiltasev/projects/1).

## Tech stack

| Part | Technology |
|---|---|
| Backend | ASP.NET Core (.NET 10) modular monolith, Minimal APIs, EF Core, SignalR, Hangfire |
| Database | PostgreSQL (schema per module, row-level security per gym) |
| Web | React, TypeScript, Vite, TanStack Query, Tailwind + shadcn/ui |
| Mobile | React Native with Expo, NativeWind |
| Payments | Stripe (Billing + Connect), manual cash / bank transfer |
| Infrastructure | Docker, GitHub Actions, Azure (Container Apps, PostgreSQL, Blob Storage, Key Vault), Terraform, Cloudflare Pages |

## Repository layout

```
apps/
  api/          .NET backend (modules, tests)
  web/          React web app: owner dashboard, front desk, kiosk, public gym pages
  mobile/       Expo app: members, trainers, specialists
packages/
  shared/       TypeScript API client, validation schemas, translations
infra/          Terraform (Azure)
docs/           architecture, data model, user flows, API design, decision records
design/         design system and screen designs
```

## Documentation

- [System architecture](docs/architecture.md)
- [Data model (ERD)](docs/diagrams/erd.md)
- [Key user flows](docs/user-flows.md)
- [API design](docs/api-design.md)
- [Architecture decision records](docs/adr/README.md)
- [Security notes](docs/security.md)
- [Runbook: when something breaks](docs/runbook.md)

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| Node.js | 22 (see `.nvmrc`) | |
| pnpm | 10 (pinned in `package.json`) | Enable with `corepack enable pnpm` |
| .NET SDK | 10.0.402 or a newer 10.0.4xx patch (see `global.json`) | |
| Docker Desktop | recent | PostgreSQL, local services, integration tests |

## Getting started

```bash
pnpm install
```

## Run everything locally (Docker Compose)

Start Docker Desktop, then from the repository root:

```bash
cp .env.example .env          # once; .env is gitignored, change passwords and ports there
docker compose up --build     # db → migrate (exits) → api, plus mailpit
```

| URL | What |
|---|---|
| http://localhost:8080/scalar | Interactive API docs |
| http://localhost:8080/health/ready | Readiness (includes the database) |
| http://localhost:8080/api/v1/public/gyms/iron-peak | A demo gym seeded by the migrate step |
| http://localhost:8025 | Mailpit: every email the app sends (from #18) |
| `localhost:5433` | PostgreSQL (`postgres` / `POSTGRES_PASSWORD` from `.env`) |

Everyday commands:

```bash
docker compose up -d --build          # start in the background, rebuilding after code changes
docker compose logs -f api            # follow the API's logs
docker compose down                   # stop and remove containers (data is kept)
docker compose down -v                # ...and wipe the database
docker compose --profile stripe up    # also forward Stripe test webhooks (needs STRIPE_API_KEY in .env)
```

### Card payments locally (Stripe test mode, optional)

Without Stripe keys everything works except card payments (cash and bank transfer only). To try cards:

1. Create a free Stripe account, switch to **test mode** and turn on **Connect**.
2. Put the test keys into `.env`: `STRIPE_API_KEY=sk_test_...` and `STRIPE_PUBLISHABLE_KEY=pk_test_...`.
3. `docker compose --profile stripe up -d --build`, then `docker compose logs stripe-cli` shows
   `Your webhook signing secret is whsec_...`: put it into `.env` as `STRIPE_WEBHOOK_SECRET` and run
   `docker compose up -d api` again. The CLI forwards both platform and Connect (gym) events to the API.
4. With `dotnet run` instead of Compose, set the same values as user secrets:
   `dotnet user-secrets --project apps/api/src/LiftArena.Host set Stripe:SecretKey sk_test_...`
   (and `Stripe:PublishableKey`, `Stripe:WebhookSecrets:0`).
5. For gyms paying LiftArena (Settings → Subscription): in the Stripe dashboard (test mode) open **Settings → Billing →
   Customer portal** and save it once (Stripe needs a saved portal configuration before "Manage billing" opens). Test
   card: `4242 4242 4242 4242`, any future date and CVC.

6. The demo gym Iron Peak takes cards when `Demo:StripeAccounts:IronPeak` names an onboarded test account of your
   platform (`acct_...`, set in `appsettings.Development.json`); `--mode demo` keeps it after every reset.

**If card purchases stay "activating":** the API refuses webhooks whose signature doesn't match
(`docker compose logs api` shows "Rejected a Stripe webhook with a missing or invalid signature", the CLI log shows
`[400]`). The CLI's signing secret changes when its container is recreated: copy the current one from
`docker compose logs stripe-cli` into `STRIPE_WEBHOOK_SECRET` and run `docker compose up -d api`. Missed events can be
sent again with `docker compose --profile stripe run --rm stripe-cli events resend evt_... --account acct_...`.

Keys never go into the repository: `.env` and user secrets stay on your computer.

### Traces, metrics and logs locally (optional)

The API sends OpenTelemetry data when it has somewhere to send it. Locally that's the
Aspire dashboard (`mcr.microsoft.com/dotnet/aspire-dashboard`, Microsoft's standalone OpenTelemetry viewer), which
shows one request travelling through the API, the database, the outbox and the worker:

1. Put `OTEL_EXPORTER_OTLP_ENDPOINT=http://aspire-dashboard:18889` into `.env`.
2. `docker compose --profile telemetry up -d`, then open http://localhost:18888 (Traces, Structured logs, Metrics:
   look for the `LiftArena` meter).
3. With `dotnet run` instead, set `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` for the API.

Deployed, `APPLICATIONINSIGHTS_CONNECTION_STRING` sends the same data to Application Insights. What to watch and what
to do when something breaks: [docs/runbook.md](docs/runbook.md).

Working on the backend with `dotnet run` (faster edit-run loop) against the same database:

```bash
docker compose up -d db migrate
dotnet run --project apps/api/src/LiftArena.Host     # http://localhost:5080
```

The migrate step runs as the database owner and gives the app role `liftarena_app` its password from `.env`; the API
always connects as that restricted role, so row-level security applies locally too. More in
[`apps/api/README.md`](apps/api/README.md).

Web app (with the API running as above; `/api` is proxied to port 5080):

```bash
pnpm --filter @liftarena/web dev                     # http://localhost:5173
```

More in [`apps/web/README.md`](apps/web/README.md).

Mobile app in Expo Go on your phone (same Wi-Fi; start the API with `--launch-profile lan` so the phone can reach it):

```bash
pnpm --filter @liftarena/mobile start                # scan the QR code with Expo Go
```

More in [`apps/mobile/README.md`](apps/mobile/README.md).
