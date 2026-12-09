# 0003. Configurable service catalog with entitlements

Status: Accepted · Date: 2026-12-05

## Context

Gyms sell very different things: plain monthly memberships, "training with a trainer" (one trainer supervising a
group on the floor), personal training as session packages or unlimited monthly, group classes, sauna visits,
massages, day passes, and combinations of these. Every gym's offer is different. Hard-coding plan types
("class pack", "PT package") would force code changes for every new kind of offer.

## Decision

Gyms configure their own catalog from building blocks; the code provides a fixed set of behaviors.

- **`Service`**: something the gym provides, with a **kind** that decides its behavior:
  `Access` (enter by scanning), `Class` (scheduled sessions with capacity), `SemiPersonal` (assigned trainer, come anytime during their hours), `Appointment` (1:1 with a provider, optional approval), `Facility` (space with capacity, booked slots or walk-in).
- **`Plan`** (an offer): name, price, recurring or one-time, locations, commitment and freeze rules.
- **`PlanEntitlement`**: which services an offer includes and how much: `Unlimited`, `PerPeriod` (N per day / week / month) or `Total` (N over the validity).
- **`MemberPlan`**: anything a member bought. Every use is a row in the **`EntitlementUsage` ledger** (−1 use, +1 refund), so remaining allowance is always calculated and explainable.
- **`CanUse(gymUser, service, location, time)`**: the single question every module asks Billing (check-in, class booking, appointments, facilities). It returns which `MemberPlan` covers the request.
- New gyms start from an editable **starter template**.

## Alternatives

- **Fixed plan types with special fields** (`WeeklyClassLimit`, `IncludesClasses`, `PtCredits`, ...). Quick for one gym, but every new kind of offer needs new columns and code paths.
- **A fully generic rules engine** (gyms write rules or scripts). Maximum flexibility, but hard for gym owners to use and hard to test.

## Consequences

- Gyms can create offers like "Premium: gym + 8 classes/month + 4 sauna/month + 1 massage" without any code change.
- Billing logic lives in one place (`CanUse` + the ledger) instead of being spread over every module.
- Adding a genuinely new behavior (a sixth service kind) still requires code, deliberately.
- `CanUse` must be fast and thoroughly tested, since check-in, booking and appointments all depend on it.
- The admin UI for building offers must stay simple even though the model is flexible; templates help.

## How CanUse decides (#32)

- Candidates: the person's plans that include the service and have started; a plan whose period ran out counts as
  expired at once (no background job needed).
- Usable: Active; PastDue during the gym's grace period (`GymSettings.PaymentGracePeriodDays`, counted from
  `PastDueSince`); not Frozen, Cancelled or Expired; valid at the location; allowance left.
- "N per day / week / month" uses **calendar periods in the location's time zone** (weeks Monday to Sunday), so
  "4 per month" resets on the 1st for everyone. Local midnight is looked up per date, so daylight-saving days work.
- Several usable plans: unlimited first, then per period, then in total; among equals the one ending soonest.
- Nothing usable: the reason the desk can act on first (payment overdue, frozen, wrong location, used up), otherwise
  "no active membership".
- Recording a use locks the person's plans (`SELECT … FOR UPDATE`) inside a transaction, so two scans at the same
  moment can't both spend the last visit (tested; the test fails without the lock). One use and one refund per
  reference (unique index), so retries never count twice.
- The rules are a pure function (`UsageRules`), unit-tested without a database (`LiftArena.Billing.Tests`).

