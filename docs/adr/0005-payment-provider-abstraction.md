# 0005. Payment provider abstraction (Stripe + manual)

Status: Accepted · Date: 2026-12-05

## Context

LiftArena has two billing layers: gyms pay the platform, and members pay their gym. The portfolio version needs a
payment provider that employers recognize and that shows the hard parts (subscriptions, webhooks, connected
accounts). But the target market, North Macedonia, is a problem: Stripe appears not to support normal merchant
accounts for Macedonian businesses, and many local gyms are paid in cash or by bank transfer. A local gateway
(cPay / CaSys) exists, but support for recurring card charges is unconfirmed.

## Decision

- All payment operations go through an **`IPaymentProvider`** interface (ports and adapters). Billing logic never calls Stripe directly.
- **Stripe** (test mode) is the main implementation: Stripe Billing for gym → platform subscriptions, Stripe Connect (direct charges on the gym's connected account) for member → gym payments.
- **Manual** provider: front desk records cash or bank transfer payments; recurring offers are renewed by hand, with reminders before they expire.
- **cPay** can be added later as another implementation if LiftArena is sold in Macedonia.
- Each `MemberPlan` and `GymSubscription` records which provider it uses.
- Prices are in MKD, stored as `bigint` minor units. No percentage fee on member payments; the platform earns flat monthly plans.

## Alternatives

- **Stripe only.** Simplest, but unusable for real Macedonian gyms.
- **Manual only.** Realistic locally, but shows none of the payment integration skills employers look for.
- **A local gateway only.** Unclear recurring support, unfamiliar to employers, and not testable without a merchant contract.

## Consequences

- The demo shows full Stripe integration: subscriptions, Connect onboarding, webhooks, refunds.
- Real-world cash and bank transfer flows are supported from day one.
- A new provider is a new class behind the interface, not a rewrite of billing logic.
- The interface must be designed around what all providers can do; Stripe-only features (e.g. automatic retries) need fallbacks for manual payments (e.g. expiry reminders).
