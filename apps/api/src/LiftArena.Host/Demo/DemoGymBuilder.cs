using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Host.Demo;

/// <summary>Someone in a demo gym. <paramref name="Plan"/> says what they bought (see <see cref="DemoGymBuilder"/>).</summary>
internal sealed record DemoPerson(
    string Email, string FirstName, string LastName, string Gender, DateOnly BirthDate, string Language, string Role, string? Plan = null, int Since = 200);

/// <summary>An offer: <c>Kind</c> = the service kinds it covers with their allowance ("Access", "Class:12", "Sauna:4", ...).</summary>
internal sealed record DemoOffer(string Key, string Name, long Denars, bool Recurring, int? ValidityDays, string[] Covers, string? Description = null);

internal sealed record DemoClass(string Name, string Color, int Minutes, int Capacity, int DaysMask, TimeOnly Start, string Trainer, string Space, int? Min = null);

internal sealed record DemoGymSpec(
    Guid Id, string Slug, string Name, string Tagline, string Language, string PlatformPlan, (string Primary, string Secondary, string Accent, string Font) Brand,
    (string Name, string Address, int Capacity)[] Locations, DemoOffer[] Offers, DemoClass[] Classes, DemoPerson[] People, bool Sauna);

/// <summary>
/// Builds one demo gym with about three months of history (#206), relative to today so the demo never looks stale. A
/// seeded random makes every run the same. Counts that the app keeps elsewhere are derived from the rows written here:
/// booked places from bookings, allowance use from the usage ledger, stock from movements, expected cash from cash sales.
/// </summary>
internal sealed class DemoGymBuilder(DemoWriter db, DemoGymSpec gym, IReadOnlyDictionary<string, Guid> users, DateTimeOffset now, TimeZoneInfo zone, string? stripeAccount = null)
{
    public const int HistoryDays = 90;
    private const int AheadDays = 28;

    private readonly Random _random = new(gym.Slug.GetHashCode(StringComparison.Ordinal) & 0x7fffffff);
    private readonly Dictionary<string, Guid> _gymUsers = [];
    private readonly Dictionary<string, Guid> _homes = [];
    private readonly Dictionary<string, Guid> _services = [];
    private readonly Dictionary<string, (Guid Id, DemoOffer Offer)> _offers = [];
    private readonly List<Guid> _locations = [];
    private readonly Dictionary<string, Guid> _spaces = [];
    private readonly Dictionary<string, MemberPlanInfo> _plans = [];
    private readonly HashSet<string> _waiverMissing = [];
    private readonly Dictionary<(string Email, DateOnly Day), DateTimeOffset> _arrivals = [];
    private Guid _accessService;
    private DateOnly _today;

    private sealed record MemberPlanInfo(Guid Id, DemoOffer Offer, DateTimeOffset Start, DateTimeOffset End, string Status, Guid? Trainer, DateOnly? FrozenFrom, DateOnly? FrozenUntil)
    {
        /// <summary>Paid for on that day and not frozen. Status isn't checked: an expired plan was running before it ended.</summary>
        public bool CoversDay(DateTimeOffset at) =>
            at >= Start && at < End && !(FrozenFrom is { } f && FrozenUntil is { } u && DateOnly.FromDateTime(at.DateTime) >= f && DateOnly.FromDateTime(at.DateTime) < u);
    }

    private static Money Mkd(long denars) => new(denars * 100, "MKD");

    /// <summary>Text in the gym's own language: content a gym types is stored as written, in one language.</summary>
    private string T(string mk, string en) => gym.Language == "mk" ? mk : en;

    private DateTimeOffset At(DateOnly day, int hour, int minute = 0)
    {
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static Guid Id(DateTimeOffset at) => Guid.CreateVersion7(at);

    private DemoPerson Person(string email) => gym.People.Single(p => p.Email == email);

    private IEnumerable<DemoPerson> Members => gym.People.Where(p => p.Role == "Member");

    private DemoPerson Staff(string role) => gym.People.First(p => p.Role == role);

    public void Build()
    {
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var opened = At(_today.AddDays(-HistoryDays - 120), 9);

        Setup(opened);
        PeopleAndPlans(opened);
        Waivers(opened);
        var bookings = Classes(opened);
        Appointments();
        Sauna();
        CheckIns(bookings);
        TimeClock();
        Sales();
        Training();
        Messages();
        Announcement();
    }

    // ---------- the gym ----------
    private void Setup(DateTimeOffset opened)
    {
        db.Add("tenancy.gyms", new
        {
            gym.Id, gym.Slug, gym.Name, gym.Tagline, Status = "Active", Currency = "MKD", DefaultLanguage = gym.Language,
            DefaultTimeZone = zone.Id, StaffStepSkippedAt = opened, CreatedAt = opened,
        });
        db.Add("tenancy.gym_brandings", new
        {
            GymId = gym.Id, PrimaryColor = gym.Brand.Primary, SecondaryColor = gym.Brand.Secondary, AccentColor = gym.Brand.Accent,
            FontFamily = gym.Brand.Font, CreatedAt = opened,
        });
        var platformPlan = gym.PlatformPlan switch
        {
            "pro" => Guid.Parse("01930000-0000-7000-8000-000000000002"),
            "business" => Guid.Parse("01930000-0000-7000-8000-000000000003"),
            _ => Guid.Parse("01930000-0000-7000-8000-000000000001"),
        };
        db.Add("billing.gym_subscriptions", new
        {
            GymId = gym.Id, PlatformPlanId = platformPlan, Interval = "Month", Provider = "Manual", Status = "Active",
            CurrentPeriodEnd = now.AddDays(20), CancelAtPeriodEnd = false, PaidUntil = now.AddDays(20), CreatedAt = opened,
        });

        if (!string.IsNullOrWhiteSpace(stripeAccount))
        {
            db.Add("billing.gym_payment_accounts", new
            {
                GymId = gym.Id, StripeAccountRef = stripeAccount.Trim(), ChargesEnabled = true, PayoutsEnabled = true, DetailsSubmitted = true,
                OnboardingCompletedAt = opened, CreatedAt = opened,
            });
        }

        foreach (var (name, address, capacity) in gym.Locations)
        {
            var location = Id(opened.AddMinutes(_locations.Count));
            _locations.Add(location);
            db.Add("tenancy.locations", new { Id = location, GymId = gym.Id, Name = name, Address = address, City = T("Скопје", "Skopje"), TimeZone = zone.Id, MaxCapacity = capacity, IsActive = true, CreatedAt = opened });
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                var (open, close) = Hours(day);
                db.Add("tenancy.location_hours", new { LocationId = location, DayOfWeek = day.ToString(), GymId = gym.Id, OpensTimeLocal = open, ClosesTimeLocal = close, CreatedAt = opened });
            }
        }

        string[] kinds = ["Access", "Class", "SemiPersonal", "PT", "Massage", "Sauna"];
        foreach (var kind in kinds)
        {
            var id = Id(opened.AddMinutes(10 + Array.IndexOf(kinds, kind)));
            _services[kind] = id;
            var (name, serviceKind, approval, minutes, booking) = kind switch
            {
                "Access" => (T("Пристап во теретана", "Gym access"), "Access", false, (int?)null, false),
                "Class" => (T("Групни часови", "Group classes"), "Class", false, null, false),
                "SemiPersonal" => (T("Полуперсонален тренинг", "Semi-personal training"), "SemiPersonal", false, null, false),
                "PT" => (T("Персонален тренинг", "Personal training"), "Appointment", true, 60, false),
                "Massage" => (T("Масажа", "Massage"), "Appointment", false, 60, false),
                _ => (T("Сауна", "Sauna"), "Facility", false, null, true),
            };
            db.Add("billing.services", new { Id = id, GymId = gym.Id, Name = name, Kind = serviceKind, RequiresApproval = approval, DurationMinutes = minutes, RequiresBooking = booking, IsActive = true, CreatedAt = opened });
        }

        _accessService = _services["Access"];

        foreach (var offer in gym.Offers)
        {
            var id = Id(opened.AddMinutes(20 + _offers.Count));
            _offers[offer.Key] = (id, offer);
            db.Add("billing.plans", new
            {
                Id = id, GymId = gym.Id, offer.Name, offer.Description, BillingType = offer.Recurring ? "Recurring" : "OneTime",
                Interval = offer.Recurring ? "Month" : null, offer.ValidityDays, LocationAccess = "AllLocations", MinimumCommitmentMonths = 0,
                MaxFreezeDaysPerYear = offer.Recurring ? 30 : 0, IsActive = true, JoiningFee = Mkd(offer.Recurring ? 500 : 0), Price = Mkd(offer.Denars), CreatedAt = opened,
            });
            foreach (var cover in offer.Covers)
            {
                var parts = cover.Split(':');
                var (type, quantity, period) = parts.Length == 1 ? ("Unlimited", (int?)null, (string?)null)
                    : parts[1].EndsWith('t') ? ("Total", int.Parse(parts[1].TrimEnd('t'), System.Globalization.CultureInfo.InvariantCulture), null)
                    : ("PerPeriod", int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), "Month");
                db.Add("billing.plan_entitlements", new { PlanId = id, ServiceId = _services[parts[0]], GymId = gym.Id, AllowanceType = type, Quantity = quantity, Period = period, CreatedAt = opened });
            }
        }
    }

    private (TimeOnly Open, TimeOnly Close) Hours(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => (new TimeOnly(8, 0), new TimeOnly(20, 0)),
        DayOfWeek.Sunday => (new TimeOnly(9, 0), new TimeOnly(15, 0)),
        _ => (new TimeOnly(6, 0), new TimeOnly(23, 0)),
    };

    // ---------- people, plans, payments ----------
    private void PeopleAndPlans(DateTimeOffset opened)
    {
        var desk = Staff("FrontDesk").Email;
        foreach (var person in gym.People)
        {
            var joined = person.Role == "Member" ? now.AddDays(-person.Since).AddHours(-_random.Next(0, 10)) : opened;
            var gymUser = Id(joined);
            _gymUsers[person.Email] = gymUser;
            var home = person.Role == "Member" && _random.Next(3) == 0 ? _locations[^1] : _locations[0];
            _homes[person.Email] = home;
            db.Add("tenancy.gym_users", new { Id = gymUser, GymId = gym.Id, UserId = users[person.Email], HomeLocationId = home, Status = "Active", JoinedAt = joined, CreatedAt = joined });
            db.Add("tenancy.gym_user_roles", new { GymUserId = gymUser, person.Role, GymId = gym.Id, CreatedAt = joined });
            if (person.Role is "Manager" or "FrontDesk" or "Trainer" or "Specialist")
            {
                foreach (var location in _locations)
                {
                    db.Add("tenancy.staff_locations", new { GymUserId = gymUser, LocationId = location, GymId = gym.Id, CreatedAt = joined });
                }
            }

            if (person.Role is "Trainer" or "Specialist")
            {
                db.Add("tenancy.staff_profiles", new
                {
                    GymUserId = gymUser, GymId = gym.Id, MaxSemiPersonalClients = 15, IsBookable = true, CreatedAt = joined,
                    Bio = person.Role == "Trainer"
                        ? T($"{person.FirstName} тренира со луѓе повеќе од осум години: сила, техника и постепен напредок.", $"{person.FirstName} has coached for over eight years: strength, technique and steady progress.")
                        : T("Спортска и релаксирачка масажа, по договор.", "Sports and relaxing massage, by appointment."),
                    Specialties = person.Role == "Trainer" ? new[] { T("Сила", "Strength"), T("Мобилност", "Mobility") } : new[] { T("Масажа", "Massage") },
                });
            }
        }

        foreach (var person in Members.Where(p => p.Plan is not null))
        {
            var plan = person.Plan!;
            var gymUser = _gymUsers[person.Email];
            var (offerKey, state) = plan.Contains('|', StringComparison.Ordinal) ? (plan.Split('|')[0], plan.Split('|')[1]) : (plan, "active");
            var (offerId, offer) = _offers[offerKey];
            var started = now.AddDays(-person.Since);
            DateTimeOffset periodStart, periodEnd;
            var status = "Active";
            if (offer.Recurring)
            {
                periodStart = started;
                while (periodStart.AddMonths(1) <= now)
                {
                    periodStart = periodStart.AddMonths(1);
                }

                periodEnd = periodStart.AddMonths(1);
                if (state is "expired" or "cancelled")
                {
                    periodEnd = now.AddDays(state == "expired" ? -12 : -5);
                    periodStart = periodEnd.AddMonths(-1);
                    status = state == "expired" ? "Expired" : "Cancelled";
                }
            }
            else
            {
                periodStart = started;
                periodEnd = started.AddDays(offer.ValidityDays ?? 30);
            }

            DateOnly? frozenFrom = state == "frozen" ? _today.AddDays(-5) : null;
            DateOnly? frozenUntil = state == "frozen" ? _today.AddDays(16) : null;
            if (frozenFrom is not null)
            {
                periodEnd = periodEnd.AddDays(21); // a freeze moves the end of the paid period
            }

            Guid? trainer = offer.Covers.Contains("SemiPersonal") ? _gymUsers[gym.People.Where(p => p.Role == "Trainer").ElementAt(_random.Next(2)).Email] : null;
            var memberPlan = Id(started);
            _plans[person.Email] = new MemberPlanInfo(memberPlan, offer, started, periodEnd, status, trainer, frozenFrom, frozenUntil);
            var overdue = state == "overdue";
            db.Add("billing.member_plans", new
            {
                Id = memberPlan, GymId = gym.Id, GymUserId = gymUser, PlanId = offerId, Provider = overdue ? "Stripe" : "Manual",
                Status = overdue ? "PastDue" : status, StartedAt = started, CurrentPeriodStart = periodStart, CurrentPeriodEnd = periodEnd,
                PastDueSince = overdue ? now.AddDays(-2) : (DateTimeOffset?)null, CancelAtPeriodEnd = state is "ending" or "cancelled", Price = Mkd(offer.Denars),
                CancelledAt = state == "cancelled" ? periodEnd : (DateTimeOffset?)null,
                CancellationReason = state is "ending" or "cancelled" ? T("Се селам во друг град", "Moving to another city") : null,
                FirstJoiningFee = Mkd(offer.Recurring ? 500 : 0), StripeSubscriptionRef = overdue ? $"sub_demo_{gymUser:N}" : null,
                FrozenFrom = frozenFrom is { } ff ? At(ff, 0) : (DateTimeOffset?)null, FrozenUntil = frozenUntil is { } fu ? At(fu, 0) : (DateTimeOffset?)null,
                TrainerGymUserId = trainer, CreatedAt = started,
            });
            if (frozenFrom is { } from)
            {
                db.Add("billing.membership_freezes", new { Id = Id(now.AddDays(-6)), GymId = gym.Id, MemberPlanId = memberPlan, StartsOn = from, EndsOn = frozenUntil!.Value.AddDays(-1), Reason = T("Патување", "Travelling"), RequestedByGymUserId = gymUser, CreatedAt = now.AddDays(-6) });
            }

            if (trainer is { } t)
            {
                db.Add("billing.trainer_assignments", new { Id = Id(started.AddMinutes(1)), GymId = gym.Id, TrainerGymUserId = t, MemberGymUserId = gymUser, Type = "SemiPersonal", MemberPlanId = memberPlan, StartsAt = started, CreatedAt = started });
            }

            // One cash or bank payment per month at the desk (the joining fee with the first), as manual renewals work.
            var lastPayment = overdue ? periodStart.AddMonths(-1) : periodStart;
            for (var paid = started; paid <= lastPayment && paid <= now; paid = offer.Recurring ? paid.AddMonths(1) : DateTimeOffset.MaxValue)
            {
                if (paid < now.AddDays(-HistoryDays - 40))
                {
                    continue;
                }

                var method = _random.Next(5) == 0 ? "BankTransfer" : "Cash";
                var at = paid.AddMinutes(_random.Next(5, 50));
                Payment(gymUser, memberPlan, "Plan", method, offer.Name, at, offer.Denars, desk);
                if (paid == started && offer.Recurring)
                {
                    Payment(gymUser, memberPlan, "JoiningFee", method, T("Членарина за зачленување", "Joining fee"), at, 500, desk);
                }

                if (!offer.Recurring)
                {
                    break;
                }
            }
        }

        // A payment taken twice by mistake, refunded by the owner (audited).
        var (refundEmail, refundPlan) = _plans.First(p => p.Value.Offer.Recurring && p.Value.Start < now.AddDays(-40));
        var paidAt = now.AddDays(-21);
        var payment = Id(paidAt);
        var refundedAt = paidAt.AddHours(2);
        db.Add("billing.payments", new
        {
            Id = payment, GymId = gym.Id, GymUserId = _gymUsers[refundEmail], MemberPlanId = refundPlan.Id, ReceiptId = Id(paidAt.AddMilliseconds(1)), Kind = "Plan",
            Method = "Cash", Status = "Refunded", RecordedByGymUserId = _gymUsers[desk], Description = refundPlan.Offer.Name, PaidAt = paidAt,
            Amount = Mkd(refundPlan.Offer.Denars), RefundedAmount = Mkd(refundPlan.Offer.Denars), CreatedAt = paidAt,
        });
        var reason = T("Двапати наплатено", "Charged twice");
        db.Add("billing.payment_refunds", new { Id = Id(refundedAt), GymId = gym.Id, PaymentId = payment, Reason = reason, RefundedByGymUserId = _gymUsers[Staff("Owner").Email], RefundedAt = refundedAt, Amount = Mkd(refundPlan.Offer.Denars), CreatedAt = refundedAt });
        Audit("Payment.Refunded", "Payment", payment, Staff("Owner").Email, _gymUsers[refundEmail], refundedAt,
            after: new { amount = Mkd(refundPlan.Offer.Denars), reason }, ownerOnly: true);
    }

    private void Payment(Guid gymUser, Guid memberPlan, string kind, string method, string description, DateTimeOffset at, long denars, string desk)
    {
        var id = Id(at);
        db.Add("billing.payments", new
        {
            Id = id, GymId = gym.Id, GymUserId = gymUser, MemberPlanId = memberPlan, ReceiptId = Id(at.AddMilliseconds(1)), Kind = kind, Method = method,
            Status = "Succeeded", RecordedByGymUserId = _gymUsers[desk], Description = description, PaidAt = at, Amount = Mkd(denars), RefundedAmount = Mkd(0), CreatedAt = at,
        });
        if (kind == "Plan" && at > now.AddDays(-14))
        {
            Audit("Payment.Recorded", "Payment", id, desk, gymUser, at, after: new { amount = Mkd(denars), method, offer = description }, ownerOnly: true);
        }
    }

    private void Audit(string action, string entityType, Guid entityId, string actorEmail, Guid? subject, DateTimeOffset at, object? before = null, object? after = null, bool ownerOnly = false, Guid? location = null) =>
        db.Add("audit.audit_log_entries", new
        {
            Id = Id(at), GymId = gym.Id, LocationId = location ?? _locations[0], ActorUserId = users[actorEmail], ActorGymUserId = _gymUsers[actorEmail],
            SubjectGymUserId = subject, Action = action, EntityType = entityType, EntityId = entityId,
            Before = before is null ? null : new Json(JsonSerializer.Serialize(before, JsonSerializerOptions.Web)),
            After = after is null ? null : new Json(JsonSerializer.Serialize(after, JsonSerializerOptions.Web)),
            OccurredAt = at, OwnerOnly = ownerOnly,
        });

    private void Waivers(DateTimeOffset opened)
    {
        var body = T(
            "Изјавувам дека сум во добра здравствена состојба и вежбам на сопствена одговорност. Ќе ги почитувам упатствата на персоналот и правилата на теретаната.",
            "I confirm that I am in good health and exercise at my own risk. I will follow the staff's instructions and the gym's rules.");
        var template = Id(opened.AddHours(1));
        db.Add("waivers.waiver_templates", new { Id = template, GymId = gym.Id, Version = 1, Title = T("Изјава за одговорност", "Liability waiver"), Body = body, RequiresResign = false, PublishedAt = opened.AddHours(1), IsActive = true, CreatedAt = opened.AddHours(1) });
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        foreach (var person in Members)
        {
            if (person.Plan is null && _waiverMissing.Count == 0)
            {
                _waiverMissing.Add(person.Email); // shows "waiver missing" at the desk
                continue;
            }

            var at = now.AddDays(-person.Since).AddMinutes(-20);
            db.Add("waivers.signed_waivers", new { Id = Id(at), GymId = gym.Id, GymUserId = _gymUsers[person.Email], WaiverTemplateId = template, Version = 1, SignedName = $"{person.FirstName} {person.LastName}", ContentHash = hash, SignedAt = at, IpAddress = "127.0.0.1", CreatedAt = at });
        }
    }

    // ---------- classes ----------
    private List<(DateTimeOffset Start, string Email)> Classes(DateTimeOffset opened)
    {
        var attended = new List<(DateTimeOffset, string)>();
        var spaceNames = gym.Classes.Select(c => c.Space).Distinct().ToList();
        foreach (var name in spaceNames)
        {
            var id = Id(opened.AddMinutes(40 + _spaces.Count));
            _spaces[name] = id;
            db.Add("scheduling.spaces", new { Id = id, GymId = gym.Id, LocationId = _locations[0], Name = name, Capacity = 20, IsActive = true, CreatedAt = opened });
        }

        var classMembers = Members.Where(p => _plans.TryGetValue(p.Email, out var plan) && plan.Offer.Covers.Any(c => c.StartsWith("Class", StringComparison.Ordinal))).ToList();
        var used = new Dictionary<(string Email, int Month), int>();
        foreach (var cls in gym.Classes)
        {
            var type = Id(opened.AddMinutes(60 + Array.IndexOf(gym.Classes, cls)));
            db.Add("scheduling.class_types", new { Id = type, GymId = gym.Id, ServiceId = _services["Class"], cls.Name, cls.Color, DefaultDurationMinutes = cls.Minutes, DefaultCapacity = cls.Capacity, DefaultMinParticipants = cls.Min, IsActive = true, CreatedAt = opened });
            var schedule = Id(opened.AddMinutes(80 + Array.IndexOf(gym.Classes, cls)));
            var trainer = _gymUsers[cls.Trainer];
            db.Add("scheduling.class_schedules", new
            {
                Id = schedule, GymId = gym.Id, LocationId = _locations[0], ClassTypeId = type, SpaceId = _spaces[cls.Space], TrainerGymUserId = trainer, DaysOfWeekMask = cls.DaysMask,
                StartTimeLocal = cls.Start, DurationMinutes = cls.Minutes, cls.Capacity, MinParticipants = cls.Min, ValidFrom = _today.AddDays(-HistoryDays - 30), IsActive = true, CreatedAt = opened,
            });

            for (var day = _today.AddDays(-HistoryDays); day < _today.AddDays(AheadDays); day = day.AddDays(1))
            {
                var bit = 1 << (((int)day.DayOfWeek + 6) % 7); // Monday = 1 … Sunday = 64
                if ((cls.DaysMask & bit) == 0)
                {
                    continue;
                }

                var starts = At(day, cls.Start.Hour, cls.Start.Minute);
                var ends = starts.AddMinutes(cls.Minutes);
                var past = ends <= now;
                var session = Id(starts.AddDays(-28));
                var cancelled = past && _random.Next(40) == 0; // now and then the gym cancels one
                var wanted = cancelled ? 0 : (int)Math.Round(cls.Capacity * (day <= _today.AddDays(6) ? 0.35 + (_random.NextDouble() * 0.5) : 0.1));
                if (!past && day == _today.AddDays(2) && cls == gym.Classes[0])
                {
                    wanted = cls.Capacity; // one full class, with a waitlist
                }

                var rows = new List<object>();
                var people = classMembers.OrderBy(_ => _random.Next()).ToList();
                var month = day.Year * 100 + day.Month;
                foreach (var person in people)
                {
                    if (rows.Count >= wanted)
                    {
                        break;
                    }

                    var plan = _plans[person.Email];
                    var allowance = plan.Offer.Covers.First(c => c.StartsWith("Class", StringComparison.Ordinal)).Split(':');
                    var limit = allowance.Length > 1 ? int.Parse(allowance[1].TrimEnd('t'), System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;
                    if (!plan.CoversDay(starts) || used.GetValueOrDefault((person.Email, month)) >= limit)
                    {
                        continue;
                    }

                    used[(person.Email, month)] = used.GetValueOrDefault((person.Email, month)) + 1;
                    var bookedAt = starts.AddDays(-_random.Next(1, 5)).AddHours(-_random.Next(0, 10));
                    if (bookedAt > now)
                    {
                        bookedAt = now.AddHours(-_random.Next(1, 20));
                    }

                    var booking = Id(bookedAt);
                    var outcome = !past ? "Booked" : _random.Next(100) < 9 ? "NoShow" : "Attended";
                    rows.Add(new
                    {
                        Id = booking, GymId = gym.Id, ClassSessionId = session, GymUserId = _gymUsers[person.Email], MemberPlanId = plan.Id, Status = outcome,
                        BookedAt = bookedAt, AttendedAt = outcome == "Attended" ? starts.AddMinutes(-10) : (DateTimeOffset?)null, CreatedAt = bookedAt,
                    });
                    if (limit != int.MaxValue)
                    {
                        db.Add("billing.entitlement_usages", new { Id = Id(bookedAt.AddMilliseconds(5)), GymId = gym.Id, MemberPlanId = plan.Id, ServiceId = _services["Class"], Delta = -1, ReferenceType = "ClassBooking", ReferenceId = booking, OccurredAt = starts, CreatedAt = bookedAt });
                    }

                    if (outcome == "Attended")
                    {
                        attended.Add((starts, person.Email));
                    }
                }

                db.Add("scheduling.class_sessions", new
                {
                    Id = session, GymId = gym.Id, LocationId = _locations[0], ClassTypeId = type, SpaceId = _spaces[cls.Space], ScheduleId = schedule, TrainerGymUserId = trainer,
                    StartsAt = starts, EndsAt = ends, cls.Capacity, MinParticipants = cls.Min, BookedCount = rows.Count,
                    Status = cancelled ? "Cancelled" : past ? "Completed" : "Scheduled", CancellationReason = cancelled ? T("Тренерот е болен", "The trainer is ill") : null,
                    CancelledAt = cancelled ? starts.AddHours(-6) : (DateTimeOffset?)null, IsEdited = false, RunAnyway = false,
                    MinCheckedAt = past ? starts.AddHours(-3) : (DateTimeOffset?)null, CreatedAt = starts.AddDays(-28),
                });
                foreach (var row in rows)
                {
                    db.Add("scheduling.class_bookings", row);
                }

                if (rows.Count == cls.Capacity && !past)
                {
                    foreach (var waiting in classMembers.Where(p => !rows.Any(r => (Guid)r.GetType().GetProperty("GymUserId")!.GetValue(r)! == _gymUsers[p.Email])).Take(2))
                    {
                        var joined = now.AddHours(-_random.Next(2, 20));
                        db.Add("scheduling.waitlist_entries", new { Id = Id(joined), GymId = gym.Id, ClassSessionId = session, GymUserId = _gymUsers[waiting.Email], JoinedAt = joined, Status = "Waiting", CreatedAt = joined });
                    }
                }
            }
        }

        return attended;
    }

    // ---------- appointments ----------
    private void Appointments()
    {
        var trainers = gym.People.Where(p => p.Role == "Trainer").ToList();
        var specialist = gym.People.FirstOrDefault(p => p.Role == "Specialist");
        foreach (var t in trainers)
        {
            db.Add("scheduling.service_providers", new { ServiceId = _services["PT"], GymUserId = _gymUsers[t.Email], GymId = gym.Id });
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
            {
                db.Add("scheduling.staff_availability", new { Id = Guid.CreateVersion7(), GymId = gym.Id, GymUserId = _gymUsers[t.Email], LocationId = _locations[0], DayOfWeek = day.ToString(), StartTimeLocal = new TimeOnly(7, 0), EndTimeLocal = new TimeOnly(15, 0) });
            }
        }

        if (specialist is not null)
        {
            db.Add("scheduling.service_providers", new { ServiceId = _services["Massage"], GymUserId = _gymUsers[specialist.Email], GymId = gym.Id });
            foreach (var day in new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Saturday })
            {
                db.Add("scheduling.staff_availability", new { Id = Guid.CreateVersion7(), GymId = gym.Id, GymUserId = _gymUsers[specialist.Email], LocationId = _locations[0], DayOfWeek = day.ToString(), StartTimeLocal = new TimeOnly(10, 0), EndTimeLocal = new TimeOnly(18, 0) });
            }
        }

        var hour = 7;
        foreach (var (email, plan) in _plans.Where(p => p.Value.Offer.Covers.Any(c => c.StartsWith("PT", StringComparison.Ordinal) || c.StartsWith("Massage", StringComparison.Ordinal))))
        {
            var massage = plan.Offer.Covers.Any(c => c.StartsWith("Massage", StringComparison.Ordinal));
            var provider = massage ? specialist! : trainers[hour % trainers.Count];
            var service = _services[massage ? "Massage" : "PT"];
            var member = _gymUsers[email];
            var weekday = massage ? DayOfWeek.Thursday : DayOfWeek.Tuesday;
            var first = DateOnly.FromDateTime(plan.Start.DateTime).AddDays(2);
            while (first.DayOfWeek != weekday)
            {
                first = first.AddDays(1);
            }

            var startHour = massage ? 10 + hour % 6 : hour;
            hour++;
            var weeks = massage ? 5 : 12;
            Guid? series = null;
            if (!massage && email == _plans.Keys.First(k => _plans[k].Offer.Covers.Any(c => c.StartsWith("PT", StringComparison.Ordinal))))
            {
                series = Id(plan.Start.AddHours(1));
                db.Add("scheduling.appointment_series", new { Id = series, GymId = gym.Id, ServiceId = service, ProviderGymUserId = _gymUsers[provider.Email], MemberGymUserId = member, Requested = weeks, CreatedAt = plan.Start.AddHours(1) });
            }

            for (var week = 0; week < weeks; week++)
            {
                var day = first.AddDays(7 * week);
                var starts = At(day, startHour);
                if (starts >= plan.End)
                {
                    break;
                }

                var past = starts.AddHours(1) <= now;
                var requested = starts.AddDays(-5);
                var status = past ? (_random.Next(15) == 0 ? "NoShow" : "Completed") : week == weeks - 1 && !massage && series is null ? "Requested" : "Confirmed";
                var appointment = Id(requested < now ? requested : now.AddMinutes(-week));
                db.Add("scheduling.appointments", new
                {
                    Id = appointment, GymId = gym.Id, LocationId = _locations[0], ServiceId = service, ProviderGymUserId = _gymUsers[provider.Email], MemberGymUserId = member,
                    MemberPlanId = plan.Id, StartsAt = starts, EndsAt = starts.AddHours(1), Status = status, RequestedAt = requested,
                    RespondBy = status == "Requested" ? starts.AddHours(-2) : (DateTimeOffset?)null, DecidedAt = status == "Requested" ? (DateTimeOffset?)null : requested.AddHours(3),
                    SeriesId = series, CreatedAt = requested,
                });
                db.Add("billing.entitlement_usages", new { Id = Id(requested.AddMilliseconds(7)), GymId = gym.Id, MemberPlanId = plan.Id, ServiceId = service, Delta = -1, ReferenceType = "Appointment", ReferenceId = appointment, OccurredAt = starts, CreatedAt = requested });
                if (week == 0 && !massage)
                {
                    db.Add("billing.trainer_assignments", new { Id = Id(requested.AddHours(3)), GymId = gym.Id, TrainerGymUserId = _gymUsers[provider.Email], MemberGymUserId = member, Type = "Personal", StartsAt = requested.AddHours(3), CreatedAt = requested.AddHours(3) });
                }
            }
        }
    }

    // ---------- sauna ----------
    private void Sauna()
    {
        if (!gym.Sauna)
        {
            return;
        }

        var space = Id(now.AddDays(-HistoryDays - 100));
        db.Add("scheduling.spaces", new { Id = space, GymId = gym.Id, LocationId = _locations[0], Name = T("Сауна", "Sauna"), Capacity = 4, ServiceId = _services["Sauna"], SlotMinutes = 30, SlotCapacity = 4, IsActive = true, CreatedAt = now.AddDays(-HistoryDays - 100) });
        var saunaUsers = _plans.Where(p => p.Value.Offer.Covers.Any(c => c.StartsWith("Sauna", StringComparison.Ordinal))).ToList();
        for (var day = _today.AddDays(-45); day <= _today.AddDays(3); day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || _random.Next(3) != 0)
            {
                continue;
            }

            var starts = At(day, 19, _random.Next(2) * 30);
            var guests = saunaUsers.Where(u => u.Value.CoversDay(starts)).OrderBy(_ => _random.Next()).Take(_random.Next(1, 4)).ToList();
            if (guests.Count == 0)
            {
                continue;
            }

            var slot = Id(starts.AddDays(-2));
            db.Add("scheduling.facility_slots", new { Id = slot, GymId = gym.Id, SpaceId = space, StartsAt = starts, EndsAt = starts.AddMinutes(30), Capacity = 4, BookedCount = guests.Count, CreatedAt = starts.AddDays(-2) });
            foreach (var (email, plan) in guests)
            {
                var booked = starts.AddHours(-_random.Next(3, 30));
                if (booked > now)
                {
                    booked = now.AddMinutes(-_random.Next(10, 300));
                }

                var booking = Id(booked);
                db.Add("scheduling.facility_bookings", new { Id = booking, GymId = gym.Id, SpaceId = space, SlotId = slot, GymUserId = _gymUsers[email], MemberPlanId = plan.Id, StartsAt = starts, EndsAt = starts.AddMinutes(30), Status = starts < now ? "Attended" : "Booked", BookedAt = booked, CreatedAt = booked });
                db.Add("billing.entitlement_usages", new { Id = Id(booked.AddMilliseconds(9)), GymId = gym.Id, MemberPlanId = plan.Id, ServiceId = _services["Sauna"], Delta = -1, ReferenceType = "FacilityBooking", ReferenceId = booking, OccurredAt = starts, CreatedAt = booked });
            }
        }
    }

    // ---------- check-ins ----------
    private void CheckIns(List<(DateTimeOffset Start, string Email)> classVisits)
    {
        var desk = _gymUsers[Staff("FrontDesk").Email];
        foreach (var (start, email) in classVisits)
        {
            _arrivals[(email, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime))] = start.AddMinutes(-_random.Next(8, 25));
        }

        // Busy hours: early morning and after work, quiet midday (the heatmap).
        int[] weights = [0, 0, 0, 0, 0, 0, 3, 7, 6, 3, 2, 2, 2, 2, 2, 3, 5, 8, 9, 8, 5, 2, 1, 0];
        var hours = weights.SelectMany((w, h) => Enumerable.Repeat(h, w)).ToArray();
        foreach (var person in Members)
        {
            var habit = 0.25 + _random.NextDouble() * 0.35; // visits on about 2–4 days a week
            for (var day = _today.AddDays(-HistoryDays); day <= _today; day = day.AddDays(1))
            {
                if (_arrivals.ContainsKey((person.Email, day)) || _random.NextDouble() > habit)
                {
                    continue;
                }

                var (open, close) = Hours(day.DayOfWeek);
                var hour = hours[_random.Next(hours.Length)];
                if (hour < open.Hour || hour >= close.Hour - 1)
                {
                    continue;
                }

                _arrivals[(person.Email, day)] = At(day, hour, _random.Next(60));
            }

            // A few people in the gym right now, so occupancy and "in the gym" lists aren't empty.
            if (_random.Next(4) == 0 && _plans.TryGetValue(person.Email, out var current) && current.CoversDay(now))
            {
                _arrivals[(person.Email, _today)] = now.AddMinutes(-_random.Next(5, 70));
            }
        }

        foreach (var ((email, _), at) in _arrivals.OrderBy(a => a.Value))
        {
            if (at > now)
            {
                continue;
            }

            var gymUser = _gymUsers[email];
            _plans.TryGetValue(email, out var plan);
            var allowed = plan is not null && plan.CoversDay(at) && !_waiverMissing.Contains(email);
            if (!allowed && _random.Next(6) != 0)
            {
                continue; // most people without a running plan stay home; a few try and are turned away
            }

            db.Add("checkin.check_ins", new
            {
                Id = Id(at), GymId = gym.Id, LocationId = _homes[email], GymUserId = gymUser, ServiceId = _accessService, CheckedInAt = at,
                Method = _random.Next(10) == 0 ? "Manual" : "QrFrontDesk", Result = allowed ? "Allowed" : "Denied",
                DenialReason = allowed ? null : _waiverMissing.Contains(email) ? "WaiverNotSigned" : "NoActiveMembership",
                MemberPlanId = allowed ? plan!.Id : (Guid?)null, IsReentry = false, InGracePeriod = false, ScannedByGymUserId = desk, CreatedAt = at,
            });
        }

        foreach (var person in Members)
        {
            db.Add("checkin.checkin_credentials", new { GymUserId = _gymUsers[person.Email], GymId = gym.Id, CredentialVersion = 1, LastUsedWindow = 0L });
        }
    }

    // ---------- staff hours ----------
    private void TimeClock()
    {
        foreach (var person in gym.People.Where(p => p.Role is "FrontDesk" or "Trainer"))
        {
            for (var day = _today.AddDays(-30); day <= _today; day = day.AddDays(1))
            {
                if (day.DayOfWeek is DayOfWeek.Sunday || (person.Role == "Trainer" && day.DayOfWeek is DayOfWeek.Saturday))
                {
                    continue;
                }

                var clockIn = At(day, person.Role == "FrontDesk" ? 6 : 7, _random.Next(45, 60)).AddMinutes(-60 + _random.Next(0, 15));
                if (clockIn > now)
                {
                    continue;
                }

                var clockOut = clockIn.AddHours(8).AddMinutes(_random.Next(-10, 25));
                var open = day == _today && clockOut > now;
                db.Add("checkin.time_clock_entries", new { Id = Id(clockIn), GymId = gym.Id, LocationId = _locations[0], GymUserId = _gymUsers[person.Email], ClockInAt = clockIn, ClockOutAt = open ? (DateTimeOffset?)null : clockOut, Method = "QrFrontDesk", CreatedAt = clockIn });
            }
        }
    }

    // ---------- point of sale ----------
    private void Sales()
    {
        var deskEmail = Staff("FrontDesk").Email;
        var desk = _gymUsers[deskEmail];
        var start = now.AddDays(-HistoryDays - 5);
        var drinks = Id(start);
        var food = Id(start.AddSeconds(1));
        db.Add("sales.product_categories", new { Id = drinks, GymId = gym.Id, Name = T("Пијалаци", "Drinks"), IsActive = true, CreatedAt = start });
        db.Add("sales.product_categories", new { Id = food, GymId = gym.Id, Name = T("Додатоци", "Supplements"), IsActive = true, CreatedAt = start });
        (Guid Id, string Name, long Price, bool Stock, int Low, int Weight)[] products =
        [
            (Id(start.AddSeconds(2)), T("Вода 0,5 l", "Water 0.5 l"), 60, true, 10, 10),
            (Id(start.AddSeconds(3)), T("Изотоничен пијалак", "Sports drink"), 120, true, 6, 5),
            (Id(start.AddSeconds(4)), T("Протеинско чоколадо", "Protein bar"), 150, true, 8, 6),
            (Id(start.AddSeconds(5)), T("Протеински шејк", "Protein shake"), 220, true, 6, 4),
            (Id(start.AddSeconds(6)), T("Изнајмување пешкир", "Towel rental"), 100, false, 0, 4),
        ];
        var stock = products.ToDictionary(p => p.Id, _ => 0);
        foreach (var (id, name, price, track, low, _) in products)
        {
            db.Add("sales.products", new { Id = id, GymId = gym.Id, CategoryId = name.Contains("ијалак", StringComparison.Ordinal) || name.Contains("Вода", StringComparison.Ordinal) || name.Contains("drink", StringComparison.OrdinalIgnoreCase) || name.Contains("Water", StringComparison.Ordinal) ? drinks : food, Name = name, TrackStock = track, LowStockThreshold = track ? low : (int?)null, IsActive = true, Price = Mkd(price), CreatedAt = start });
        }

        var picks = products.SelectMany(p => Enumerable.Repeat(p, p.Weight)).ToArray();
        for (var day = _today.AddDays(-HistoryDays); day <= _today; day = day.AddDays(1))
        {
            // Deliveries on Mondays.
            if (day.DayOfWeek == DayOfWeek.Monday || day == _today.AddDays(-HistoryDays))
            {
                foreach (var p in products.Where(p => p.Stock))
                {
                    var amount = Math.Max(0, (p.Id == products[3].Id ? 20 : 40) - stock[p.Id]);
                    if (amount == 0 || (p.Id == products[3].Id && day > _today.AddDays(-10)))
                    {
                        continue; // shakes ran low this week: a low-stock notice
                    }

                    var at = At(day, 8, 30);
                    if (at > now)
                    {
                        continue;
                    }

                    stock[p.Id] += amount;
                    db.Add("sales.stock_movements", new { Id = Id(at), GymId = gym.Id, ProductId = p.Id, LocationId = _locations[0], Delta = amount, Reason = "Delivery", CreatedByGymUserId = desk, CreatedAt = at });
                }
            }

            var opened = At(day, 6, 55);
            if (opened > now)
            {
                break;
            }

            var drawer = Id(opened);
            var cash = 0L;
            var sales = new List<(string Table, object Row)>();
            var count = _random.Next(3, 9);
            for (var i = 0; i < count; i++)
            {
                var at = At(day, _random.Next(7, 22), _random.Next(60));
                if (at > now)
                {
                    continue;
                }

                var product = picks[_random.Next(picks.Length)];
                var quantity = product.Price < 100 && _random.Next(3) == 0 ? 2 : 1;
                if (product.Stock && stock[product.Id] < quantity)
                {
                    continue;
                }

                var method = _random.Next(5) == 0 ? "Card" : "Cash";
                var buyer = _random.Next(3) == 0 ? (Guid?)null : _gymUsers[Members.ElementAt(_random.Next(Members.Count())).Email];
                var sale = Id(at);
                var total = product.Price * quantity;
                if (method == "Cash")
                {
                    cash += total * 100;
                }

                sales.Add(("sales.sales", new { Id = sale, GymId = gym.Id, LocationId = _locations[0], GymUserId = buyer, SoldByGymUserId = desk, CashDrawerSessionId = method == "Cash" ? drawer : (Guid?)null, Method = method, Status = "Completed", Total = Mkd(total), CreatedAt = at }));
                sales.Add(("sales.sale_lines", new { Id = Id(at.AddMilliseconds(1)), GymId = gym.Id, SaleId = sale, ProductId = product.Id, ProductName = product.Name, Quantity = quantity, UnitPrice = Mkd(product.Price), LineTotal = Mkd(total), CreatedAt = at }));
                if (product.Stock)
                {
                    stock[product.Id] -= quantity;
                    sales.Add(("sales.stock_movements", new { Id = Id(at.AddMilliseconds(2)), GymId = gym.Id, ProductId = product.Id, LocationId = _locations[0], Delta = -quantity, Reason = "Sale", SaleId = sale, CreatedByGymUserId = desk, CreatedAt = at }));
                }
            }

            var isToday = day == _today;
            var expected = 200000L + cash;
            var counted = expected + (_random.Next(12) == 0 ? -_random.Next(1, 5) * 1000 : 0);
            db.Add("sales.cash_drawer_sessions", new
            {
                Id = drawer, GymId = gym.Id, LocationId = _locations[0], OpenedByGymUserId = desk, OpenedAt = opened,
                ClosedByGymUserId = isToday ? (Guid?)null : desk, ClosedAt = isToday ? (DateTimeOffset?)null : At(day, 22, 5),
                OpeningCash = Mkd(2000), ExpectedCash = new Money(isToday ? 0 : expected, "MKD"), CountedCash = new Money(isToday ? 0 : counted, "MKD"),
                Difference = new Money(isToday ? 0 : counted - expected, "MKD"), Notes = counted != expected && !isToday ? T("Кусок кусур", "Short on change") : null, CreatedAt = opened,
            });
            foreach (var (table, row) in sales.OrderBy(r => r.Table == "sales.sales" ? 0 : 1))
            {
                db.Add(table, row); // sales before their lines and movements
            }
        }
    }

    // ---------- workouts ----------
    private void Training()
    {
        (string Mk, string En, int StartKg, int Step)[] lifts =
        [
            ("Бенч прес", "Bench press", 50, 2), ("Чучњеви", "Squat", 60, 3), ("Мртво кревање", "Deadlift", 70, 3),
            ("Влечење на скрипец", "Lat pulldown", 40, 2), ("Машина за дипс (трицепс)", "Dips machine (triceps)", 20, 1), ("Потисок над глава", "Shoulder press", 25, 1),
        ];
        foreach (var person in Members.Where(p => _plans.ContainsKey(p.Email)).Take(10))
        {
            var user = users[person.Email];
            var plan = _plans[person.Email];
            var exercises = lifts.Select((l, i) => (Lift: l, Id: Id(plan.Start.AddMinutes(i)))).ToList();
            foreach (var (lift, id) in exercises)
            {
                var name = person.Language == "mk" ? lift.Mk : lift.En;
                db.Add("training.exercises", new { Id = id, UserId = user, Name = name, NameKey = name.ToLowerInvariant(), CreatedByUserId = user, CreatedAt = plan.Start });
            }

            var session = 0;
            foreach (var ((_, day), arrived) in _arrivals.Where(a => a.Key.Email == person.Email && a.Value <= now).OrderBy(a => a.Value))
            {
                if (day < _today.AddDays(-60) || _random.Next(3) == 0)
                {
                    continue;
                }

                session++;
                var withTrainer = plan.Trainer is not null && _random.Next(2) == 0;
                var trainerEmail = withTrainer ? gym.People.First(p => _gymUsers[p.Email] == plan.Trainer).Email : null;
                var started = arrived.AddMinutes(5);
                var finished = started.AddMinutes(55);
                var workout = Id(started);
                db.Add("training.workouts", new
                {
                    Id = workout, UserId = user, TenantGymId = gym.Id, TrainingMode = withTrainer ? "SemiPersonal" : "Solo", TrainerGymUserId = withTrainer ? plan.Trainer : null,
                    LoggedByUserId = withTrainer ? users[trainerEmail!] : user, Date = day, StartedAt = started, FinishedAt = finished > now ? (DateTimeOffset?)null : finished, CreatedAt = started,
                });
                var today = exercises.Where((_, i) => (i + session) % 2 == 0).Take(3).ToList();
                for (var order = 0; order < today.Count; order++)
                {
                    var (lift, exercise) = today[order];
                    var item = Id(started.AddMinutes(order * 15));
                    db.Add("training.workout_exercises", new { Id = item, WorkoutId = workout, ExerciseId = exercise, Order = order + 1, AddedByUserId = user, CreatedAt = started.AddMinutes(order * 15) });
                    var kg = lift.StartKg + lift.Step * (session / 3);
                    for (var set = 1; set <= 3; set++)
                    {
                        var logger = withTrainer && set == 1 ? users[trainerEmail!] : user;
                        db.Add("training.workout_sets", new { Id = Id(started.AddMinutes(order * 15 + set * 3)), WorkoutExerciseId = item, SetNumber = set, Reps = set == 3 ? 6 : 8, WeightGrams = (kg + (set == 3 ? lift.Step : 0)) * 1000, LoggedByUserId = logger, CreatedAt = started.AddMinutes(order * 15 + set * 3) });
                    }
                }
            }

            if (_random.Next(2) == 0)
            {
                var weight = 70_000 + _random.Next(0, 25_000);
                for (var week = 9; week >= 0; week--)
                {
                    var date = _today.AddDays(-7 * week);
                    db.Add("training.body_measurements", new { Id = Id(At(date, 7)), UserId = user, Date = date, WeightGrams = weight - (9 - week) * 300 + _random.Next(-200, 200), CreatedAt = At(date, 7) });
                }
            }
        }
    }

    // ---------- messages and announcements ----------
    private void Messages()
    {
        var desk = Staff("FrontDesk");
        var trainer = gym.People.First(p => p.Role == "Trainer");
        var members = Members.Where(p => _plans.ContainsKey(p.Email)).Take(3).ToList();
        (DemoPerson Member, DemoPerson? Staff, (bool FromMember, string Mk, string En)[] Lines)[] threads =
        [
            (members[0], null, [(true, "Дали сауната работи вечерва?", "Is the sauna open tonight?"), (false, "Да, до 22:00. Резервирајте термин во апликацијата.", "Yes, until 22:00. Book a slot in the app."), (true, "Одлично, благодарам!", "Great, thanks!")]),
            (members[1], trainer, [(true, "Може ли утре наместо во 7 да дојдам во 8?", "Could I come at 8 tomorrow instead of 7?"), (false, "Може, те чекам во 8.", "Sure, see you at 8.")]),
            (members[2], null, [(true, "Ја заборавив картичката, може ли да платам месечината утре?", "I forgot my card, can I pay the monthly fee tomorrow?")]),
        ];
        var start = now.AddDays(-2);
        foreach (var (member, staff, lines) in threads)
        {
            var conversation = Id(start);
            var last = start.AddMinutes(lines.Length * 7);
            db.Add("messaging.conversations", new
            {
                Id = conversation, GymId = gym.Id, Type = staff is null ? "MemberGym" : "MemberStaff", MemberGymUserId = _gymUsers[member.Email],
                StaffGymUserId = staff is null ? (Guid?)null : _gymUsers[staff.Email], MemberLastReadAt = last,
                StaffLastReadAt = lines[^1].FromMember ? start : last, LastMessageAt = last, LastMessagePreview = gym.Language == "mk" ? lines[^1].Mk : lines[^1].En, CreatedAt = start,
            });
            for (var i = 0; i < lines.Length; i++)
            {
                var at = start.AddMinutes((i + 1) * 7);
                var sender = lines[i].FromMember ? member : staff ?? desk;
                db.Add("messaging.messages", new { Id = Id(at), GymId = gym.Id, ConversationId = conversation, SenderGymUserId = _gymUsers[sender.Email], SenderUserId = users[sender.Email], lines[i].FromMember, Body = gym.Language == "mk" ? lines[i].Mk : lines[i].En, CreatedAt = at });
            }

            start = start.AddHours(9);
        }
    }

    private void Announcement()
    {
        var at = now.AddDays(-6);
        var owner = Staff("Owner");
        var recipients = Members.Where(p => _plans.TryGetValue(p.Email, out var plan) && plan.CoversDay(at)).ToList();
        var announcement = Id(at);
        var (titleMk, bodyMk) = ("Работно време за празниците", "На 31 декември работиме до 16:00, а на 1 јануари сме затворени. Среќни празници!");
        var (titleEn, bodyEn) = ("Holiday opening hours", "On 31 December we're open until 16:00 and on 1 January we're closed. Happy holidays!");
        db.Add("notifications.announcements", new
        {
            Id = announcement, TenantGymId = gym.Id, TitleMk = titleMk, BodyMk = bodyMk, TitleEn = titleEn, BodyEn = bodyEn,
            AudienceFilter = new Json("{\"roles\":[\"Member\"],\"statuses\":[\"Active\"]}"), SendEmail = false, ScheduledFor = at, SentAt = at,
            RecipientCount = recipients.Count, CreatedByGymUserId = _gymUsers[owner.Email], CreatedAt = at,
        });
        foreach (var person in recipients)
        {
            db.Add("notifications.announcement_recipients", new { AnnouncementId = announcement, GymUserId = _gymUsers[person.Email], TenantGymId = gym.Id, CreatedAt = at });
            var mk = person.Language == "mk";
            db.Add("notifications.notifications", new
            {
                Id = Id(at.AddMilliseconds(recipients.IndexOf(person))), UserId = users[person.Email], TenantGymId = gym.Id, Type = "announcement", Category = "Announcements",
                Title = mk ? titleMk : titleEn, Body = mk ? bodyMk : bodyEn, DedupeKey = $"announcement:{announcement}:{users[person.Email]}",
                ReadAt = _random.Next(2) == 0 ? at.AddHours(3) : (DateTimeOffset?)null, CreatedAt = at,
            });
        }

        db.Add("notifications.saved_audiences", new { Id = Id(at.AddMinutes(-5)), TenantGymId = gym.Id, Name = T("Активни членови", "Active members"), AudienceFilter = new Json("{\"roles\":[\"Member\"],\"statuses\":[\"Active\"]}"), CreatedAt = at.AddMinutes(-5) });
    }
}
