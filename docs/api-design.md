# LiftArena: API Design

The HTTP API of the LiftArena backend: the conventions every endpoint follows, then the endpoints per module.
Endpoints are built phase by phase; the generated OpenAPI document is the exact, always-current reference once code
exists. See also [`architecture.md`](architecture.md), [`diagrams/erd.md`](diagrams/erd.md) and
[`user-flows.md`](user-flows.md).

- [Part 1: Conventions](#part-1-conventions)
- [Part 2: Endpoints per module](#part-2-endpoints-per-module)

---

## Part 1: Conventions

### Route groups

| Prefix | For | Auth |
|---|---|---|
| `/api/v1/auth/...` | Registration, login, tokens, password reset | None (rate limited) |
| `/api/v1/public/...` | Gym discovery, gym page, offers, schedule, platform pricing | None |
| `/api/v1/me/...` | The logged-in person **across gyms**: profile, devices, notifications, exercises, workouts | JWT |
| `/api/v1/gyms/{gymId}/...` | Everything **inside a gym** | JWT + role / location at that gym |
| `/api/v1/kiosk/...` | Registered kiosk devices | Device token |
| `/api/v1/admin/...` | Platform admin | JWT + `IsPlatformAdmin` |
| `/api/v1/webhooks/stripe` | Stripe | Stripe signature |
| `/hubs/live` | SignalR hub | JWT |

Each prefix is a Minimal API **route group**: authentication, tenant resolution, rate limiting and OpenAPI tags are
attached once per group, not per endpoint.

### Data format

| Topic | Rule | Example |
|---|---|---|
| JSON | camelCase | `{ "firstName": "Ana" }` |
| Enums | Strings | `"status": "PastDue"` |
| Moments in time | ISO 8601, UTC | `"startsAt": "2027-01-05T17:00:00Z"` |
| Local schedule times | `HH:mm`, interpreted in the location's time zone | `"startTimeLocal": "18:00"` |
| Dates | `YYYY-MM-DD` | `"date": "2027-01-05"` |
| Money | Minor units + currency | `"price": { "amount": 180000, "currency": "MKD" }` (= 1.800 ден.) |
| IDs | UUID v7 strings | `"id": "0194c3b2-..."` |
| Language | `Accept-Language: mk` or `en` | |

### Status codes

| Status | When |
|---|---|
| `200` | Success with a body |
| `201` + `Location` | Created |
| `204` | Success, nothing to return |
| `400` | Validation failed (per-field `errors`) |
| `401` | Not logged in, or token expired |
| `403` | Logged in but not allowed |
| `404` | Not found, **or it belongs to another gym** (other tenants' data is never revealed) |
| `409` | Business conflict: class full, slot taken, allowance used up, ... |
| `412` | Precondition failed: edited by someone else since it was read (ETag) |
| `429` | Rate limited |

### Errors: ProblemDetails with a machine-readable code

```json
{
  "type": "https://liftarena.app/errors/class-full",
  "title": "This class is full",
  "status": 409,
  "code": "scheduling.class_full",
  "detail": "Spin on Tue 18:00 has no free spots.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

- `code` is stable and namespaced by module (`billing.allowance_used_up`, `checkin.waiver_not_signed`, ...). The apps translate errors by `code`, so wording never depends on the server.
- Validation errors add `errors`: `{ "email": ["validation.email_invalid"] }`.
- `traceId` finds the request in Application Insights.

### Reliability

- **Idempotency:** purchases, bookings, appointments and manual payments accept an `Idempotency-Key` header. The key and its response are kept for 24 hours; a retry returns the stored response instead of acting twice.
- **Optimistic concurrency:** editable configuration (settings, offers, schedules, branding) returns an `ETag`; `PUT` / `PATCH` must send `If-Match`. A stale version returns `412`. Backed by Postgres `xmin`.
- **Commands as sub-resources:** actions that aren't plain edits are `POST`s on the resource (`POST /bookings/{id}/cancel`, `POST /appointments/{id}/approve`). One endpoint, one handler, one clear intent.

### Pagination

| Style | Query | Used for |
|---|---|---|
| Cursor | `?cursor=...&limit=50` → `{ "items": [...], "nextCursor": "..." }` | Endless lists that grow while you read: check-ins, notifications, messages, workouts, audit log |
| Pages | `?page=2&pageSize=25` → `{ "items": [...], "page": 2, "pageSize": 25, "totalCount": 312 }` | Admin tables where people jump around: members, payments, staff |

### Filtering, sorting, export

- Filters are query parameters (`?status=Active&locationId=...`); dates as `from` / `to`.
- Sorting: `?sort=lastName` or `?sort=-createdAt` (descending).
- Reports support `?format=csv` (Full analytics tier).

### Rate limits

| Endpoint | Limit |
|---|---|
| Login, forgot password | 5 per minute per IP |
| Register | 3 per hour per IP |
| QR scan (kiosk, front desk) | 60 per minute per device / user |
| Public endpoints | 120 per minute per IP |
| Everything else | 300 per minute per user |

- **Client IP behind the proxy:** in Azure the API sits behind Container Apps' ingress; with `ProxyHeaders:Enabled`
  (set by the deployment, off locally) the IP comes from the right-most `X-Forwarded-For` entry, the one the ingress
  appended, so a client can't choose its own.
- **Per recipient:** emails anyone can trigger for any address (confirmation, password reset, "account exists") reach
  one address at most 5 times an hour (`Email:AccountEmailsPerAddressPerHour`), whatever IPs asked; the rest are logged
  as Skipped.

### Authentication

- `POST /auth/login` returns a short-lived access token (JWT) and a refresh token.
- Send `Authorization: Bearer <access token>`.
- `POST /auth/refresh` rotates the refresh token (old one becomes invalid; reuse revokes the device's tokens, except within a 30-second grace period for lost answers).
- Every authenticated request checks the token's session, so logout and revocation take effect at once.
- Login needs a confirmed email (`identity.email_not_confirmed`); repeated wrong passwords give 429 `common.too_many_requests` with `Retry-After` (no account lockout). `register`, `forgot-password` and `resend-confirmation` always answer 202, so they don't reveal which emails have accounts. Details: ADR 0007, implementation section.
- Mobile stores tokens in SecureStore; the web keeps the access token in memory (see [ADR 0007](adr/0007-token-storage-web-vs-mobile.md)).

### OpenAPI

The built-in OpenAPI document is generated from the endpoints. Every endpoint has a stable `operationId`
(e.g. `BookClass`), which becomes the function name in the TypeScript client generated into `packages/shared`.

---

## Part 2: Endpoints per module

Paths in the module sections below are **relative to `/api/v1/gyms/{gymId}`** unless they start with `/me`,
`/auth`, `/public`, `/kiosk`, `/admin`, `/webhooks`, or `/invitations` (those are relative to `/api/v1`).

**Roles:** 👑 Owner · 🧑‍💼 Manager · 🛎️ FrontDesk · 🏋️ Trainer · 💆 Specialist · 🙋 Member · "staff" = any staff role.
Managers, front desk, trainers and specialists act only at their assigned locations.
In code each role column is a named permission (`Locations.Manage`, `Payments.Refund`, ...) mapped to roles in one
place (`SharedKernel/Authorization/Permissions.cs`); endpoints declare `.RequirePermission(...)` and a test fails if a gym
endpoint declares none. Members of the gym without the permission get **403** `common.forbidden`; outsiders still get 404.

### Identity and "me" (not tied to a gym)

```
POST   /auth/register
POST   /auth/login
GET    /auth/demo                            is the public demo on, and its roles (#207)          public
POST   /auth/demo                            { role }: sign in as that demo person (Demo:Enabled; 20/min/IP)  public
POST   /auth/refresh
POST   /auth/logout
POST   /auth/logout-all
POST   /auth/confirm-email
POST   /auth/resend-confirmation
POST   /auth/forgot-password
POST   /auth/reset-password

GET    /me                              profile
PATCH  /me                              edit profile, language
DELETE /me                              delete account (anonymize)
POST   /me/photo/upload-url             short-lived Blob upload link
GET    /me/gyms                         gyms I belong to + my roles there
GET    /me/sessions                     my logged-in devices
DELETE /me/sessions/{id}                log out one device
POST   /me/push-devices                 register Expo push token
DELETE /me/push-devices/{id}
GET    /me/notification-preferences
PUT    /me/notification-preferences
POST   /invitations/preview             gym, role, email, locations, accountExists for a token (20/min/IP)
POST   /invitations/accept              accept: signed in with the invited email, or with new-account fields
                                        (account created already confirmed: the link proved the inbox)
```

### Public

```
GET /public/gyms?search=&city=&page=       gym discovery: operating gyms with an open location, 20 per page
GET /public/gyms/{slug}                     branding, locations, opening hours
GET /public/gyms/{slug}/offers             active offers with their services and limits
GET /public/gyms/{slug}/schedule?from=&to=
GET /public/gyms/{slug}/staff               trainers and specialists
GET /public/platform-plans                  LiftArena pricing
```

### Tenancy

```
POST   /api/v1/gyms                          create a gym (onboarding): 14-day trial, caller = Owner,
                                             default settings; max 2 trial gyms per owner, 5/h/user   any user
GET    /api/v1/gyms/slug-availability?slug=  { available, reason: invalid|reserved|taken }            any user
GET    /                                     gym details                            staff
GET    /me                                   my roles, locations + permissions here any role here
PATCH  /                                     name, tagline, time zone, language (slug never changes)  👑
GET    /onboarding                           setup checklist: steps Done|Todo|ComingSoon, computed    👑
GET    /branding                                                                    staff
PUT    /branding                             (ETag)                                 👑
POST   /branding/upload-url                  create-only link into uploads/gyms/{gymId}/            👑
PUT    /branding/logo | /branding/hero       { fileName }: checked (PNG/JPEG/WebP, logo ≤ 1 MB, hero ≤ 3 MB),
                                             copied to the public branding container, version bumps   👑
DELETE /branding/logo | /branding/hero                                                      👑
GET    /settings                                                                    👑🧑‍💼
PUT    /settings                             all GymSettings (ETag)                 👑🧑‍💼
GET    /locations                                                                   staff
POST   /locations                                                                   👑
GET    /locations/{id}                                                              staff
PATCH  /locations/{id}                                                              👑
DELETE /locations/{id}                       deactivate (kept for history)          👑
PUT    /locations/{id}/hours                 whole week, days[].intervals[] (split hours, past midnight, 24 h); unlisted days closed   👑🧑‍💼 (own locations)
POST   /join                                 join as a member (outside the tenant check; needs an emergency contact)  any user
GET    /members?search=&status=&page=&pageSize=   member list: Identity filters / sorts / pages the gym's member IDs   👑🧑‍💼🛎️
GET    /members/{gymUserId}                  profile (photo link), status, notes; plans / waiver / check-ins later   👑🧑‍💼🛎️
PATCH  /members/{gymUserId}                  notes, status Active|Suspended (not for staff: 409)   👑🧑‍💼
GET    /staff                                                                       👑🧑‍💼
DELETE /staff/{id}                           remove staff roles (a member stays a member) 👑🧑‍💼 (Manager: desk/trainer/specialist at own locations)
GET    /staff/invitations                    open invitations                       👑🧑‍💼
POST   /staff/invitations                    email, one role, locations             👑🧑‍💼 (Manager: desk/trainer/specialist, own locations)
POST   /staff/invitations/{id}/resend        new link, old one stops working        👑🧑‍💼
DELETE /staff/invitations/{id}                                                      👑🧑‍💼
POST   /onboarding/staff/skip                "no staff to invite"                   👑
PUT    /staff/{id}/roles                                                            👑
PUT    /staff/{id}/locations                                                        👑
GET    /staff/{id}/profile                   bio, specialties, bookable, account photo all
PUT    /staff/{id}/profile                   { bio, specialties, isBookable }       self, 👑🧑‍💼
PUT    /staff/{id}/client-limit              { maxSemiPersonalClients } (0–200)     👑🧑‍💼
GET    /staff/{id}/services                  appointment services offered           all
PUT    /staff/{id}/services                  replace the list                       self, 👑🧑‍💼
GET    /staff/{id}/availability              weekly, per location, local "HH:mm"    all
PUT    /staff/{id}/availability              whole week; only where they work, no overlaps self, 👑🧑‍💼
```

### Catalog and billing

```
GET    /subscription                         our LiftArena plan, trial, limits + usage 👑
POST   /subscription/checkout                { planCode, interval } → { url }; works while read-only 👑
POST   /subscription/portal                  → { url } Stripe billing portal; works while read-only 👑
POST   /payments/connect                     create the gym's Stripe account (once) + onboarding link 👑
GET    /payments/account?refresh=            Connect status (refresh=true asks Stripe now) 👑
POST   /onboarding/payments/manual-only      "cash and bank transfer only" (checklist step done) 👑
GET    /services?includeArchived=                                                   staff
POST   /services                             kind fixed at creation                 👑🧑‍💼
PUT    /services/{id}                        name, description, kind settings       👑🧑‍💼
DELETE /services/{id}                        archive; 409 if an active offer uses it 👑🧑‍💼
GET    /plans?includeArchived=               offers (members: public offers, #27)   staff
POST   /plans                                with entitlements                      👑🧑‍💼
GET    /plans/{id}                           (ETag)                                 staff
PUT    /plans/{id}                           with entitlements (If-Match)           👑🧑‍💼
POST   /plans/{id}/archive | /restore                                               👑🧑‍💼
POST   /catalog/starter-template             "Typical gym", only into an empty catalog 👑🧑‍💼
GET    /trainers?availableOn=                every trainer: clients that day, max, available (card checkouts hold a place 30 min) 🙋 staff
GET    /trainers/me/members                  my assigned members now, people in the gym first  🏋️
GET    /trainers/me/members/{id}/plans       an assigned member's plans and what's left  🏋️ (own members)
POST   /plans/{planId}/purchase              { promoCode?, trainerGymUserId? } buy by card → Payment Sheet data; plan Incomplete until Stripe's webhook 🙋 (idempotent)
POST   /members/{gymUserId}/plans            sell at the desk: Cash / BankTransfer; trainerGymUserId for semi-personal offers 🛎️🧑‍💼👑 (idempotent)
GET    /me/plans                             my plans here + used / remaining per service (any role)   🙋
GET    /member-plans/{id}                    details + usage                        plan owner, staff
POST   /member-plans/{id}/cancel             { reason? } ends at the period end; 409 commitment_not_over plan owner, 🛎️🧑‍💼👑
POST   /member-plans/{id}/undo-cancel        keep a plan that was set to end        plan owner, 🛎️🧑‍💼👑
POST   /member-plans/{id}/renew              manual renewal                         🛎️🧑‍💼👑 (idempotent)
POST   /member-plans/{id}/freeze             { startsOn, endsOn, reason? } local dates; period end moves plan owner, 🛎️🧑‍💼👑
DELETE /member-plans/{id}/freezes/{freezeId} remove an upcoming freeze / end the current one today plan owner, 🛎️🧑‍💼👑
POST   /member-plans/{id}/trainer-change     { trainerGymUserId } from the renewal; limit checked for that day plan owner
DELETE /member-plans/{id}/trainer-change     cancel the pending switch              plan owner
POST   /member-plans/{id}/reassign-trainer   { trainerGymUserId, reason } now; who + why kept 👑🧑‍💼
POST   /member-plans/{id}/override-commitment { reason } kept on the plan          👑🧑‍💼
POST   /me/payment-method                    update card: SetupIntent; setup_intent.succeeded switches the card subscriptions 🙋
GET    /payments?member=&from=&to=&page=                                            👑🧑‍💼🛎️
GET    /me/payments                          my receipts                            🙋
POST   /payments/{id}/refund                 { amount?, reason? } Stripe for cards, recorded for cash; plan keeps running 👑🧑‍💼 (idempotent)
GET    /promo-codes                          with how often each was used (paid purchases) 👑🧑‍💼
POST   /promo-codes                          percent or amount off the offer price, chosen offers 👑🧑‍💼
PATCH  /promo-codes/{id}                     switch off / on (never deleted)        👑🧑‍💼
GET    /plans/{planId}/quote?promoCode=      price now, with a code if given        🙋
POST   /api/v1/webhooks/stripe               Stripe events → inbox                  Stripe signature
```

### Scheduling

```
GET    /locations/{id}/spaces?includeArchived=                                      all
POST   /locations/{id}/spaces                facility service + slots optional      👑🧑‍💼 (own locations)
PUT    /spaces/{id}                          isActive: true restores                👑🧑‍💼 (own locations)
DELETE /spaces/{id}                          archives                               👑🧑‍💼 (own locations)
GET    /class-types?includeArchived=                                                all
POST   /class-types                          tied to a Class service                👑🧑‍💼
PUT    /class-types/{id}                     isActive: true restores                👑🧑‍💼
DELETE /class-types/{id}                     archives                               👑🧑‍💼
POST   /class-types/upload-url               picture upload link                    👑🧑‍💼
PUT    /class-types/{id}/image               use the uploaded picture               👑🧑‍💼
DELETE /class-types/{id}/image                                                      👑🧑‍💼
GET    /class-schedules?locationId=&includeEnded=                                   all
GET    /class-schedules/{id}                 with ETag                              all
POST   /class-schedules                      creates 4 weeks of sessions; 409 space_taken 👑🧑‍💼 (own locations)
PUT    /class-schedules/{id}                 (If-Match) unedited future sessions follow 👑🧑‍💼 (own locations)
DELETE /class-schedules/{id}                 ends it, removes future sessions       👑🧑‍💼 (own locations)
GET    /class-sessions?from=&to=&locationId=&spaceId=&classTypeId=  at most 42 days  all
GET    /class-sessions/{id}                                                         all
POST   /class-sessions                       one-off class                          👑🧑‍💼
PUT    /class-sessions/{id}                  substitute trainer, capacity (marks it edited) 👑🧑‍💼
POST   /class-sessions/{id}/cancel                                                  👑🧑‍💼
POST   /class-sessions/{id}/run-anyway       skip the minimum group size check      🏋️ (own class), 🧑‍💼👑
POST   /class-sessions/{id}/bookings         book (atomic spot; 409 class_full / not_covered+reason / booking_blocked+until) 🙋 (idempotent)
GET    /class-sessions/{id}/bookings         who booked                             🏋️ (own class), 🛎️🧑‍💼👑
POST   /bookings/{id}/cancel                 before cutoff free + refund, after = LateCancelled booker, 🛎️🧑‍💼👑
GET    /me/bookings                          from a day ago on, with class + space   🙋
POST   /class-sessions/{id}/waitlist         join a full class (409 spots_free otherwise) 🙋
DELETE /waitlist/{id}                        leave                                  🙋
POST   /waitlist/{id}/claim                  "first to claim" spot (atomic; 409 class_full when beaten) 🙋
GET    /me/waitlist                          my places, position, canClaim          🙋
GET    /class-sessions/{id}/roster           who's booked                           🏋️ (own class), 🛎️🧑‍💼👑
POST   /bookings/{id}/attendance             { attended } from 30 min before to a day after 🏋️ (own class), 🛎️🧑‍💼👑
GET    /members/{id}/restrictions            booking blocks, newest first           🛎️🧑‍💼👑
POST   /restrictions/{id}/lift               { reason } (kept)                      🛎️🧑‍💼👑
GET    /appointment-services                 bookable appointment services (with a bookable provider)  all
GET    /services/{serviceId}/providers                                              all
GET    /providers/{gymUserId}/slots?serviceId=&from=&to=&series=   free slots, local dates, max 31 days (calculated; series=true reaches as far as a weekly series)  all
POST   /appointments                         { serviceId, providerGymUserId, startsAt, notes } request or book  🙋 (idempotent)
GET    /me/appointments                      as member                              🙋
GET    /appointments?providerGymUserId=&from=&to=   a provider's appointments       provider (own), 🛎️🧑‍💼👑
POST   /appointments/{id}/approve                                                   provider
POST   /appointments/{id}/decline            { reason }                             provider
POST   /appointments/{id}/cancel             { reason }                             member, provider, 🧑‍💼👑
POST   /appointments/{id}/finish             { attended } held or missed, after the start  provider, 🧑‍💼👑
POST   /appointment-series/preview           free dates + uses left                 🙋
POST   /appointment-series                   dates[] (Idempotency-Key), skipped listed 🙋
POST   /appointment-series/{id}/approve                                             provider
POST   /appointment-series/{id}/decline                                             provider
POST   /appointment-series/{id}/cancel       the rest, normal refund rules          member, provider
GET    /appointment-series/{id}                                                     member, provider
GET    /facilities                           spaces with a Facility service, booked or walk-in  all
GET    /spaces/{id}/slots?date=              opening hours cut by the slot length, places left  all
POST   /spaces/{id}/bookings                 { startsAt } a place in a slot (atomic)   🙋 (idempotent)
POST   /facility-bookings/{id}/cancel        free before the cutoff (desk: always)  booker, 🛎️🧑‍💼👑
GET    /me/facility-bookings                                                        🙋
GET    /facility-bookings?spaceId=&date=     who booked a facility that day         🛎️🧑‍💼👑
```

### Check-in and time clock

```
GET    /me/checkin-credential                QR secret for this phone (+ server time) 🙋 staff
POST   /me/checkin-credential/reset          new secret: old codes stop working     🙋 staff
POST   /members/{id}/checkin-credential/reset    lost phone, at the desk            🛎️🧑‍💼👑
POST   /checkins/scan                        front desk scan (200 with result + reason) 🛎️
POST   /checkins/manual                      dead phone, by name                    🛎️
POST   /checkins/manual { serviceId }       a walk-in facility visit (sauna) by hand: same gate as a door kiosk  🛎️
GET    /checkins?locationId=&cursor=         check-in history                       🛎️🧑‍💼👑
GET    /checkins/services                    Access services a scan can check       🛎️🧑‍💼👑
GET    /members/{id}/checkin-status?locationId=  would they get in now (no record)  🛎️🧑‍💼👑
GET    /locations/{id}/occupancy             staff now; members (if enabled) with real-time, Phase 3
GET    /devices                              kiosks at the caller's locations       👑🧑‍💼
POST   /devices                              register a kiosk → 6-digit code (10 min) 👑🧑‍💼
POST   /devices/{id}/pairing-code            new code (re-pair a reset tablet)      👑🧑‍💼
DELETE /devices/{id}                         revoke: the token stops at once        👑🧑‍💼
POST   /api/v1/kiosk/pair                    kiosk exchanges pairing code for token  pairing code (5/min/IP)
GET    /api/v1/kiosk/me                      which gym / kiosk (401 once revoked)   device token
POST   /api/v1/kiosk/scan                    kiosk scan                             device token
GET    /me/time-clock                        clocked in now? + entries needing review  staff
GET    /time-clock/entries?gymUserId=&from=&to=   local dates; needsReview = open past its day  🧑‍💼👑 (their locations), self
PATCH  /time-clock/entries/{id}              { clockInAt, clockOutAt?, reason } originals kept  🧑‍💼👑
GET    /timesheets?from=&to=&locationId=&format=csv   hours + classes / appointments delivered (max 93 days)  🧑‍💼👑
```

### Notifications

```
GET    /api/v1/me/notifications?gymId=&cursor=&limit=   inbox, newest first (UUID v7 cursor)  all
GET    /api/v1/me/notifications/unread-count                                        all
POST   /api/v1/me/notifications/{id}/read                                           all
POST   /api/v1/me/notifications/read-all                                            all
GET    /announcements                                                               👑🧑‍💼
POST   /announcements/preview                → recipient count                      👑🧑‍💼
POST   /announcements                        send now or schedule                   👑🧑‍💼
POST   /announcements/{id}/cancel            scheduled only (#187)                  👑🧑‍💼
GET    /saved-audiences                                                             👑🧑‍💼
POST   /saved-audiences                                                             👑🧑‍💼
DELETE /saved-audiences/{id}                                                        👑🧑‍💼
```

### Messaging

```
GET    /conversations                        mine                                   all
POST   /conversations                        to the gym or a staff member           🙋; staff → assigned members
GET    /conversations/{id}/messages?cursor=                                         participants
POST   /conversations/{id}/messages                                                 participants
PATCH  /messages/{id}                        own messages                           sender
DELETE /messages/{id}                        own messages                           sender
POST   /conversations/{id}/read                                                     participants
POST   /conversations/{id}/block | /unblock  stops the member writing            gym side (staff / desk)
POST   /conversations/{id}/report            to the managers                        participants
GET    /conversations/reported                                                      👑🧑‍💼
GET    /conversations/contacts               trainers and specialists to write to   all
GET    /inbox                                gym's shared inbox                     🛎️🧑‍💼👑
```

Built in #185: `POST /conversations/{id}/messages` takes an `Idempotency-Key`. Live hints `MessageReceived` /
`MessageRead` go to the member's and the staff member's personal hub groups and, for conversations with the gym, to
the `inbox:{gymId}` group (`WatchInbox`, desk roles); no per-conversation group is needed. A new message notifies the
other side (category Messages: push, can be turned off); messages to the shared inbox notify nobody.

### Training: the member's own (follows them across gyms)

```
GET    /me/exercises?search=&includeArchived=
POST   /me/exercises
PATCH  /me/exercises/{id}                    rename (history kept)
POST   /me/exercises/{id}/archive | /restore
GET    /me/exercises/{id}/progress           personal records + chart data
GET    /me/workouts?cursor=
GET    /me/workouts/days?from=&to=           days with a workout (calendar, max 62 days)
GET    /me/workouts/open                     204 when there is none
POST   /me/workouts                          { gymId }: start, or get the open one
GET    /me/workouts/{id}
PATCH  /me/workouts/{id}                     notes
DELETE /me/workouts/{id}
POST   /me/workouts/{id}/finish
POST   /me/workouts/{id}/exercises
POST   /me/workout-exercises/{id}/sets       empty body copies the previous set
PATCH  /me/sets/{id}
DELETE /me/sets/{id}
GET    /me/body-measurements
POST   /me/body-measurements
DELETE /me/body-measurements/{id}
```

### Training: the trainer's side (assignment checked, `Workouts.Log`)

```
GET    /trainers/me/members                  "My members", in the gym now on top    🏋️
GET    /members/{id}/workouts?cursor=        the member's whole history             🏋️ (assigned)
GET    /members/{id}/workouts/open                                                  🏋️ (assigned)
POST   /members/{id}/workouts                start or join the open workout         🏋️ (assigned)
GET    /members/{id}/workouts/{workoutId}                                           🏋️ (assigned)
POST   /members/{id}/workouts/{workoutId}/finish                                    🏋️ (assigned)
POST   /members/{id}/workouts/{workoutId}/exercises                                 🏋️ (assigned)
POST   /members/{id}/workout-exercises/{weId}/sets                                  🏋️ (assigned)
PATCH  /members/{id}/sets/{setId}            only sets the trainer entered          🏋️ (assigned)
DELETE /members/{id}/sets/{setId}            only sets the trainer entered          🏋️ (assigned)
GET    /members/{id}/exercises?search=       the member's exercise list             🏋️ (assigned)
POST   /members/{id}/exercises               create in the member's list            🏋️ (assigned)
GET    /members/{id}/exercises/{exerciseId}/progress                                🏋️ (assigned)
```

Built in #183: the member's and the trainer's set endpoints are separate routes (each checks its own access); a
trainer writes only into the member's open workout, the member into any of their workouts. Weights are kilograms with
up to 3 decimals in the API and whole grams in the database.

### Waivers

```
GET    /waivers/current                      text to sign                           all
POST   /waivers                              publish a new version                  👑
POST   /waivers/sign                                                                🙋
GET    /members/{id}/waivers                                                        staff
GET    /signed-waivers/{id}/pdf                                                     signer, staff
```

### Analytics and audit

```
GET    /analytics/overview?from=&to=&locationId=&format=csv                         👑🧑‍💼 (CSV: Full tier)
GET    /analytics/heatmap?from=&to=&locationId=                                     👑🧑‍💼 (Full tier)
GET    /analytics/breakdown?kind=Offer|Method|Mode|ClassType|Trainer&from=&to=       👑🧑‍💼 (Full tier)
POST   /analytics/rebuild?days=              backfill the read model                👑🧑‍💼
GET    /audit-log?from=&to=&action=&actorId=&cursor=                                👑; 🧑‍💼 own locations
```

### Sales (point of sale, no fiscal integration)

```
GET    /product-categories                                                          staff
POST   /product-categories                                                          👑🧑‍💼
PATCH  /product-categories/{id}                                                     👑🧑‍💼
DELETE /product-categories/{id}                                                     👑🧑‍💼
GET    /products?categoryId=&active=                                                staff
POST   /products                                                                    👑🧑‍💼
PATCH  /products/{id}                                                               👑🧑‍💼
GET    /stock?locationId=                    current stock per product              staff
POST   /stock-movements                      delivery, damaged, correction          👑🧑‍💼 (🛎️ deliveries)
GET    /stock-movements?productId=&locationId=&cursor=                              👑🧑‍💼
POST   /sales                                sell at the desk: Cash, Card (own terminal), CardOnFile (saved card)  🛎️🧑‍💼👑 (idempotent)
GET    /sales?locationId=&from=&to=&page=                                           🛎️🧑‍💼👑
GET    /sales/{id}                           receipt (non-fiscal)                   staff, buyer
POST   /sales/{id}/refund                    stock returns automatically            👑🧑‍💼
GET    /cash-drawers/current?locationId=                                            🛎️🧑‍💼👑
POST   /cash-drawers/open                    starting cash                          🛎️🧑‍💼👑
POST   /cash-drawers/{id}/close              counted cash → difference              🛎️🧑‍💼👑
GET    /cash-drawers?locationId=&from=&to=   shift report with differences          🧑‍💼👑
```

Members see their product purchases among their receipts (`GET /me/payments`). There is no product shop in the
member app for now.

### Platform admin

```
GET    /admin/gyms?search=&status=&page=
GET    /admin/gyms/{id}
GET    /admin/stats
POST   /admin/gyms/{id}/suspend
POST   /admin/gyms/{id}/reactivate
POST   /admin/gyms/{id}/manual-payment            bank transfer: { planCode, interval, paidUntil } (Phase 1; GET /admin/gyms lists plans)
       /admin/jobs                                Hangfire dashboard
```

### SignalR hub: `/hubs/live`

| Client calls | Server sends |
|---|---|
| `WatchSession(sessionId)` / `UnwatchSession(sessionId)` | `SpotsChanged` |
| `WatchOccupancy(locationId)` / `UnwatchOccupancy(locationId)` | `OccupancyChanged` |
| `WatchFrontDesk(locationId)` (staff and kiosks only) | `CheckInRecorded` |
| `JoinConversation(id)` / `LeaveConversation(id)` | `MessageReceived`, `MessageRead` |
| *(personal group, joined automatically)* | `NotificationCreated`, `BookingUpdated`, `AppointmentUpdated` |

Every join is authorized on the server. Messages are hints: clients refetch from the REST API.
