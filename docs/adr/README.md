# Architecture Decision Records

Short records of the biggest decisions in LiftArena: what was chosen, why, and what else was considered.

| # | Decision | Status |
|---|---|---|
| [0001](0001-modular-monolith.md) | Modular monolith instead of microservices | Accepted |
| [0002](0002-shared-database-with-row-level-security.md) | Shared database with `GymId` and row-level security | Accepted |
| [0003](0003-service-catalog-and-entitlements.md) | Configurable service catalog with entitlements | Accepted |
| [0004](0004-transactional-outbox-and-stripe-inbox.md) | Transactional outbox and Stripe inbox | Accepted |
| [0005](0005-payment-provider-abstraction.md) | Payment provider abstraction (Stripe + manual) | Accepted |
| [0006](0006-rotating-qr-codes.md) | Rotating, signed QR codes for check-in | Accepted |
| [0007](0007-token-storage-web-vs-mobile.md) | Login token storage on web vs mobile | Accepted |

## Writing a new ADR

1. Copy the format below into `NNNN-short-title.md` with the next number.
2. Keep it to about one page.
3. Never rewrite an accepted ADR. If a decision changes, write a new ADR and mark the old one `Superseded by NNNN`.

```markdown
# NNNN. Title

Status: Proposed | Accepted | Superseded by NNNN · Date: YYYY-MM-DD

## Context
What problem or force made a decision necessary.

## Decision
What was chosen.

## Alternatives
What else was considered, and why it wasn't chosen.

## Consequences
What becomes easier, what becomes harder, what to watch out for.
```
