# 0004. Transactional outbox and Stripe inbox

Status: Accepted · Date: 2026-12-05

## Context

Many actions have side effects in other modules or external systems: a booking sends a confirmation, a failed
payment sends an email and SMS, a check-in updates analytics. Two failure cases must never happen:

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

## Alternatives

- **Send side effects directly inside the request.** Simple, but slow requests and both failure cases above.
- **A message broker** (RabbitMQ, Azure Service Bus). Proper messaging, but extra infrastructure and cost, and still needs an outbox to be reliable. Not needed while everything is one application and one database.
- **Process Stripe webhooks synchronously.** A slow or failing handler makes Stripe retry and can double-apply events.

## Consequences

- Side effects are guaranteed to happen exactly when the change is committed, at least once.
- Requests stay fast: emails, SMS and push happen in the background.
- Side effects are eventually consistent: a confirmation may arrive a few seconds after the booking.
- Consumers must be idempotent, and the outbox table needs regular cleanup.
- If a broker is added later, the outbox dispatcher simply publishes to it instead of calling subscribers in-process.
