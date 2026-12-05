# LiftArena: Screen Inventory and Navigation

Every screen of the mobile and web apps, who sees it, how users move between screens, and which phase needs it.
This is the input for the design system ([#45](https://github.com/vasiltasev/LiftArena/issues/45)) and the
mockups ([#46](https://github.com/vasiltasev/LiftArena/issues/46)). Flows: [`../docs/user-flows.md`](../docs/user-flows.md);
endpoints: [`../docs/api-design.md`](../docs/api-design.md).

**Phase tags:** `P1` Foundation · `P2` Scheduling · `P3` Real-time & notifications · `P4` Extras · `P5` Polish.

- [Mobile app](#mobile-app)
- [Web app](#web-app)
- [Deep links](#deep-links)
- [Screen states](#screen-states)
- [Decisions](#decisions)

---

## Mobile app

One app for all gyms, re-themed to the selected gym. Members, trainers and specialists use it.

### Navigation overview

```mermaid
flowchart TB
    start([App opens]) --> auth{Logged in?}
    auth -- no --> welcome[Welcome + language]
    welcome --> login[Log in]
    welcome --> register[Register: account · personal details · emergency contact]
    register --> confirm[Confirm email]
    login --> forgot[Forgot / reset password]
    auth -- yes --> gym{Member of a gym?}
    confirm --> gym
    login --> gym
    gym -- no --> find[Find a gym: search or scan QR poster]
    find --> preview[Gym preview]
    preview --> join[Join] --> waiver[Sign waiver] --> role
    gym -- yes --> role{Role at this gym}
    role -- member --> memberTabs[[Member tabs]]
    role -- trainer / specialist --> staffTabs[[Staff tabs]]
    role -- both --> viewSwitch{View switch in Profile}
    viewSwitch --> memberTabs
    viewSwitch --> staffTabs
```

### Before login `P1`

| Screen | Contents |
|---|---|
| Welcome | Language choice (mk / en), log in, register |
| Log in | Email, password, "forgot password" |
| Register | 3 steps: account (email, password) · personal details (name, phone, date of birth, gender, language) · emergency contact |
| Confirm email | "Check your inbox", resend |
| Forgot / reset password | Email → link → new password |

### Choosing a gym `P1`

| Screen | Contents |
|---|---|
| My gyms | Gyms the person belongs to, with role badges; shown when in more than one |
| Find a gym | Search by name / city, **scan the QR poster** at the reception |
| Gym preview | Branding, locations and hours, offers, staff, "Join" |
| Sign waiver | Waiver text, drawn signature; guardian name + signature under 18 |
| Gym switcher | At the top of Home / Today, for people in several gyms |

### Member: bottom tabs

```
┌────────┬──────────┬────────────┬──────────┬─────────┐
│  Home  │ Schedule │  Check-in  │ Workouts │ Profile │
└────────┴──────────┴────────────┴──────────┴─────────┘
                     (large, centre)
```

```mermaid
flowchart LR
    subgraph Home
        home[Home] --> notif[Notifications inbox P3]
        home --> msgs[Messages P4] --> convo[Conversation]
        home --> statusCard[Status card actions]
    end
    subgraph Schedule
        sched[Schedule] --> classes[Classes] --> classDetail[Class detail]
        sched --> appts[Appointments] --> providers[Providers] --> providerProfile[Provider profile] --> slots[Free slots] --> request[Request / book]
        sched --> facilities[Facilities] --> facSlots[Facility slots]
        sched --> myBookings[My bookings]
    end
    subgraph CheckIn[Check-in]
        qr[Rotating QR]
    end
    subgraph Workouts
        workouts[Workouts] --> workout[Workout screen] --> addEx[Add exercise] 
        workout --> finish[Finish + records]
        workouts --> history[History] --> workoutDetail[Workout detail]
        workouts --> myEx[My exercises] --> progress[Exercise progress]
        workouts --> body[Body measurements]
    end
    subgraph Profile
        profile[Profile] --> membership[My membership] --> changeTrainer[Change trainer]
        profile --> offers[Offers] --> offerDetail[Offer detail] --> chooseTrainer[Choose trainer] --> pay[Payment] --> done[You're all set]
        profile --> receipts[Receipts]
        profile --> settings[Settings]
    end
```

| Tab | Screen | Contents | Phase |
|---|---|---|---|
| **Home** | Home | Gym header in the gym's branding; "~42 people now"; **status card** (active plan + remaining usage, or warnings: payment failed, waiver missing, no membership → offers); next bookings and appointments; announcements | P1 (bookings P2) |
| | Notifications inbox | 🔔 in the top bar; unread badge | P3 |
| | Messages | 💬 in the top bar; conversations with the gym or a trainer → conversation | P4 |
| **Schedule** | Classes | Day picker, filters (class type, location, trainer) | P2 |
| | Class detail | Live free spots, "Needs N more people to run", trainer, space; book / join waitlist / cancel / claim spot | P2 |
| | Appointments | Service (PT, massage, ...) → providers → provider profile → free slots → request or book → confirmation | P2 |
| | Facilities | Sauna, courts → slots → book | P2 |
| | My bookings | Upcoming / past; cancel | P2 |
| **Check-in** | Rotating QR | Full screen, maximum brightness, 30-second countdown ring, status line ("Valid · Monthly with trainer"); works offline; explains when there's no valid plan | P1 |
| **Workouts** | Workouts | Start / continue workout, recent workouts | P4 |
| | Workout screen | Exercises → add exercise (search my list or create, e.g. "Dips machine (triceps)") → log sets (copy previous) → notes → finish → record celebration | P4 |
| | History · workout detail | | P4 |
| | My exercises · exercise progress | Rename / archive; heaviest weight and estimated one-rep max over time | P4 |
| | Body measurements | Weight, body fat; trend chart | P4 |
| **Profile** | My membership | Plans, remaining usage, freeze, cancel / undo, change trainer at renewal (P2) | P1 |
| | Offers | List → offer detail → choose trainer (semi-personal) → Stripe Payment Sheet → "You're all set" | P1 |
| | Receipts · payment method | Plans and product purchases; update card | P1 |
| | Waiver | View the signed PDF | P1 |
| | Settings | Personal details + photo, language, notification settings (P3), calendar feed (P2), logged-in devices, delete account, log out; **view switch** for people with both roles | P1 |

### Trainer and specialist: bottom tabs

```
┌────────┬────────────┬────────────┬──────────┬─────────┐
│ Today  │ My members │  Check-in  │ Requests │ Profile │
└────────┴────────────┴────────────┴──────────┴─────────┘
```

Specialists see the same tabs **without "My members"** (no semi-personal clients); their Today shows appointments only.

| Tab | Screen | Contents | Phase |
|---|---|---|---|
| **Today** | Today | My shift, classes I teach, today's appointments, large **Clock in / out** button | P2 |
| | Class roster | Who's booked; mark attendance; **Run anyway** (minimum group size) | P2 |
| | Appointment detail | Member, time, notes; complete / no-show; log workout (P4) | P2 |
| **My members** | My members | **People in the gym now** at the top, then all assigned members (semi-personal + personal) | P2 |
| | Member profile | Plan summary, notes, workout history, progress; **log workout for them** | P2 (workouts P4) |
| **Check-in** | Rotating QR | Entry, or clock in / out | P1 |
| **Requests** | Requests | Appointment requests to approve / decline (badge count); my time-off requests (P4) | P2 |
| **Profile** | Profile | My staff profile and photo, weekly availability, services I offer, my shifts (P4), time off (P4), messages (P4), personal settings, **view switch** | P2 |

### Member + staff at the same gym: the view switch

A person with both a staff role and a member role at the same gym (e.g. a trainer who also trains there) gets a
switch in Profile: **View: [ Staff ] [ Member ]**. Staff view shows the staff tabs; member view shows the member
tabs. The app remembers the last choice. People with one role never see the switch.

---

## Web app

### Public pages (no login) `P1`

| Screen | Contents |
|---|---|
| LiftArena landing + pricing | For gym owners: product, platform plans (MKD), "Start free trial" |
| Public gym page `/g/{slug}` | Gym branding, locations and hours, offers, class schedule, staff, "Get the app" |
| Log in · register · reset password | |

### Onboarding wizard (new owner) `P1`

```mermaid
flowchart LR
    s1[1 Gym details] --> s2[2 Branding + live preview] --> s3[3 First location + hours] --> s4[4 Starter template: services + offers] --> s5[5 Payments: Stripe or manual] --> s6[6 Waiver] --> s7[7 Invite staff] --> dash[Dashboard + checklist]
```

### Dashboard: sidebar by role

```mermaid
flowchart LR
    side[Sidebar] --> home[Home]
    side --> desk[Front desk]
    side --> members[Members]
    side --> schedule[Schedule]
    side --> catalog[Catalog]
    side --> staff[Staff]
    side --> sales[Sales P4]
    side --> comms[Communication P4]
    side --> analytics[Analytics P4]
    side --> audit[Audit log P4]
    side --> settings[Settings]
    desk --> scanner[Scanner + live feed]
    desk --> lookup[Member lookup + manual check-in]
    desk --> sell[Sell offer]
    desk --> till[POS till P4]
    desk --> drawer[Cash drawer P4]
    desk --> inbox[Gym inbox P4]
    members --> memberDetail[Member detail]
```

| Section | Screens | Owner | Manager | Front desk | Phase |
|---|---|---|---|---|---|
| **Home** | KPIs, setup checklist, alerts (payment problems, low stock, cash drawer differences) | ✓ | ✓ | — | P1 (KPIs P4) |
| **Front desk** | **Scanner** (browser camera) + live check-in feed; **member lookup** + manual check-in; **sell offer** (cash / bank transfer); **POS till** (P4); **cash drawer** (P4); **gym inbox** (P4) | ✓ | ✓ | ✓ (home page) | P1 |
| **Members** | List (search, filters, pages) → **member detail**: overview · plans & payments · bookings · check-ins · waiver · notes | ✓ | ✓ | read | P1 |
| **Schedule** | **Week calendar** (classes per space), class schedules (templates), session detail + roster, appointments per provider, facility bookings | ✓ | ✓ | read | P2 |
| **Catalog** | Services, **offer builder** (services + limits), promo codes | ✓ | ✓ | — | P1 |
| **Staff** | Staff list, invitations, staff detail (roles, locations, profile, availability, services), timesheets (P2), **shift roster** (P4), time-off approvals (P4) | ✓ | ✓ | — | P1 |
| **Sales** | Products, stock per location, deliveries, sales history, cash drawer reports | ✓ | ✓ | deliveries | P4 |
| **Communication** | Announcements (filters + recipient preview), saved audiences | ✓ | ✓ | — | P4 |
| **Analytics** | Overview, attendance heatmap, classes, trainers, revenue | ✓ | ✓ | — | P4 |
| **Audit log** | Filterable history | ✓ | own locations | — | P4 |
| **Settings** | Gym details, branding, locations & hours, gym rules (`GymSettings`), payments (Stripe Connect), waiver editor, kiosks, **LiftArena subscription** | ✓ (payments + subscription owner-only) | partly | — | P1 |
| **Account** | My profile, language, devices | ✓ | ✓ | ✓ | P1 |

Trainers and specialists use the mobile app; on the web they only have their account page (the dashboard is for
owners, managers and front desk).

### Kiosk mode (tablet at the entrance) `P1`

```mermaid
flowchart LR
    pair[Pairing: enter code once] --> idle[Idle: gym logo, Scan your code]
    idle --> result{Scan}
    result -- allowed --> green[Green: photo + Welcome, Ana]
    result -- denied --> red[Red: photo + reason]
    green --> idle
    red --> idle
```

Results return to the idle screen after 3 seconds. A kiosk tied to a facility (e.g. the sauna door) checks that
service instead of gym access.

### Platform admin `P1` (minimal)

Gyms list → gym detail (status, plan, mark invoice paid, suspend / reactivate), platform stats, jobs dashboard (Hangfire).

### Member web portal `P5`

Members use the mobile app. Until Phase 5 the web offers members only the public gym page and its offers; a member
web portal mirroring the main mobile screens comes in Phase 5.

---

## Deep links

| Link | Opens |
|---|---|
| QR poster at the reception | That gym's preview → join |
| "You got the spot" / "Class cancelled" notification | That class |
| "Appointment requested" (to the provider) | Requests tab, on that request |
| "Payment failed" | My membership → update card |
| New message | That conversation |
| Staff invitation email | Accept invitation (log in or register first) |
| Password reset / email confirmation | Reset / confirmation screen |

---

## Screen states

Every main screen handles:

| State | Treatment |
|---|---|
| **Empty** | Friendly message + next action ("No bookings yet: see the schedule", "No workouts yet: start your first") |
| **Loading** | Skeleton placeholders shaped like the content, not spinners everywhere |
| **Offline** | Banner; last loaded data stays visible; the QR code keeps working |
| **Error** | Translated message from the ProblemDetails `code` + "Try again" |
| **No gym yet** | Find a gym |
| **No membership** | Status card → offers |
| **Waiver missing** | Status card → sign waiver; check-in explains why it's blocked |
| **Payment overdue** | Status card → update card; grace period shown |
| **Gym suspended** | Read-only banner for staff; members see that the gym is unavailable |

---

## Decisions

- Member tabs: Home · Schedule · **Check-in (centre)** · Workouts · Profile.
- Trainer / specialist tabs: Today · My members (trainers only) · Check-in · Requests · Profile.
- People with a staff and a member role at the same gym get a **Staff / Member view switch** in Profile.
- Messages are reached from an icon on Home, not a tab.
- The member web portal is Phase 5; mobile first.
- Trainers and specialists work in the mobile app; the web dashboard is for owners, managers and front desk.
