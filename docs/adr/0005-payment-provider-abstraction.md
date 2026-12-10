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

## Implementation notes (#36, 2026-12-10)

- **Freeze = move the next charge.** A freeze of N days moves the plan's paid period N days later at the moment it is
  requested; the plan is Frozen only between its start and end (computed from `FrozenFrom` / `FrozenUntil`, no
  background job). On Stripe the next charge moves with `trial_end` = the new period end and `proration_behavior =
  none` (nothing charged or credited now). `pause_collection` was not used: it keeps the old billing dates and skips
  or voids invoices instead of moving them. Stripe answers the trial with a zero invoice, which the `invoice.paid`
  handler ignores.
- **Freeze limit per membership year:** the days of freezes starting in the same membership year (counted in the gym's
  local dates from the plan's first day) must stay within the offer's `MaxFreezeDaysPerYear`. One freeze at a time.
- **Cancel at period end:** `cancel_at_period_end` on Stripe, a flag for desk plans (the desk doesn't renew; renewing
  clears it). Refused while the period it would end with is before `CommitmentEndsAt`, unless an Owner or Manager
  overrode the commitment (who, when and why are kept on the plan until the audit log exists).
- **Stripe first, our row second** for cancel and freeze: the values sent are absolute ("cancel at period end", "next
  charge on date X"), so repeating a request after a failed save sets the same thing again.
- **Failed payments:** `invoice.payment_failed` → PastDue (the grace period counts from the first failure);
  `invoice.paid` → Active again; `customer.subscription.deleted` → Cancelled (end of period after a cancellation, or
  all retries failed).
- **New card:** a SetupIntent confirmed by the Payment Sheet in setup mode; `setup_intent.succeeded` makes the card the
  default of the customer and of each card subscription (subscriptions keep their own default card), and pays an
  overdue invoice with it straight away.
- **Refunds:** the payment row is locked (`FOR UPDATE`) so parallel refunds can't exceed what was paid; the Stripe
  idempotency key is built from the payment and the amount refunded before, so a retry after a failed save returns the
  same Stripe refund. Refunds made in Stripe's dashboard are not synced back yet.

## Implementation notes (#38, 2026-12-10): gyms paying LiftArena

- **LiftArena's own Stripe account**, behind its own port (`IPlatformStripeGateway`), separate from the gateway whose
  calls all run on a gym's connected account. Plans are seeded rows (limits read by code); each plan's Stripe product
  and prices are created the first time an owner chooses it.
- **Stripe Checkout + billing portal** instead of our own card form and plan-change screens: Stripe hosts payment,
  plan changes, invoices and cancellation. The portal's settings (allowed plan switches) live in the Stripe dashboard.
- **One sync path:** every platform event (Checkout completed, subscription created / updated / deleted, invoice paid /
  failed) reads the subscription back from Stripe and writes plan, interval, status and period. Gym.Status follows
  (Active / PastDue / Cancelled → read-only). Events in any order end in the same state.
- **Bank transfers:** a platform admin records "paid until"; the gym is read-only after it by the same computed rule as
  an ended trial (`Gym.IsOperating`), so no job has to switch it off on time.
- **Limits** (locations, active members) are checked when something is added, never by removing what exists. A paid
  plan sets them; trials and gyms without a plan get Business limits (a read-only gym can't add anything anyway).
- **Trial reminders:** a daily job raises one event per reminder (4 days and 1 day left = days 10 and 13); the email
  goes out from the outbox. Trials that ran out are marked Suspended by the same job.

