# LiftArena: Key User Flows

The main journeys through LiftArena: what each person does, and what happens behind the scenes. Together they touch
every module. Tables are described in [`diagrams/erd.md`](diagrams/erd.md), the system in
[`architecture.md`](architecture.md).

| # | Flow | Who | Where |
|---|---|---|---|
| 1 | [A gym joins LiftArena](#1-a-gym-joins-liftarena) | Owner | Web |
| 2 | [Staff join and start working](#2-staff-join-and-start-working) | Trainer | Email → mobile |
| 3 | [A member joins a gym and buys an offer](#3-a-member-joins-a-gym-and-buys-an-offer) | Member, front desk | Mobile, web |
| 4 | [Check-in at the entrance](#4-check-in-at-the-entrance) | Member | Kiosk |
| 5 | [Booking a class, with the waitlist](#5-booking-a-class-with-the-waitlist) | Member | Mobile |
| 6 | [Personal training request and approval](#6-personal-training-request-and-approval) | Member, trainer | Mobile |
| 7 | [A payment fails](#7-a-payment-fails) | Member | Automatic |
| 8 | [The owner checks how the gym is doing](#8-the-owner-checks-how-the-gym-is-doing) | Owner | Web |
| 9 | [Switching trainer at renewal](#9-switching-trainer-at-renewal) | Member | Mobile |
| 10 | [Logging a workout](#10-logging-a-workout) | Member, trainer | Mobile |
| 11 | [A sale at the front desk](#11-a-sale-at-the-front-desk) | Front desk | Web |

---

## 1. A gym joins LiftArena

The owner signs up on the LiftArena site, creates the gym, goes through the setup wizard, and the gym's public page
goes live. The 14-day trial needs no card.

```mermaid
sequenceDiagram
    actor Owner
    participant Web as Web app
    participant API
    participant DB as PostgreSQL
    participant Worker
    participant Stripe

    Owner->>Web: Start free trial, create account
    Web->>API: POST /auth/register
    API->>DB: User + outbox (confirmation email)
    Worker-->>Owner: Email: confirm your address
    Owner->>Web: Create your gym (name, slug, city, time zone, MKD, language)
    Web->>API: POST /gyms
    API->>DB: Gym (Trial, 14 days), GymSettings, GymSubscription (trial), GymUser + Owner role
    Owner->>Web: Wizard: branding, location + hours
    Owner->>Web: Wizard: starter template (services + offers), edit prices
    Web->>API: PUT branding, POST location, POST services and plans
    alt Connect Stripe
        Owner->>Web: Connect Stripe
        Web->>API: POST /payments/connect
        API->>Stripe: Create connected account + onboarding link
        Stripe-->>Owner: Stripe onboarding pages
        Stripe->>API: Webhook account.updated (inbox)
        API->>DB: GymPaymentAccount ChargesEnabled
    else Manual payments only
        Owner->>Web: Choose manual payments
    end
    Owner->>Web: Wizard: publish waiver, invite staff (optional)
    Web-->>Owner: Gym page live at /g/slug + checklist of anything missing
    Note over Worker,Owner: Day 10 and day 13: trial reminder emails
    Owner->>Web: Choose a platform plan
    Web->>Stripe: Stripe Checkout (platform subscription)
    Stripe->>API: Webhook invoice.paid (inbox)
    API->>DB: GymSubscription Active, Gym.Status Active
```

**Rules applied**
- Starter template ("Typical gym") pre-fills services and offers; everything is editable.
- The gym page and member signup go live once payments are set up (Stripe connected, or manual only) and a waiver is published.
- No platform subscription after 14 days → `Gym.Status = Suspended` (read-only, data kept).
- Stripe events always arrive through the webhook inbox; the frontend never marks anything as paid.

---

## 2. Staff join and start working

The owner invites a trainer by email. The trainer accepts, sets up a profile and availability, and clocks in the
next morning.

```mermaid
sequenceDiagram
    actor Owner
    actor Marko as Marko (trainer)
    participant App as Web / mobile app
    participant API
    participant DB as PostgreSQL
    participant Worker

    Owner->>App: Invite marko@... as Trainer at Centar
    App->>API: POST /staff/invitations
    API->>DB: StaffInvitation (hashed one-time token) + outbox
    Worker-->>Marko: Email: you're invited to join the gym
    Marko->>App: Open link, create account or log in
    App->>API: POST /staff/invitations/accept
    API->>DB: GymUser + GymUserRole(Trainer) + StaffLocation(Centar)
    Marko->>App: Staff profile (photo, bio), weekly availability, services (Personal training), semi-personal client limit
    App->>API: PUT /staff/me/profile, availability, services
    Note over Marko,App: Next morning
    Marko->>App: Clock in (QR with purpose TimeClock)
    App-->>Marko: Rotating QR code
    Marko->>API: Scan at kiosk
    API->>DB: Verify code, staff at this location? Open TimeClockEntry
    API-->>Marko: Clocked in at 07:58
```

**Rules applied**
- A person who is already a member at another gym logs in with the same account; only a new `GymUser` is created.
- Invitation tokens are stored hashed and expire.
- Staff can only clock in at their assigned locations.

---

## 3. A member joins a gym and buys an offer

A person finds the gym, registers, signs the waiver and buys an offer in the app, or creates the account and pays
cash at the front desk.

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    actor Desk as Front desk
    actor Marko as Marko (trainer)
    participant App as Mobile app
    participant API
    participant DB as PostgreSQL
    participant Stripe
    participant Worker

    Ana->>App: Scan QR poster at reception (deep link) or search by name / city
    Ana->>App: Register (name, email, phone, birth date, gender, emergency contact, language)
    App->>API: POST /auth/register, POST /gyms/{gymId}/join
    API->>DB: User + GymUser(Member)
    Ana->>App: Sign waiver (drawn signature, guardian if under 18)
    App->>API: POST /waivers/sign
    API->>DB: SignedWaiver (content hash) + outbox
    Worker-->>Ana: Email: signed waiver PDF
    alt Buy in the app (card)
        Ana->>App: Pick "Monthly with trainer", choose trainer Marko
        App->>API: POST /plans/{planId}/purchase (idempotency key)
        API->>DB: CanUse checks, trainer below client limit
        API->>Stripe: Create subscription on the gym's connected account
        API->>DB: MemberPlan (Pending)
        API-->>App: Payment Sheet client secret
        Ana->>Stripe: Pay in the Payment Sheet
        Stripe->>API: Webhook invoice.paid (inbox)
        Worker->>DB: MemberPlan Active, Payment, TrainerAssignment(SemiPersonal) + outbox
        Worker-->>Ana: Receipt email + welcome push
        Worker-->>Marko: Push: new member Ana
    else Pay cash at the front desk
        Desk->>API: Find Ana, sell offer, method Cash
        API->>DB: Payment(Cash, RecordedBy desk), MemberPlan Active, TrainerAssignment + audit log
    end
    App->>API: GET /checkin/credential
    API-->>App: Check-in secret (stored in SecureStore)
    App-->>Ana: You're all set, QR tab active
```

**Rules applied**
- An account with a signed waiver and **no offer** is allowed. At the front desk the person shows as "No active membership" and can buy there.
- Gyms are found by QR poster (deep link) or by search. There is no free trial offer.
- Only trainers with room under their semi-personal limit are offered.
- Card payments become `Active` only from the Stripe webhook. Cash payments are active immediately and written to the audit log.

---

## 4. Check-in at the entrance

The member scans the rotating QR code at a kiosk. The answer takes under a second.

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    participant App as Mobile app
    participant Kiosk
    participant API
    participant Billing as Billing (CanUse)
    participant DB as PostgreSQL
    participant Hub as SignalR

    Ana->>App: Open QR tab
    App-->>Ana: Code changes every 30 s (works offline)
    Ana->>Kiosk: Show code
    Kiosk->>API: POST /checkin/scan (device token)
    API->>API: Verify signature + time window, not used before
    API->>DB: GymUser active? Waiver signed?
    API->>Billing: CanUse(Ana, Gym access, Centar, now)
    Billing-->>API: Allowed, MemberPlan X
    API->>DB: CheckIn (Allowed), LastUsedWindow
    API->>DB: Class starting soon here? ClassBooking Attended
    API->>Hub: CheckInRecorded (front desk), OccupancyChanged 41 to 42
    API-->>Kiosk: Green: photo + "Welcome, Ana"
    Note over Hub: Marko's "My members" shows Ana as in the gym
```

**Denied:** a red screen with a plain-language reason (`WaiverNotSigned`, `PaymentOverdue`, `MembershipFrozen`,
`NotValidAtThisLocation`, ...). Denied attempts are saved too.

**Rules applied**
- Codes are TOTP-style, so screenshots expire; replay of a used window is refused; the photo stops phone sharing.
- `CanUse` is the only way check-in learns about memberships.
- No check-out: Ana counts as "in the gym" for `AutoCheckoutMinutes` (default 120).

---

## 5. Booking a class, with the waitlist

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    actor Ivo as Ivo (member)
    participant App as Mobile app
    participant API
    participant Billing as Billing (CanUse)
    participant DB as PostgreSQL
    participant Hub as SignalR
    participant Worker

    Ana->>App: Open schedule: Spin Tue 18:00, 3 of 20 left (live)
    Ana->>App: Book
    App->>API: POST /classes/{sessionId}/book (idempotency key)
    API->>DB: Booking window open? No booking block?
    API->>Billing: CanUse(Ana, Group classes, Centar, Tue 18:00)
    Billing-->>API: Allowed, MemberPlan X
    Note over API,DB: One transaction
    API->>DB: UPDATE booked_count + 1 WHERE booked_count < capacity
    API->>DB: ClassBooking, EntitlementUsage -1 (if limited), outbox
    API->>Hub: SpotsChanged (2 left)
    Worker-->>Ana: Push: booking confirmed
    Note over Ana,Worker: Later: class is full, Ivo joins the waitlist (position 1)
    Ana->>App: Cancel (before the cutoff)
    App->>API: POST /bookings/{id}/cancel
    API->>DB: Booking Cancelled, EntitlementUsage +1, free spot
    alt More than 2 hours before the class
        API->>DB: Auto-book Ivo (CanUse, usage -1), WaitlistEntry Promoted
        Worker-->>Ivo: Push + email: you got the spot
    else Within 2 hours
        Worker-->>Ivo: Push: spot available, first to claim it
    end
```

**After the class:** attendance comes from the check-in or the trainer's list. Remaining `Booked` → `NoShow` (worker).
3 no-shows in 30 days → 7-day `BookingRestriction` (gym-configurable).

**Rules applied**
- The atomic `UPDATE ... WHERE booked_count < capacity` makes overbooking impossible; zero rows changed means full.
- Partial unique index: one active booking per person per class.
- Late cancellation (after the cutoff) keeps the usage and may count as a no-show.
- SignalR only hints; the app refetches the class from the API.
- **Minimum group size:** members see "Needs 2 more people to run". `MinGroupDecisionHours` before the start (e.g. 3 h) the worker checks the bookings: too few and no "Run anyway" from the trainer / manager → the session is cancelled, everyone booked gets the urgent "class cancelled" notification, usage is refunded, the waitlist is cleared. The trainer is told either way.

---

## 6. Personal training request and approval

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    actor Marko as Marko (trainer)
    participant App as Mobile app
    participant API
    participant Billing as Billing (CanUse)
    participant DB as PostgreSQL
    participant Worker

    Ana->>App: Personal training, pick Marko
    App->>API: GET /providers/{marko}/slots?service=pt
    API->>DB: Availability - time off - appointments - classes taught
    API-->>App: Free slots in local time
    Ana->>App: Request Thu 07:00, 60 min
    App->>API: POST /appointments (idempotency key)
    API->>Billing: CanUse(Ana, Personal training, Centar, Thu 07:00)
    API->>DB: Appointment Requested, usage reserved (exclusion constraint guards the slot)
    Worker-->>Marko: Push: Ana requested Thu 07:00
    alt Marko approves
        Marko->>App: Approve
        App->>API: POST /appointments/{id}/approve
        API->>DB: Confirmed + outbox
        Worker-->>Ana: Push + email: confirmed (also in the .ics calendar)
    else Declines, or no answer before the timeout
        API->>DB: Declined / Expired, usage refunded
        Worker-->>Ana: Push + email: not confirmed
    end
    Note over Ana,Marko: During the session either of them logs the workout (flow 10)
```

**Rules applied**
- Free slots are calculated, never stored.
- The Postgres exclusion constraint makes double-booking a provider impossible, even with simultaneous requests.
- Approval is a per-service setting: PT requires it; e.g. massage can be booked instantly.
- Personal training can be sold as session packages or unlimited monthly, as each gym chooses.

---

## 7. A payment fails

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    participant Stripe
    participant API
    participant DB as PostgreSQL
    participant Worker
    participant Kiosk

    Stripe->>API: Webhook invoice.payment_failed (inbox)
    Worker->>DB: MemberPlan PastDue + outbox
    Worker-->>Ana: Push + email (+ SMS on plans with SMS): update your card
    Ana->>Kiosk: Scan during the grace period (e.g. 3 days)
    Kiosk-->>Ana: Green, with a warning for the front desk
    Ana->>Kiosk: Scan after the grace period
    Kiosk-->>Ana: Red: payment overdue, please visit the front desk
    alt Ana updates her card
        Ana->>Stripe: New card in the app
        Stripe->>API: Retry succeeds, webhook invoice.paid
        Worker->>DB: MemberPlan Active, Payment + receipt
        Ana->>Kiosk: Scan
        Kiosk-->>Ana: Green
    else All Stripe retries fail
        Stripe->>API: Webhook customer.subscription.deleted
        Worker->>DB: MemberPlan Cancelled
        Note over Worker: Shown in the front desk's "payment problems" list
    end
```

**Rules applied**
- `PaymentGracePeriodDays` is a gym setting; `CanUse` applies it.
- Payment status changes only through webhooks, processed once each (inbox, duplicate event IDs ignored).
- "Payment failed" can't be turned off by the member.

---

## 8. The owner checks how the gym is doing

```mermaid
sequenceDiagram
    actor Owner
    participant Web as Web app
    participant API
    participant DB as PostgreSQL
    participant Worker

    Note over Worker,DB: Every hour: aggregate into DailyGymStats + HourlyAttendance
    Owner->>Web: Open dashboard
    Web->>API: GET /analytics/overview, /heatmap, /classes, /trainers
    API->>DB: Read summary tables only
    API-->>Web: KPIs (active members, MRR, churn, new members, check-ins today) + charts
    Owner->>Web: Announcement to "memberships expired in the last 60 days"
    Web->>API: POST /announcements/preview (filters)
    API-->>Web: This will reach 37 people
    Owner->>Web: Write message (mk / en), send now
    Web->>API: POST /announcements
    API->>DB: Announcement + AnnouncementRecipient rows + outbox
    Worker->>Worker: Deliver to the 37 members via in-app + push (+ email if chosen)
```

**Rules applied**
- Dashboards read the read model, never live tables.
- Starter plan: KPI cards and the last 30 days; Pro / Business: all charts, history, CSV export.
- Announcement filters become a parameterized query; members' turned-off preferences are respected.

---

## 9. Switching trainer at renewal

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    actor Elena as Elena (new trainer)
    actor Marko as Marko (current trainer)
    participant App as Mobile app
    participant API
    participant DB as PostgreSQL
    participant Worker
    participant Stripe

    Ana->>App: My membership, Change trainer
    App-->>Ana: New trainer starts at renewal (5 Jan), until then you stay with Marko
    App->>API: GET /trainers?availableOn=2027-01-05
    API->>DB: Trainers with room on that date (incl. other future switches)
    Ana->>App: Pick Elena
    App->>API: POST /member-plans/{id}/trainer-change
    API->>DB: Marko's assignment EndsAt 5 Jan, Elena's future assignment StartsAt 5 Jan + outbox
    Worker-->>Elena: Push: Ana joins you from 5 January
    Worker-->>Marko: Push: Ana moves to another trainer from 5 January
    opt Ana changes her mind before 5 Jan
        Ana->>App: Cancel change
        API->>DB: Delete future assignment, restore Marko's
    end
    alt Membership renews on 5 Jan
        Stripe->>API: Webhook invoice.paid
        Worker->>DB: Elena's assignment active, Marko's ended
    else Not renewed (cancelled / payment failed)
        Worker->>DB: Future assignment cancelled
    end
```

**Rules applied**
- A semi-personal trainer changes only at renewal; the change can be cancelled until then.
- Elena's client limit is checked **for the renewal date**, so two people can't take her last spot at once.
- Exception: a manager can reassign immediately (e.g. a trainer leaves the gym). Recorded in the audit log, member notified.
- The new trainer sees the member's full workout history; the old trainer loses access from the switch date.

---

## 10. Logging a workout

Members and their trainers log what was done: exercise, sets, reps, weight, notes. There is **no preset exercise
library**: exercises are created by name ("Dips machine (triceps)") and saved to **the member's own list**, so next
time they're picked from it and new logs build up their history.

```mermaid
sequenceDiagram
    actor Ana as Ana (member)
    actor Marko as Marko (trainer)
    participant App as Mobile app
    participant API
    participant DB as PostgreSQL

    Ana->>App: Start workout
    App->>API: POST /workouts (or reuse Ana's open workout)
    API->>DB: Workout (TrainingMode SemiPersonal, trainer Marko)
    Ana->>App: Add exercise, type "dip..."
    App->>API: GET /users/me/exercises?search=dip
    API-->>App: Dips machine (triceps)
    Ana->>App: Pick it, log 3 sets
    App->>API: POST /workouts/{id}/sets
    API->>DB: WorkoutExercise + WorkoutSet (LoggedBy Ana)
    API-->>App: Last time: 3 x 10 x 40 kg
    Marko->>App: My members (people in the gym on top), tap Ana
    App->>API: GET /members/{ana}/workouts/open
    API-->>App: Ana's open workout
    Marko->>App: Add exercise "Lat pulldown (back)" (new)
    App->>API: POST /members/{ana}/exercises, POST sets
    API->>DB: Exercise saved to Ana's list, WorkoutSet (LoggedBy Marko)
    Ana->>App: Finish workout
    API->>DB: Workout finished
    API-->>App: New personal record: Dips machine 45 kg
```

**Who can log**

| Mode | Logged by |
|---|---|
| Solo | The member |
| Semi-personal | The member **and** their assigned trainer, in the same workout |
| Personal 1:1 | The member and their trainer, in the same workout |

**Rules applied**
- One open workout per member at a time: whoever starts first, both add to the same workout. Each set records who entered it (`WorkoutSet.LoggedByUserId`).
- Exercises belong to the member (`Exercise.UserId`). Typing suggests existing ones; the same name can't be created twice (case-insensitive). An exercise a trainer creates goes into the member's list. Rename keeps history; archive hides it without deleting logs.
- The member can edit or delete anything in their own workouts. A trainer can edit only entries they logged, only for members currently assigned to them.
- Open workouts are finished automatically at the end of the day (gym time zone). Logging without checking in is allowed.
- Progress: heaviest weight and estimated one-rep max per exercise over time, body weight trend, workout calendar. Records are calculated, not stored.
- Workouts and exercises belong to the person, so they follow the member to another gym. Offline logging is a later improvement.

---

## 11. A sale at the front desk

A simple point of sale with **no fiscal integration**: receipts are marked "Не е фискална сметка / Not a fiscal
receipt". The front desk opens a cash drawer at the start of the shift, sells products, and closes the drawer by
counting the cash.

```mermaid
sequenceDiagram
    actor Desk as Front desk
    actor Ana as Ana (member)
    participant Web as Web app
    participant API
    participant DB as PostgreSQL
    participant Stripe
    participant Worker

    Desk->>Web: Open cash drawer, starting cash 2.000 ден.
    Web->>API: POST /cash-drawers/open
    API->>DB: CashDrawerSession (one open per location)
    Ana->>Desk: One water and a protein bar
    Desk->>Web: Tap products, total 180 ден.
    alt Cash or the gym's own card terminal
        Desk->>Web: Method Cash (or Card)
    else Card on file
        Desk->>Web: Method CardOnFile (Ana's saved card)
        Web->>API: (in the sale request)
        API->>Stripe: Off-session charge on the gym's connected account
    end
    Web->>API: POST /sales (idempotency key)
    Note over API,DB: One transaction
    API->>DB: Sale + SaleLines, StockMovement -1 per product, Payment (Kind Sale)
    API-->>Web: Non-fiscal receipt
    opt Stock fell to the low-stock threshold
        API->>DB: Outbox: LowStock
        Worker-->>Desk: Notify managers: only 3 protein bars left
    end
    Note over Desk,Web: End of shift
    Desk->>Web: Close drawer, counted 4.300 ден.
    Web->>API: POST /cash-drawers/{id}/close
    API->>DB: ExpectedCash 4.350, Difference -50
    API-->>Web: Shift report with the difference
```

**Rules applied**
- Stock is a ledger per location (`StockMovement`); a sale, its stock movements and its payment are saved in one transaction.
- Walk-ins without an account can buy; the sale simply has no member.
- Refunds are Owner / Manager only, return the stock automatically, and are written to the audit log.
- Managers and owners see a cash drawer report with every shift's difference.
- Product revenue appears in the owner dashboard. Members see product purchases among their receipts.
- No product shop in the member app for now; sales happen at the desk.
