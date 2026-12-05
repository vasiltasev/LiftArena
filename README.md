# LiftArena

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

How to run the backend, web and mobile apps is added as each part is built.
