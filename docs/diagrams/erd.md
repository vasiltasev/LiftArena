# LiftArena: Entity Relationship Diagrams

The data model of LiftArena, a multi-tenant SaaS platform for gyms. It is split into six modules.
Each module owns its tables, and other modules use it only through its interfaces (modular monolith).

- [Overview](#overview)
- [Conventions](#conventions)
- [Module 1: Tenancy & Identity](#module-1-tenancy--identity)
- [Module 2: Catalog, Memberships & Billing](#module-2-catalog-memberships--billing)
- [Module 3: Scheduling](#module-3-scheduling)
- [Module 4: Check-in & Time Clock](#module-4-check-in--time-clock)
- [Module 5: Notifications & Real-time](#module-5-notifications--real-time)
- [Module 6: Analytics, Audit, Waivers, Workouts & Messaging](#module-6-analytics-audit-waivers-workouts--messaging)
- [Module 7: Sales (point of sale)](#module-7-sales-point-of-sale)

## Overview

```mermaid
flowchart LR
    subgraph M1["1 · Tenancy & Identity"]
        gym["Gym (tenant)"]
        loc["Location"]
        user["User (global)"]
        gu["GymUser (person at a gym)"]
    end
    subgraph M2["2 · Catalog & Billing"]
        svc["Service"]
        plan["Plan (offer)"]
        mp["MemberPlan"]
        usage["EntitlementUsage (ledger)"]
        pay["Payment"]
    end
    subgraph M3["3 · Scheduling"]
        cs["ClassSession"]
        cb["ClassBooking"]
        appt["Appointment"]
        fb["FacilityBooking"]
    end
    subgraph M4["4 · Check-in & Time Clock"]
        ci["CheckIn"]
        tc["TimeClockEntry"]
    end
    subgraph M5["5 · Notifications"]
        outbox["OutboxMessage"]
        notif["Notification"]
    end
    subgraph M6["6 · Extras"]
        audit["AuditLogEntry"]
        waiver["SignedWaiver"]
        wo["Workout"]
        msg["Conversation"]
        stats["DailyGymStats"]
    end
    subgraph M7["7 · Sales"]
        sale["Sale"]
        stock["StockMovement (ledger)"]
    end

    gym --> loc
    gym --> gu
    user --> gu
    gym --> svc
    svc --> plan
    plan --> mp
    gu --> mp
    mp --> usage
    mp --> pay
    cb -- "CanUse()" --> mp
    appt -- "CanUse()" --> mp
    fb -- "CanUse()" --> mp
    ci -- "CanUse()" --> mp
    cs --> cb
    gu --> tc
    cb -. event .-> outbox
    appt -. event .-> outbox
    pay -. event .-> outbox
    outbox --> notif
    gu --> waiver
    user --> wo
    gu --> msg
    ci -. aggregated .-> stats
    pay -. aggregated .-> stats
    gu --> sale
    sale --> stock
    sale --> pay
    sale -. aggregated .-> stats
```

`CanUse(gymUser, service, location, time)` is the single question every module asks Billing: it finds which of the
member's active `MemberPlan`s covers the service and returns it, so usage can be recorded against it.

## Conventions

| Topic | Rule |
|---|---|
| IDs | `uuid`, version 7 (time-ordered, not guessable) |
| Money | `bigint` in minor units (MKD has 2 decimals in ISO 4217). Never floating point. |
| Moments in time | `timestamptz`, stored in UTC (columns ending in `At` / `AtUtc`) |
| Recurring schedule times | `time` (local) + the location's IANA time zone, so clock changes don't shift classes |
| Enums | Stored as `text` (e.g. `'Active'`), never as numbers |
| Tenancy | Every tenant-scoped table has a `GymId`, **child tables included**, so one row-level security policy (`GymId = current_setting('app.current_gym_id')`) works on every table without joins. EF Core global query filters are the first layer. |
| Not tenant-scoped | `User`, `UserSession`, `RefreshToken`, `DataProtectionKey`, `PushDevice`, `NotificationPreference` (belong to a person), `Exercise`, `Workout`, `WorkoutExercise`, `WorkoutSet`, `BodyMeasurement` (belong to a person, access by `UserId` or trainer assignment), `PlatformPlan`, `OutboxMessage`, `OutboxConsumer`, `InboxMessage` (system, one set per module schema) |
| Audit columns | `CreatedAt`, `UpdatedAt`, `CreatedBy` on every table, filled by an EF interceptor (omitted from the diagrams for readability) |
| Deletion | Accounts are anonymized, not deleted, so payment and attendance history stays consistent |

Entities drawn without columns in a module's diagram belong to another module and are shown only for their relationships.

---

## Module 1: Tenancy & Identity

A person is global (`User`, one login). Their presence at a gym is tenant-scoped (`GymUser`). Roles attach to
`GymUser`, so one person can be a trainer at one gym and a member at another.

```mermaid
erDiagram
    Gym ||--|| GymBranding : has
    Gym ||--|| GymSettings : has
    Gym ||--o{ Location : has
    Location ||--o{ LocationHours : "opens at"
    Gym ||--o{ GymUser : has
    User ||--o{ GymUser : "belongs to"
    User ||--o{ UserSession : "logged in on"
    UserSession ||--o{ RefreshToken : "chain of"
    GymUser ||--|{ GymUserRole : has
    GymUser ||--o{ StaffLocation : "works at"
    Location ||--o{ StaffLocation : "staffed by"
    Location |o--o{ GymUser : "home of"
    Gym ||--o{ StaffInvitation : sends

    Gym {
        uuid Id PK
        text Slug UK "Latin only, used in /g/slug"
        text Name
        text Tagline "nullable"
        text Status "Trial|Active|PastDue|Suspended|Cancelled"
        timestamptz TrialEndsAt
        timestamptz PaidUntil "bank transfer to LiftArena: read-only after it (#38)"
        int LastTrialReminderDays "4 or 1: each trial reminder once"
        text DefaultTimeZone "IANA, e.g. Europe/Skopje"
        char3 Currency "MKD only for now"
        text DefaultLanguage "mk|en"
        timestamptz StaffStepSkippedAt "onboarding: no staff to invite"
    }
    GymBranding {
        uuid GymId PK, FK
        text LogoBlob "nullable: file in the public branding container"
        text PrimaryColor "#RRGGBB, stored upper-case"
        text SecondaryColor
        text AccentColor
        text FontFamily "preset, Cyrillic support required"
        text HeroBlob "nullable: wide cover photo, public container"
        xid Version "xmin: ETag + theme version, changes on every save"
    }
    GymSettings {
        uuid GymId PK, FK
        int PaymentGracePeriodDays
        int BookingOpensDaysBefore
        int BookingClosesMinutesBefore
        int CancellationCutoffHours
        int WaitlistPromotionCutoffHours
        int AppointmentApprovalTimeoutHours
        int MinGroupDecisionHours "check minimum class size this long before start"
        int NoShowLimit
        int NoShowWindowDays
        int NoShowBlockDays
        bool LateCancelCountsAsNoShow
        int AutoCheckoutMinutes
        bool ShowOccupancyToMembers
        int LateToleranceMinutes
    }
    Location {
        uuid Id PK
        uuid GymId FK
        text Name
        text Address
        text City
        text TimeZone "IANA"
        int MaxCapacity "nullable: no limit"
        bool IsActive "deactivated, never deleted"
    }
    LocationHours {
        uuid LocationId PK, FK
        text DayOfWeek PK "Monday … Sunday"
        uuid GymId FK
        time OpensTimeLocal PK "local time; several intervals per day"
        time ClosesTimeLocal "local; at or before opening = next day, 00:00-00:00 = 24 h"
    }
    User {
        uuid Id PK
        text Email UK
        bool EmailConfirmed
        text PasswordHash
        text FirstName
        text LastName
        text PhoneNumber "E.164"
        date DateOfBirth
        text Gender "Male|Female|Other|PreferNotToSay"
        text EmergencyContactName
        text EmergencyContactPhone
        text PreferredLanguage "mk|en"
        text ProfilePhotoBlob "file in the private profile-photos container"
        timestamptz DeletedAt "account deleted: data anonymized"
        bool IsPlatformAdmin
        text NormalizedEmail UK "Identity: case-insensitive lookup"
        text SecurityStamp "Identity: changes invalidate links"
    }
    UserSession {
        uuid Id PK
        uuid UserId FK
        text DeviceName
        timestamptz LastUsedAt
        timestamptz ExpiresAt "sliding, 30 days"
        timestamptz EndedAt
        text EndReason "Logout|LogoutAll|RevokedByUser|TokenReuse|PasswordReset"
    }
    RefreshToken {
        uuid Id PK
        uuid SessionId FK
        uuid UserId FK
        text TokenHash UK "SHA-256"
        timestamptz ExpiresAt
        uuid ReplacedByTokenId FK
        timestamptz ReplacedAt "grace period for lost answers"
    }
    GymUser {
        uuid Id PK
        uuid GymId FK
        uuid UserId FK
        uuid HomeLocationId FK
        text Status "Active|Suspended|Left"
        timestamptz JoinedAt
        text Notes "staff-only"
    }
    GymUserRole {
        uuid GymUserId PK, FK
        text Role PK "Owner|Manager|FrontDesk|Trainer|Specialist|Member"
        uuid GymId FK
    }
    StaffLocation {
        uuid GymUserId PK, FK
        uuid LocationId PK, FK
        uuid GymId FK
    }
    StaffInvitation {
        uuid Id PK
        uuid GymId FK
        text Email "lower-case; one open invitation per address per gym"
        text Role
        int TokenVersion "the link is a signed Data Protection token naming this version; resend / cancel bump it"
        timestamptz ExpiresAt "7 days"
        uuid InvitedByGymUserId FK
        timestamptz AcceptedAt
        uuid AcceptedByUserId
        timestamptz CancelledAt
    }
    StaffInvitationLocation {
        uuid InvitationId PK, FK
        uuid LocationId PK, FK
        uuid GymId
    }
```

**Notes**
- Unique (`GymId`, `UserId`) on `GymUser`.
- Refresh tokens are hashed and rotated; reusing an old token revokes all of that device's tokens.
- Platform Admin is a flag on `User`, not a gym role.
- Authorization is role + location: Managers, FrontDesk, Trainers and Specialists act only at their `StaffLocation`s; Owners act everywhere.

---

## Module 2: Catalog, Memberships & Billing

Gyms define **services** and package them into **offers** (`Plan`). Each service in an offer has a limit
(`PlanEntitlement`). Whatever a member buys becomes a `MemberPlan`; every use is a row in the `EntitlementUsage` ledger.

```mermaid
erDiagram
    PlatformPlan ||--o{ GymSubscription : "subscribed as"
    Gym ||--|| GymSubscription : has
    Gym ||--o| GymPaymentAccount : has
    Gym ||--o{ Service : defines
    Gym ||--o{ Plan : sells
    Plan ||--|{ PlanEntitlement : includes
    Service ||--o{ PlanEntitlement : "limited by"
    Plan ||--o{ PlanLocation : "valid at"
    Location ||--o{ PlanLocation : ""
    Plan ||--o{ MemberPlan : "bought as"
    GymUser ||--o{ MemberPlan : owns
    MemberPlan ||--o{ EntitlementUsage : "used through"
    Service ||--o{ EntitlementUsage : ""
    MemberPlan ||--o{ MembershipFreeze : "frozen by"
    MemberPlan ||--o{ Payment : "paid by"
    Payment ||--o{ PaymentRefund : "refunded by"
    GymUser ||--o{ Payment : pays
    MemberPlan |o--o| TrainerAssignment : "semi-personal trainer"
    GymUser ||--o{ TrainerAssignment : "trains (trainer)"
    Gym ||--o{ PromoCode : offers
    PromoCode ||--o{ PromoCodePlan : "applies to"
    Plan ||--o{ PromoCodePlan : ""

    PlatformPlan {
        uuid Id PK
        text Code UK "starter|pro|business (seeded by the migration)"
        text Name
        bigint MonthlyPrice
        bigint YearlyPrice "2 months free"
        text StripeProductRef "LiftArena's own account, created on first use"
        text StripeMonthlyPriceRef
        text StripeYearlyPriceRef
        int MaxLocations "null = unlimited"
        int MaxActiveMembers "null = unlimited"
        text AnalyticsLevel "Basic|Full"
        bool IsActive
    }
    GymSubscription {
        uuid GymId PK, FK
        uuid PlatformPlanId FK
        text Interval "Month|Year"
        text Provider "Stripe|Manual"
        text StripeCustomerRef "on LiftArena's own account"
        text StripeSubscriptionRef "on LiftArena's own account"
        text Status "Incomplete|Active|PastDue|Cancelled"
        timestamptz CurrentPeriodEnd
        bool CancelAtPeriodEnd
        timestamptz PaidUntil "bank transfer"
    }
    StripeCustomer {
        uuid GymUserId PK
        uuid GymId FK
        text CustomerRef "cus_..., on the gym's connected account"
    }
    GymPaymentAccount {
        uuid GymId PK, FK
        text StripeAccountRef UK "acct_..., metadata gym_id on the Stripe side"
        bool ChargesEnabled
        bool PayoutsEnabled
        bool DetailsSubmitted
        timestamptz OnboardingCompletedAt
    }
    Service {
        uuid Id PK
        uuid GymId FK
        text Name
        text Kind "Access|Class|SemiPersonal|Appointment|Facility"
        text Description
        bool RequiresApproval "Appointment: provider approves first"
        int DurationMinutes "Appointment"
        bool RequiresBooking "Facility: slots vs walk-in"
        bool IsActive
    }
    Plan {
        uuid Id PK
        uuid GymId FK
        text Name
        text Description
        bigint Price
        text BillingType "Recurring|OneTime"
        text Interval "Month|Year (recurring)"
        int ValidityDays "one-time"
        text LocationAccess "AllLocations|SelectedLocations"
        int MinimumCommitmentMonths
        int MaxFreezeDaysPerYear
        bigint JoiningFee
        text StripeProductRef
        text StripePriceRef
        text StripePriceKey "price + interval the Stripe price was made for; changed = new price"
        bool IsActive
    }
    PlanEntitlement {
        uuid PlanId PK, FK
        uuid ServiceId PK, FK
        uuid GymId FK
        text AllowanceType "Unlimited|PerPeriod|Total"
        int Quantity
        text Period "Day|Week|Month (PerPeriod)"
    }
    PlanLocation {
        uuid PlanId PK, FK
        uuid LocationId PK, FK
        uuid GymId FK
    }
    MemberPlan {
        uuid Id PK
        uuid GymId FK
        uuid GymUserId FK
        uuid PlanId FK
        text Provider "Stripe|Manual"
        text StripeSubscriptionId
        bigint Price "snapshot at purchase"
        text Status "Incomplete|Active|PastDue|Frozen|Cancelled|Expired (Incomplete = card payment not confirmed yet)"
        timestamptz StartedAt
        timestamptz CurrentPeriodStart
        timestamptz CurrentPeriodEnd "or expiry for one-time"
        timestamptz CommitmentEndsAt
        bool CancelAtPeriodEnd
        timestamptz CancelledAt
        text CancellationReason
        bigint FirstJoiningFee "charged with the first card payment, split into its own Payment"
        uuid PromoCodeId FK "card purchases with a promo code"
        timestamptz PastDueSince "grace period counts from here"
        timestamptz CommitmentOverriddenAt "Owner / Manager let the member cancel early"
        uuid CommitmentOverriddenByGymUserId FK
        text CommitmentOverrideReason
        timestamptz FrozenFrom "current or next freeze (status Frozen in between)"
        timestamptz FrozenUntil
        uuid TrainerGymUserId FK "semi-personal: chosen at purchase (#37)"
    }
    EntitlementUsage {
        uuid Id PK
        uuid GymId FK
        uuid MemberPlanId FK
        uuid ServiceId FK
        int Delta "-1 use, +1 refund"
        text Reason
        text ReferenceType "ClassBooking|Appointment|CheckIn|FacilityBooking"
        uuid ReferenceId
        timestamptz CreatedAt
    }
    MembershipFreeze {
        uuid Id PK
        uuid GymId FK
        uuid MemberPlanId FK
        date StartsOn "gym's local date"
        date EndsOn "last frozen day, included"
        text Reason
        uuid RequestedByGymUserId FK "the member or the staff member"
    }
    PaymentRefund {
        uuid Id PK
        uuid GymId FK
        uuid PaymentId FK
        bigint Amount
        text Reason
        uuid RefundedByGymUserId FK "Owner / Manager"
        text StripeRefundRef "card refunds"
        timestamptz RefundedAt
    }
    TrainerAssignment {
        uuid Id PK
        uuid GymId FK
        uuid TrainerGymUserId FK
        uuid MemberGymUserId FK
        text Type "SemiPersonal|Personal"
        uuid MemberPlanId FK "semi-personal; unique: one per plan"
        timestamptz StartsAt "when the plan is paid (desk sale or Stripe's first paid invoice)"
        timestamptz EndsAt "null while it runs; set when Stripe ends the subscription"
    }
    Payment {
        uuid Id PK
        uuid GymId FK
        uuid GymUserId FK
        uuid MemberPlanId FK
        bigint Amount
        text Currency
        uuid SaleId FK "POS sale (Module 7)"
        text Kind "Plan|JoiningFee|Sale"
        text Method "Card|Cash|BankTransfer|CardOnFile"
        text Status "Succeeded|Failed|Refunded|PartiallyRefunded"
        bigint RefundedAmount
        text StripePaymentIntentRef "unique per kind"
        text StripeInvoiceRef "unique per kind: a webhook records it once"
        uuid RecordedByGymUserId FK "manual payments"
        text Description
        timestamptz CreatedAt
    }
    PromoCode {
        uuid Id PK
        uuid GymId FK
        text Code
        int PercentOff
        bigint AmountOff
        text Duration "Once|Repeating|Forever"
        int DurationMonths
        int MaxRedemptions "counted from paid purchases (MemberPlan.PromoCodeId)"
        timestamptz ExpiresAt
        bool IsActive "switched off, never deleted"
        text StripeCouponRef "coupon on the gym's connected account, made at first use"
    }
    PromoCodePlan {
        uuid PromoCodeId PK, FK
        uuid PlanId PK, FK
        uuid GymId FK
    }
    InboxMessage {
        uuid Id PK
        text Source "stripe"
        text ExternalKey "Stripe event ID (evt_...)"
        text Type "invoice.paid, ..."
        jsonb Payload "includes the connected account"
        timestamptz ReceivedAt
        timestamptz NextAttemptAt
        int Attempts
        text LastError
        timestamptz ProcessedAt
        timestamptz FailedAt
    }
```

**Notes**
- Unique (`GymId`, `Code`) on `PromoCode`.
- `EntitlementUsage` is a ledger: remaining allowance = allowance − sum of usage in the current period. It is never a counter that gets overwritten.
- Stripe webhooks use Billing's **inbox** (`billing.inbox_messages`, the generic `InboxMessage` every module schema has, #17): the webhook endpoint only stores the event and returns 200; a background processor handles it. Unique (`Source`, `ExternalKey`), so a repeated Stripe event ID is ignored. (Replaces the earlier `StripeWebhookEvent` table.)
- `Payment` rows for card payments are written only from Stripe webhooks, never because the frontend says a payment succeeded.
- A semi-personal `TrainerAssignment` can only change at the `MemberPlan`'s renewal.

---

## Module 3: Scheduling

Classes are generated from templates (`ClassSchedule` → `ClassSession`). Appointments cover PT, massage, physio and
other 1:1 services. Facilities (sauna, courts) can be booked by time slot.

```mermaid
erDiagram
    Location ||--o{ Space : contains
    Service |o--o{ Space : "facility of"
    Service ||--o{ ClassType : "class kind of"
    ClassType ||--o{ ClassSchedule : "scheduled as"
    Space ||--o{ ClassSchedule : "held in"
    ClassSchedule |o--o{ ClassSession : generates
    ClassType ||--o{ ClassSession : ""
    Space ||--o{ ClassSession : "held in"
    ClassSession ||--o{ ClassBooking : has
    ClassSession ||--o{ WaitlistEntry : has
    GymUser ||--o{ ClassBooking : books
    MemberPlan ||--o{ ClassBooking : "pays for"
    GymUser ||--o{ BookingRestriction : "blocked by"
    GymUser ||--o| StaffProfile : has
    Service ||--o{ ServiceProvider : "offered by"
    GymUser ||--o{ ServiceProvider : offers
    GymUser ||--o{ StaffAvailability : "available at"
    Service ||--o{ Appointment : ""
    GymUser ||--o{ Appointment : "provides / attends"
    AppointmentSeries |o--o{ Appointment : generates
    Space ||--o{ FacilityBooking : ""
    GymUser ||--o{ FacilityBooking : books

    Space {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid ServiceId FK "facility service, nullable"
        text Name "Spin Studio, Sauna, Court 1"
        int Capacity
        int SlotMinutes "bookable facilities"
        int SlotCapacity "bookable facilities"
        bool IsActive "archived, never deleted"
    }
    ClassType {
        uuid Id PK
        uuid GymId FK
        uuid ServiceId FK "which Class service and allowance"
        text Name
        text Description
        text Color "#RRGGBB, decoration only"
        text ImageBlob "public branding container"
        int DefaultDurationMinutes
        int DefaultCapacity
        int DefaultMinParticipants "null = no minimum"
        bool IsActive
    }
    ClassSchedule {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid SpaceId FK
        uuid ClassTypeId FK
        uuid TrainerGymUserId FK
        int DaysOfWeekMask "bitmask, Mon = 1 ... Sun = 64"
        time StartTimeLocal
        int DurationMinutes
        int Capacity
        int MinParticipants "overrides the class type"
        date ValidFrom
        date ValidUntil
    }
    ClassSession {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid SpaceId FK
        uuid ClassTypeId FK
        uuid ScheduleId FK "null for one-off classes"
        uuid TrainerGymUserId FK
        timestamptz StartsAtUtc
        timestamptz EndsAtUtc
        int Capacity
        int BookedCount
        int MinParticipants "copied from schedule / type, editable"
        bool RunAnyway "trainer or manager override"
        timestamptz MinCheckedAt
        text Status "Scheduled|Cancelled|Completed"
        text CancellationReason
    }
    ClassBooking {
        uuid Id PK
        uuid GymId FK
        uuid ClassSessionId FK
        uuid GymUserId FK
        uuid MemberPlanId FK
        text Status "Booked|Cancelled|LateCancelled|Attended|NoShow"
        timestamptz BookedAt
        timestamptz CancelledAt
        timestamptz AttendedAt
    }
    WaitlistEntry {
        uuid Id PK
        uuid GymId FK
        uuid ClassSessionId FK
        uuid GymUserId FK
        timestamptz CreatedAt "sets the order"
        text Status "Waiting|Promoted|Left|Expired"
        timestamptz PromotedAt
    }
    BookingRestriction {
        uuid Id PK
        uuid GymId FK
        uuid GymUserId FK
        text Reason
        timestamptz StartsAt
        timestamptz EndsAt
        uuid LiftedByGymUserId FK
        timestamptz LiftedAt
    }
    StaffProfile {
        uuid GymUserId PK, FK
        uuid GymId FK
        text Bio
        text_array Specialties "up to 10"
        bool IsBookable "photo = the person's account photo"
        int MaxSemiPersonalClients "trainers; default 15. Phase 1: tenancy.staff_profiles holds only this column (Bio etc. join in Phase 2)"
    }
    ServiceProvider {
        uuid ServiceId PK, FK
        uuid GymUserId PK, FK
        uuid GymId FK
    }
    StaffAvailability {
        uuid Id PK
        uuid GymId FK
        uuid GymUserId FK
        uuid LocationId FK
        int DayOfWeek
        time StartTimeLocal
        time EndTimeLocal
        date ValidFrom
        date ValidUntil
    }
    Appointment {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid ServiceId FK
        uuid ProviderGymUserId FK
        uuid MemberGymUserId FK
        uuid MemberPlanId FK
        uuid SeriesId FK
        timestamptz StartsAtUtc
        timestamptz EndsAtUtc
        text Status "Requested|Confirmed|Declined|Expired|Cancelled|Completed|NoShow"
        text Notes
        uuid CreatedByGymUserId FK
    }
    AppointmentSeries {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid ServiceId FK
        uuid ProviderGymUserId FK
        uuid MemberGymUserId FK
        int DayOfWeek
        time StartTimeLocal
        int DurationMinutes
        date StartDate
        int Occurrences
        text Status
    }
    FacilityBooking {
        uuid Id PK
        uuid GymId FK
        uuid SpaceId FK
        uuid GymUserId FK
        uuid MemberPlanId FK
        timestamptz StartsAtUtc
        timestamptz EndsAtUtc
        text Status "Booked|Cancelled|Attended|NoShow"
    }
```

**Notes**
- **No overbooking:** a class spot is taken with one atomic statement:
  `UPDATE class_sessions SET booked_count = booked_count + 1 WHERE id = @id AND booked_count < capacity AND status = 'Scheduled'`.
  Zero rows changed means the class is full.
- Partial unique index on `ClassBooking (ClassSessionId, GymUserId) WHERE Status IN ('Booked', 'Attended')`: nobody books the same class twice.
- **No double-booked providers**, enforced by Postgres (`btree_gist` extension):
  `EXCLUDE USING gist (provider_gym_user_id WITH =, tstzrange(starts_at_utc, ends_at_utc) WITH &&) WHERE (status IN ('Requested', 'Confirmed'))`
  on `Appointment`. The same kind of constraint stops two classes from using one `Space` at the same time.
- Free appointment slots are calculated, never stored: availability − appointments − classes taught.
- Semi-personal training needs no booking table: members come during their trainer's hours (`TrainerAssignment` in Module 2, `StaffAvailability` above).
- **Minimum group size:** `MinGroupDecisionHours` before a session starts, a background job compares `BookedCount` with `MinParticipants`. Too few and not `RunAnyway` → the session is cancelled, everyone booked gets the urgent "class cancelled" notification, usage is refunded and the waitlist cleared. `MinCheckedAt` records that the check ran.

---

## Module 4: Check-in & Time Clock

Members scan a rotating QR code when they enter. Staff use the same scan to clock in and out.

```mermaid
erDiagram
    GymUser ||--|| CheckInCredential : has
    Location ||--o{ CheckInDevice : has
    Service |o--o{ CheckInDevice : "facility kiosk for"
    GymUser ||--o{ CheckIn : makes
    Location ||--o{ CheckIn : at
    Service ||--o{ CheckIn : for
    MemberPlan |o--o{ CheckIn : "allowed by"
    CheckInDevice |o--o{ CheckIn : "scanned by"
    GymUser ||--o{ TimeClockEntry : clocks

    CheckInCredential {
        uuid GymUserId PK, FK
        uuid GymId FK
        int CredentialVersion "bump to revoke a lost phone"
        bigint LastUsedWindow "replay protection"
    }
    CheckInDevice {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid ServiceId FK "Access service it checks, nullable = the gym's first; facility doors in Phase 2"
        text Name
        text TokenHash "SHA-256 of the token's secret; token = gymId.deviceId.secret"
        timestamptz PairedAt
        timestamptz LastSeenAt
        timestamptz RevokedAt
    }
    KioskPairingCode {
        text CodeHash PK "SHA-256 of the 6-digit code"
        uuid DeviceId
        uuid DeviceGymId "not tenant-scoped: read before a gym is known"
        timestamptz ExpiresAt "10 minutes"
    }
    CheckIn {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid GymUserId FK "null for a code that isn't this gym's"
        uuid ServiceId FK
        timestamptz CheckedInAt
        text Method "QrFrontDesk|QrKiosk|Manual"
        text Result "Allowed|Denied"
        text DenialReason
        uuid MemberPlanId FK
        bool IsReentry "same local day, same service: no second visit used"
        bool InGracePeriod "let in while a payment is overdue"
        uuid ScannedByGymUserId FK
        uuid DeviceId FK
    }
    TimeClockEntry {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid GymUserId FK
        timestamptz ClockInAt
        timestamptz ClockOutAt
        text Method
        timestamptz OriginalClockInAt
        timestamptz OriginalClockOutAt
        uuid EditedByGymUserId FK
        text EditReason
        timestamptz EditedAt
    }
```

**Notes**
- The QR secret is never stored: it is derived as `HMAC(master key, GymUserId + CredentialVersion)`. The code changes every 30 seconds and works offline.
- Denied scans are stored too, with a reason: `InvalidCode`, `ExpiredCode`, `AlreadyUsed`, `WaiverNotSigned`, `NoActiveMembership`, `PaymentOverdue`, `MembershipFrozen`, `NotValidAtThisLocation`, `AllowanceUsedUp`, `AccountSuspended`, `NotStaffHere`.
- There is no member check-out. Occupancy = allowed check-ins in the last `AutoCheckoutMinutes`, calculated on the fly.
- `TimeClockEntry` keeps the original times when a manager corrects an entry.
- No shift scheduling or time-off requests (removed from scope 2026-12-11): the time clock records what was worked.

---

## Module 5: Notifications & Real-time

Modules publish events into the outbox in the same transaction as their change. The Notifications module turns them
into notifications and delivers them per channel. SignalR has no tables.

```mermaid
erDiagram
    User ||--o{ Notification : receives
    Notification ||--o{ NotificationDelivery : "delivered as"
    User ||--o{ NotificationPreference : sets
    User ||--o{ PushDevice : registers
    Gym ||--o{ Announcement : sends
    Announcement ||--o{ AnnouncementRecipient : "sent to"
    GymUser ||--o{ AnnouncementRecipient : ""
    Notification |o--o| AnnouncementRecipient : ""
    Gym ||--o{ SavedAudience : saves

    OutboxMessage {
        uuid Id PK
        text Type "stable name, e.g. scheduling.booking_confirmed"
        jsonb Payload
        uuid TenantGymId "handlers run as this gym (not gym_id: no RLS here)"
        text TraceParent "W3C trace of the request"
        timestamptz OccurredAt
        timestamptz NextAttemptAt
        int Attempts
        text LastError
        timestamptz ProcessedAt
        timestamptz FailedAt "gave up after 10 attempts"
    }
    OutboxConsumer {
        uuid MessageId PK, FK
        text Consumer PK "handler type"
        timestamptz ProcessedAt
    }
    Notification {
        uuid Id PK
        uuid GymId FK "null for platform notices"
        uuid UserId FK
        text Type
        text Title
        text Body
        jsonb Data "deep link"
        timestamptz CreatedAt
        timestamptz ReadAt
    }
    EmailMessage {
        uuid Id PK
        text DedupeKey UK "event + template + recipient"
        text ToAddress
        text Template "ConfirmEmail, Receipt, ..."
        char2 Language
        uuid TenantGymId "the gym it is about (no RLS)"
        text Subject
        text Status "Pending, Sent, Failed"
        text Provider "smtp, brevo"
        text ProviderReference "provider's message ID"
        int Attempts
        text LastError
        timestamptz SentAt
    }
    NotificationDelivery {
        uuid Id PK
        uuid NotificationId FK
        text Channel "Push|Email"
        text Status "Pending|Sent|Failed|Skipped"
        text SkipReason "QuietHours|Quota|TurnedOff"
        text ProviderMessageId
        int Attempts
        text LastError
        timestamptz SentAt
    }
    NotificationPreference {
        uuid UserId PK, FK
        text Category PK
        text Channel PK
        bool Enabled
    }
    PushDevice {
        uuid Id PK
        uuid UserId FK
        text ExpoPushToken UK
        text Platform "ios|android"
        timestamptz LastSeenAt
        timestamptz DisabledAt
    }
    Announcement {
        uuid Id PK
        uuid GymId FK
        text TitleMk
        text BodyMk
        text TitleEn
        text BodyEn
        jsonb AudienceFilter
        bool SendEmail
        timestamptz ScheduledFor
        timestamptz SentAt
        int RecipientCount
        uuid CreatedByGymUserId FK
    }
    AnnouncementRecipient {
        uuid AnnouncementId PK, FK
        uuid GymUserId PK, FK
        uuid GymId FK
        uuid NotificationId FK
    }
    SavedAudience {
        uuid Id PK
        uuid GymId FK
        text Name
        jsonb AudienceFilter
    }
```

**Notes**
- `OutboxMessage` is written in the same database transaction as the business change, so an event is never lost and never sent for a change that failed. **Every module schema has its own `outbox_messages`, `outbox_consumers` and `inbox_messages`** (added by `ModuleDbContext`), so a module's change and its events always share one transaction. Shown here under Notifications because Notifications is the main subscriber.
- `OutboxConsumer` records which handlers already handled a message: a retry runs only the handlers that failed.
- Delivered outbox rows are deleted after 7 days, inbox rows after 30 days (daily Hangfire job).
- Unique key per event + user + channel on deliveries: a retried event never sends the same message twice.
- `EmailMessage` (#18, Phase 1) is the email delivery log: written as `Pending` before the provider is called, so an outbox retry finds it by `DedupeKey` and never sends an email twice. In Phase 3 email becomes one channel of `NotificationDelivery`; the log stays the email-specific record.
- Quiet hours (22:00–08:00 local) show up as held deliveries with a `SkipReason`. No SMS (removed from scope 2026-12-11).
- `AudienceFilter` is turned into a parameterized query in code, never concatenated SQL.
- Hangfire creates and manages its own tables (job storage); they are not part of this model.

---

## Module 6: Analytics, Audit, Waivers, Workouts & Messaging

```mermaid
erDiagram
    Gym ||--o{ DailyGymStats : summarized
    Location ||--o{ HourlyAttendance : summarized
    Gym ||--o{ AuditLogEntry : records
    Gym ||--o{ WaiverTemplate : publishes
    WaiverTemplate ||--o{ SignedWaiver : "signed as"
    GymUser ||--o{ SignedWaiver : signs
    User ||--o{ Exercise : "own list"
    User ||--o{ Workout : does
    Workout ||--|{ WorkoutExercise : contains
    Exercise ||--o{ WorkoutExercise : ""
    WorkoutExercise ||--|{ WorkoutSet : has
    User ||--o{ BodyMeasurement : records
    Gym ||--o{ Conversation : has
    Conversation ||--|{ ConversationParticipant : has
    GymUser ||--o{ ConversationParticipant : ""
    Conversation ||--o{ Message : contains
    GymUser ||--o{ ConversationBlock : blocks

    DailyGymStats {
        uuid GymId PK, FK
        uuid LocationId PK, FK
        date Date PK
        int ActiveMembers
        int NewMembers
        int Cancellations
        bigint Mrr
        bigint Revenue
        bigint ProductRevenue "POS sales"
        int CheckIns
        int ClassBookings
        int ClassCapacity
        int NoShows
        int Appointments
    }
    HourlyAttendance {
        uuid LocationId PK, FK
        date Date PK
        int Hour PK
        uuid GymId FK
        int CheckIns
    }
    AuditLogEntry {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK "null = gym-wide"
        uuid ActorUserId FK "null for background work"
        uuid ActorGymUserId FK
        uuid SubjectGymUserId FK "the person it concerns"
        text Action "e.g. Payment.Refunded"
        text EntityType
        uuid EntityId
        jsonb Before "changed fields"
        jsonb After
        text Reason
        text IpAddress
        timestamptz OccurredAt
        bool OwnerOnly "money and staff roles"
    }
    WaiverTemplate {
        uuid Id PK
        uuid GymId FK
        int Version
        text Title
        text Body
        bool RequiresResign
        timestamptz PublishedAt
        bool IsActive
    }
    SignedWaiver {
        uuid Id PK
        uuid GymId FK
        uuid GymUserId FK
        uuid WaiverTemplateId FK
        int Version
        text SignedName
        text SignatureBlob "SVG built by the server from drawn strokes; null = typed name (web)"
        text ContentHash "SHA-256 of the exact text signed"
        text GuardianName "under 18"
        text GuardianSignatureBlob
        timestamptz SignedAt
        text IpAddress
        text PdfBlob "private container, made in the background"
    }
    Exercise {
        uuid Id PK
        uuid UserId FK "whose list"
        text Name "e.g. Dips machine (triceps)"
        uuid CreatedByUserId FK "member or trainer"
        timestamptz CreatedAt
        timestamptz ArchivedAt
    }
    Workout {
        uuid Id PK
        uuid UserId FK "whose workout"
        uuid GymId FK "where"
        text TrainingMode "Solo|SemiPersonal|Personal"
        uuid TrainerGymUserId FK
        uuid LoggedByUserId FK
        date Date
        timestamptz FinishedAt "auto-finished at end of day"
        text Notes
    }
    WorkoutExercise {
        uuid Id PK
        uuid WorkoutId FK
        uuid ExerciseId FK
        int Order
        text Notes
    }
    WorkoutSet {
        uuid Id PK
        uuid WorkoutExerciseId FK
        int SetNumber
        int Reps
        numeric WeightKg "e.g. 62.5"
        uuid LoggedByUserId FK "member or trainer"
    }
    BodyMeasurement {
        uuid Id PK
        uuid UserId FK
        date Date
        numeric WeightKg
        numeric BodyFatPercent
        text Notes
    }
    Conversation {
        uuid Id PK
        uuid GymId FK
        text Type "MemberGym|MemberStaff"
    }
    ConversationParticipant {
        uuid ConversationId PK, FK
        uuid GymUserId PK, FK
        uuid GymId FK
        timestamptz LastReadAt
    }
    Message {
        uuid Id PK
        uuid GymId FK
        uuid ConversationId FK
        uuid SenderGymUserId FK
        text Body
        timestamptz CreatedAt
        timestamptz EditedAt
        timestamptz DeletedAt
    }
    ConversationBlock {
        uuid GymUserId PK, FK "blocker"
        uuid BlockedGymUserId PK, FK
        uuid GymId FK
        timestamptz CreatedAt
    }
```

**Notes**
- `DailyGymStats` and `HourlyAttendance` are a **read model**: filled by an hourly background job, so dashboards never scan live tables.
- `AuditLogEntry` is **append-only**, enforced by the database: the application's database user has `INSERT` and `SELECT` but no `UPDATE` / `DELETE` on it (#182). It lives in its own `audit` schema, created by the Audit module; modules with audited actions map the same table into their DbContext so an entry is saved in the same transaction as the change. Owners see every entry; Managers see entries at their locations, gym-wide entries without `OwnerOnly`, and their own actions. No audit columns (`CreatedAt` / `UpdatedAt`): rows are never updated, `OccurredAt` + the actor say it all. Platform-level actions (no gym) aren't audited yet.
- No signed waiver means check-in is denied (`WaiverNotSigned`). A new waiver version with `RequiresResign` asks members to sign again.
- Workouts belong to the person: members always see their own history, even after leaving a gym. Trainers see and log workouts only for members currently assigned to them (a new trainer sees the full history).
- There is no preset exercise library. Exercises are created by name and saved to the member's own list (`Exercise.UserId`), including ones a trainer creates while logging for them. Unique on (`UserId`, `lower(Name)`). Renaming keeps history; `ArchivedAt` hides an exercise without deleting its logs.
- One open workout per member at a time; member and trainer add to the same workout, and `WorkoutSet.LoggedByUserId` records who entered each set.
- As built (#189): `DailyGymStats` has a gym-wide row (`LocationId` null: members, cancellations, MRR, revenue, totals) and one row per location (check-ins, classes, appointments, product revenue); `HourlyAttendance` gained `GymId` (RLS); breakdowns (revenue by offer / method / training mode, fill by class type, trainer utilization) are rows of `DailyBreakdown` (`Kind`, `Label`, `Value`, `Extra`). Each module answers its part through its contract; the hourly job rebuilds today and yesterday.
- As built (#188): `AppointmentSeries` keeps only who / what and how many dates were asked (`Requested`); the dates are the appointments themselves (`Appointment.SeriesId`), each booked like a single one (free slot, exclusion constraint, one use). Day of week, time and weeks aren't stored: moved or skipped weeks make them inexact anyway.
- As built (#185): a conversation always has exactly two sides (the member, and the gym's shared inbox or one staff member), so `ConversationParticipant` and `ConversationBlock` became columns on `Conversation`: `MemberGymUserId`, `StaffGymUserId` (null = the gym), `MemberLastReadAt`, `StaffLastReadAt`, `LastMessageAt` / `LastMessagePreview`, `BlockedAt` / `BlockedByGymUserId`, `ReportedAt` / `ReportedByGymUserId` / `ReportReason`; unique (gym, member, staff) with NULLS NOT DISTINCT. `Message` gained `FromMember` and `SenderUserId` (account deletion empties the person's messages in every gym, found through a read-only "own rows" policy).
- As built (#183): `Workout.GymId` is stored as `tenant_gym_id` (a `gym_id` column would mark a gym-owned table with row-level security; workouts are the person's), plus `StartedAt`; weights are whole grams (`weight_grams`) and body fat tenths of a percent (`body_fat_per_mille`), since the schema allows no floating-point columns; `Exercise.NameKey` (lower case, single spaces) carries the unique index. One open workout per person is a partial unique index (`finished_at IS NULL`).
- Personal records (heaviest weight, estimated one-rep max) are calculated from `WorkoutSet`, not stored.
- In a `MemberGym` conversation the gym side is a shared inbox answered by front desk and managers.

---

## Module 7: Sales (point of sale)

A simple point of sale for the front desk: drinks, supplements, merch, rentals. **No fiscal integration**: receipts
are marked "Не е фискална сметка / Not a fiscal receipt"; in real life a gym records cash sales on its certified
fiscal register alongside LiftArena.

```mermaid
erDiagram
    Gym ||--o{ ProductCategory : has
    ProductCategory ||--o{ Product : contains
    Product ||--o{ StockMovement : "stock changes"
    Location ||--o{ StockMovement : "stocked at"
    Location ||--o{ Sale : "sold at"
    GymUser |o--o{ Sale : "buys (empty = walk-in)"
    Sale ||--|{ SaleLine : contains
    Product ||--o{ SaleLine : ""
    Sale ||--o{ Payment : "paid by"
    Sale |o--o{ StockMovement : causes
    Location ||--o{ CashDrawerSession : has
    CashDrawerSession ||--o{ Sale : "cash sales in"

    ProductCategory {
        uuid Id PK
        uuid GymId FK
        text Name "Drinks, Supplements, Merch"
    }
    Product {
        uuid Id PK
        uuid GymId FK
        uuid CategoryId FK
        text Name
        bigint Price
        text ImageUrl
        bool TrackStock
        int LowStockThreshold
        bool IsActive
    }
    StockMovement {
        uuid Id PK
        uuid GymId FK
        uuid ProductId FK
        uuid LocationId FK
        int Delta "+24 delivery, -1 sale"
        text Reason "Delivery|Sale|Return|Damaged|Correction"
        uuid SaleId FK
        uuid CreatedByGymUserId FK
        timestamptz CreatedAt
    }
    Sale {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid GymUserId FK "null for walk-ins"
        uuid SoldByGymUserId FK
        uuid CashDrawerSessionId FK
        bigint Total
        text Status "Completed|Refunded"
        timestamptz CreatedAt
    }
    SaleLine {
        uuid SaleId PK, FK
        uuid ProductId PK, FK
        uuid GymId FK
        int Quantity
        bigint UnitPrice "snapshot at sale time"
        bigint LineTotal
    }
    CashDrawerSession {
        uuid Id PK
        uuid GymId FK
        uuid LocationId FK
        uuid OpenedByGymUserId FK
        timestamptz OpenedAt
        bigint OpeningCash
        uuid ClosedByGymUserId FK
        timestamptz ClosedAt
        bigint ExpectedCash
        bigint CountedCash
        bigint Difference
        text Notes
    }
```

**Notes**
- Stock is a **ledger** (`StockMovement`), per location: current stock = sum of `Delta`. Never a counter that gets overwritten.
- A sale creates its `SaleLine`s, one `StockMovement` (−quantity) per tracked product, and one or more `Payment`s (`Kind = Sale`; methods `Cash`, `Card` on the gym's own terminal (recorded only), `CardOnFile` via Stripe) in one transaction.
- Refunds: Owner / Manager only; stock returns automatically (`Reason = Return`); written to the audit log.
- Cash drawer: front desk opens a session with starting cash and closes it by counting; `ExpectedCash` = opening cash + cash sales − cash refunds; `Difference` = counted − expected. One open session per location at a time.
- A product falling to `LowStockThreshold` raises a low-stock notification to managers.
- Product revenue flows into `DailyGymStats.ProductRevenue`.
