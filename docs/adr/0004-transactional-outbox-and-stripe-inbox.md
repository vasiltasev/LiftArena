# 0004. Transactional outbox and Stripe inbox

Status: Accepted · Date: 2026-12-05

## Context

Many actions have side effects in other modules or external systems: a booking sends a confirmation, a failed
payment sends an email and a push notification, a check-in updates analytics. Two failure cases must never happen:

1. The change is saved but the side effect is lost (crash right after saving).
2. The side effect happens but the change was not saved (email sent for a booking that rolled back).

Stripe calls our webhook endpoint for payment events. It may deliver the same event more than once, out of order,
or while the API is waking up from scale-to-zero.

## Decision

**Outbox (outgoing):**
- Domain events raised during a request are written to `OutboxMessage` **in the same database transaction** as the business change, by an EF Core `SaveChanges` interceptor.
- A background dispatcher (in the API while awake, and in the scheduled worker) reads pending messages with `FOR UPDATE SKIP LOCKED`, hands them to subscribers (e.g. the Notifications module), and marks them processed. Failures are retried with backoff.
- The OpenTelemetry trace ID is stored in each message, so a trace connects the original request with its side effects.

**Inbox (incoming Stripe webhooks):**
- The endpoint verifies Stripe's signature, stores the event in `StripeWebhookEvent` (primary key = Stripe's event ID) and returns 200 immediately.
- A background processor applies stored events. A duplicate event ID is ignored.

**Idempotent consumers:** deliveries use a unique key (event + user + channel), so a retried event never sends a message twice.

## Implementation (#17)

- **Tables per module.** Every module schema has `outbox_messages`, `outbox_consumers` and `inbox_messages`, added by `ModuleDbContext` and written by the module's own DbContext. A change and its events can then never end up in different transactions, and each module keeps owning its data. The dispatcher loops over the modules.
- **Stable event names.** Events carry `[EventName("tenancy.gym_created")]`; stored messages are looked up by that name, so renaming a C# class never breaks messages already waiting.
- **Handlers** implement `IDomainEventHandler<TEvent>` (any module may subscribe to events in another module's `.Contracts`). Each message runs in a fresh DI scope with the message's gym as the tenant, so row-level security applies to handlers as in a request.
- **Consumers table.** Each handler's success is recorded per message; when one of several handlers fails, the retry runs only the failed one.
- **Retries:** backoff 30 s × 2ⁿ, capped at 1 hour; after 10 attempts the message is parked (`failed_at`) and logged as an error.
- **Short transactions with a lease (#78):** claiming is its own short transaction: due rows are locked with `FOR UPDATE SKIP LOCKED`, the attempt is counted and `next_attempt_at` is moved 5 minutes ahead (`Messaging:LeaseDuration`). Handlers then run with no transaction or row lock open; each handler's success (`outbox_consumers`) and each message's result are saved straight away. A slow email provider never holds locks, and a shutdown loses at most the message in hand: if the process dies, the lease runs out and the message is picked up again. Attempts are counted when claiming, so even a message that crashes the process every time is parked eventually. No extra column was needed: `next_attempt_at` is the lease.
- **Failures stay contained:** a payload that can't be deserialized is a failure of that message (backoff, then parked), not an exception out of the batch; one module's error (e.g. its schema unreachable) is logged and the other modules continue.
- **Tracing:** the request's W3C `traceparent` is stored; the dispatcher's activity continues that trace.
- **Polling, not Hangfire, for the outbox.** The API polls every 2 seconds (Hangfire's recurring jobs run at most once a minute, too slow for a booking confirmation); worker mode drains the outbox and inbox, then runs due Hangfire jobs, then exits. Hangfire (Postgres storage, own `hangfire` schema installed by `--mode migrate`) runs scheduled and recurring jobs. Dashboard: `/admin/jobs`, platform admins only (in Development also local requests).
- **Generic inbox.** `inbox_messages` (`source` + `external_key` unique) replaces a Stripe-specific table, so other webhooks (delivery reports, ...) can use it too. One `IInboxHandler` per source and type; types nobody handles are marked processed.

**Email (#18).** The Notifications module's `IEmailService` may only be called from outbox handlers; it throws inside an HTTP request. Its delivery log (`notifications.email_messages`, unique dedupe key, written before the provider is called) is the idempotent-consumer key for email. **Secrets never go into the outbox:** a handler creates confirmation / reset tokens when it sends the email, so the outbox only says "send a confirmation to user X" (and its rows are kept 7 days).

## Alternatives

- **Send side effects directly inside the request.** Simple, but slow requests and both failure cases above.
- **A message broker** (RabbitMQ, Azure Service Bus). Proper messaging, but extra infrastructure and cost, and still needs an outbox to be reliable. Not needed while everything is one application and one database.
- **Process Stripe webhooks synchronously.** A slow or failing handler makes Stripe retry and can double-apply events.

## Consequences

- Side effects are guaranteed to happen exactly when the change is committed, at least once.
- Requests stay fast: emails and push happen in the background.
- Side effects are eventually consistent: a confirmation may arrive a few seconds after the booking.
- Consumers must be idempotent, and the outbox table needs regular cleanup.
- If a broker is added later, the outbox dispatcher simply publishes to it instead of calling subscribers in-process.
