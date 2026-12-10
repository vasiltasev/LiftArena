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

## Implementation notes (#34, 2026-12-10)

- **Connected accounts by controller properties, not the deprecated account `type`:** full Stripe dashboard for the gym,
  fees paid by the gym's account, Stripe carries payment losses and collects the identity requirements (hosted
  onboarding). This is Stripe's "Standard-like" configuration: the gym is the merchant, members are charged directly
  on its account, and LiftArena adds no application fee.
- **Stripe behind `IStripeGateway`:** handlers never touch the SDK, and integration tests replace it with a fake; no
  test calls Stripe. Webhooks are tested with payloads signed exactly as Stripe signs them.
- **Webhooks → inbox:** one endpoint verifies the signature (platform and Connect endpoints have different secrets; any
  configured secret is accepted) and stores the event; handlers run later from the inbox and are safe to repeat.
- **Finding the gym from an event:** every Stripe object LiftArena creates carries `metadata.gym_id`. A handler selects
  that gym before reading anything, so row-level security applies exactly as in a request, without a cross-gym
  lookup table.
