# Runbook: when something breaks

Where to look first, and what usually fixes it. Sections marked **(Azure)** are filled in once the app is deployed
(#12, #13); everything else works the same locally.

## Where the signals are

| Signal | Locally | Deployed |
|---|---|---|
| Logs | Console (`dotnet run`) or `docker compose logs api`; Aspire dashboard → Structured logs | Application Insights → Logs (`traces`) **(Azure)** |
| Traces (API → DB → outbox → worker → Stripe / Brevo / Expo) | Aspire dashboard (http://localhost:18888, `--profile telemetry`, see the README) | Application Insights → Transaction search **(Azure)** |
| Metrics | Aspire dashboard → Metrics | Application Insights → Metrics **(Azure)** |
| Health | `GET /health/live` (process up), `GET /health/ready` (database reachable) | Same; Container Apps probes use them |
| Background jobs | `/admin/jobs` (Hangfire dashboard; local requests allowed in Development) | `POST /api/v1/admin/jobs-link` as platform admin → open the link (2 min, then a 1 h cookie) |
| Failed messages | `GET /api/v1/admin/messaging/failed` | Same |

Every log line carries the trace ID; ProblemDetails responses return it as `traceId`, so a user's error screen leads
straight to the request.

## LiftArena's own metrics (meter `LiftArena`)

| Metric | Tags | Alert on |
|---|---|---|
| `liftarena.messages.parked` | `kind` (outbox / inbox), `what` (event type or inbox source) | any increase |
| `liftarena.webhooks.rejected` | `provider` (stripe) | more than a few in 15 min |
| `liftarena.jobs.runs` | `job` (recurring job ID), `outcome` (succeeded / failed) | any `failed`; no `succeeded` run of a job for 2× its interval |
| `liftarena.jobs.duration` | `job`, `outcome` | — (for spotting slow jobs) |

Plus the standard ASP.NET Core metrics (5xx rate) and the ready check. Alert rules themselves live in Terraform **(Azure)**.

## Common problems

### `/health/ready` returns 503
The API can't reach Postgres. Locally: is `docker compose ps db` healthy? Deployed: database server state, firewall
rule, connection string secret **(Azure)**. The API stays live (no restart loop) and recovers on its own when the
database is back; recurring jobs re-register every 30 s until then.

### Card purchases stay "activating"
Stripe webhooks aren't arriving or are refused. Look for "Rejected a Stripe webhook with a missing or invalid signature"
(and `liftarena.webhooks.rejected`). Locally the Stripe CLI's signing secret changes when its container is recreated:
copy it from `docker compose logs stripe-cli` into `STRIPE_WEBHOOK_SECRET` and run `docker compose up -d api`.
Deployed: the endpoint's signing secret in Key Vault must match the Stripe dashboard **(Azure)**. Resend missed events
with `stripe events resend evt_... --account acct_...`; the inbox ignores duplicates.

### Messages parked (`liftarena.messages.parked`)
An outbox or inbox message failed 10 times and was set aside (kept 90 days). `GET /api/v1/admin/messaging/failed`
shows the count per module; `last_error` on the row says why. Fix the cause, then
`POST /api/v1/admin/messaging/retry-failed` puts them back in the queue. Handlers are idempotent (consumers table,
dedupe keys), so retrying is safe.

### A job isn't running (no `liftarena.jobs.runs` for it)
Open the Hangfire dashboard: Recurring jobs (registered? next run?) and Failed jobs (exception). If the API scaled to
zero, the worker Container Apps Job runs due work every 5 minutes; check its executions **(Azure)**.

### Emails don't arrive
`notifications.email_messages` has one row per email: `Pending` / `Sent` / `Failed` / `Skipped` with `last_error` and
`skip_reason` (per-address hourly limit, demo `.local` addresses on Brevo). Locally they go to Mailpit
(http://localhost:8025). Deployed: Brevo key and sender verification **(Azure)**.

### Push notifications don't arrive
`notifications.notification_deliveries` (channel Push) and `push_tickets`: dead tokens are disabled from Expo's
receipts. `Push:Enabled` is off locally (logged and skipped). Expo Go can't receive push since SDK 53: test with a build.

### A user reports an error
Ask for the error screen's trace ID (shown under the message), search for it in the logs / Transaction search.
