using System.Collections.Frozen;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.SharedKernel.Authorization;

/// <summary>
/// What someone may do at a gym, as named permissions (#25). Endpoints ask for a permission, never for a role:
/// <c>.RequirePermission(Permissions.LocationsManage)</c>, not <c>if (role == Owner)</c>. Who has which permission is
/// decided in one place (<see cref="RolePermissions"/>), following the roles column of docs/api-design.md, so changing
/// what Managers may do is a one-line change with a test, not a hunt through handlers.
/// Names are "Area.Action"; new features add their permissions here.
/// </summary>
public static class Permissions
{
    public const string GymRead = "Gym.Read";
    public const string GymEdit = "Gym.Edit";
    public const string OnboardingRead = "Onboarding.Read";
    public const string BrandingEdit = "Branding.Edit";
    public const string SettingsManage = "Settings.Manage";

    public const string LocationsRead = "Locations.Read";
    public const string LocationsManage = "Locations.Manage";

    /// <summary>Location-scoped: Managers only at their own locations.</summary>
    public const string LocationHoursEdit = "LocationHours.Edit";

    public const string MembersRead = "Members.Read";
    public const string MembersEdit = "Members.Edit";

    public const string StaffRead = "Staff.Read";
    public const string StaffInvite = "Staff.Invite";

    /// <summary>Removing someone from the staff (Managers only FrontDesk / Trainer / Specialist at their locations).</summary>
    public const string StaffRemove = "Staff.Remove";

    /// <summary>Changing someone's roles and locations: Owner only, so a Manager can't promote themselves.</summary>
    public const string StaffAssignRoles = "Staff.AssignRoles";

    /// <summary>Staff details such as a trainer's limit of semi-personal members (#37): Owners and Managers.</summary>
    public const string StaffEditProfile = "Staff.EditProfile";

    /// <summary>Services and offers: every staff member sees them; Owners and Managers change them.</summary>
    public const string CatalogRead = "Catalog.Read";
    public const string CatalogManage = "Catalog.Manage";

    /// <summary>A person's own plans and what's left of them (members included).</summary>
    public const string OwnPlansRead = "OwnPlans.Read";

    /// <summary>Buy an offer for oneself by card (#35): anyone who is a member at the gym.</summary>
    public const string PlansPurchase = "Plans.Purchase";

    /// <summary>Writing and publishing the gym's waiver: Owner only (it's a legal document of the business).</summary>
    public const string WaiverManage = "Waiver.Manage";

    /// <summary>Reading the current waiver and signing it (everyone at the gym, members included).</summary>
    public const string WaiverSign = "Waiver.Sign";

    /// <summary>A person's own rotating QR code at this gym (members and staff).</summary>
    public const string OwnCheckInCode = "CheckIn.OwnCode";

    public const string CheckInsScan = "CheckIns.Scan";

    /// <summary>Register, re-pair and revoke kiosks (at the person's own locations for Managers).</summary>
    public const string KiosksManage = "Kiosks.Manage";
    public const string PaymentsRecord = "Payments.Record";
    public const string PaymentsRefund = "Payments.Refund";

    /// <summary>Letting a member cancel before their minimum commitment ends (#36): Owners and Managers.</summary>
    public const string CommitmentOverride = "Commitment.Override";
    public const string TrainersReassign = "Trainers.Reassign";
    public const string TimeClockManage = "TimeClock.Manage";

    /// <summary>The gym's LiftArena subscription and payouts: Owner only (CLAUDE.md, Manager role).</summary>
    public const string BillingManage = "Billing.Manage";

    /// <summary>Spaces, class types and (later) the schedule: everyone at the gym, members included, reads them.</summary>
    public const string ScheduleRead = "Schedule.Read";

    /// <summary>Changing spaces and class types (#120): Owners and Managers (spaces only at a Manager's own locations).</summary>
    public const string ScheduleManage = "Schedule.Manage";

    /// <summary>Booking and cancelling one's own classes, and seeing one's bookings (#123): everyone at the gym.</summary>
    public const string BookingsOwn = "Bookings.Own";

    /// <summary>Who booked a class, and cancelling someone's booking (#123): the desk, Managers, Owners.</summary>
    public const string BookingsManage = "Bookings.Manage";

    /// <summary>
    /// Reading the audit log (#182): Owners everything, Managers their locations' entries (filtered in the endpoint).
    /// </summary>
    public const string AuditRead = "Audit.Read";

    /// <summary>
    /// Logging workouts for one's assigned members (#183). Trainers in practice: the assignment is checked per request, so
    /// an Owner or Manager gets in only for members assigned to them as a trainer.
    /// </summary>
    public const string WorkoutsLog = "Workouts.Log";

    /// <summary>Messaging (#185): everyone writes in their own conversations (who to whom is checked per request).</summary>
    public const string MessagesUse = "Messages.Use";

    /// <summary>Answering the gym's shared inbox: the desk, Managers, Owners.</summary>
    public const string InboxAnswer = "Inbox.Answer";

    /// <summary>Reading conversations someone reported: Owners and Managers.</summary>
    public const string MessagesModerate = "Messages.Moderate";

    /// <summary>Targeted announcements (#187): Owners and Managers.</summary>
    public const string AnnouncementsSend = "Announcements.Send";

    /// <summary>Point of sale (#50–#52): the desk sells, sees products and stock, records deliveries and runs the cash drawer.</summary>
    public const string SalesUse = "Sales.Use";

    /// <summary>Products, prices, damaged items, stock corrections and sale refunds: Owners and Managers.</summary>
    public const string ProductsManage = "Products.Manage";

    /// <summary>Owner analytics (#189): Owners and Managers; the plan decides basic or full.</summary>
    public const string AnalyticsRead = "Analytics.Read";
}

public static class RolePermissions
{
    private static readonly GymRole[] Staff = [GymRole.Owner, GymRole.Manager, GymRole.FrontDesk, GymRole.Trainer, GymRole.Specialist];
    private static readonly GymRole[] OwnerOnly = [GymRole.Owner];
    private static readonly GymRole[] Everyone = Enum.GetValues<GymRole>();
    private static readonly GymRole[] Management = [GymRole.Owner, GymRole.Manager];
    private static readonly GymRole[] Desk = [GymRole.Owner, GymRole.Manager, GymRole.FrontDesk];

    /// <summary>Permission → roles that have it. Members have no gym permissions yet (their own data is checked by owner).</summary>
    private static readonly FrozenDictionary<string, GymRole[]> RolesByPermission = new Dictionary<string, GymRole[]>
    {
        [Permissions.GymRead] = Staff,
        [Permissions.GymEdit] = OwnerOnly,
        [Permissions.OnboardingRead] = OwnerOnly,
        [Permissions.BrandingEdit] = OwnerOnly,
        [Permissions.SettingsManage] = Management,
        [Permissions.LocationsRead] = Staff,
        [Permissions.LocationsManage] = OwnerOnly,
        [Permissions.LocationHoursEdit] = Management,
        [Permissions.MembersRead] = Desk,
        [Permissions.MembersEdit] = Management,
        [Permissions.StaffRead] = Management,
        [Permissions.StaffInvite] = Management,
        [Permissions.StaffRemove] = Management,
        [Permissions.StaffAssignRoles] = OwnerOnly,
        [Permissions.StaffEditProfile] = Management,
        [Permissions.CatalogRead] = Staff,
        [Permissions.CatalogManage] = Management,
        [Permissions.OwnPlansRead] = Everyone,
        [Permissions.PlansPurchase] = Everyone,
        [Permissions.WaiverManage] = OwnerOnly,
        [Permissions.WaiverSign] = Everyone,
        [Permissions.OwnCheckInCode] = Everyone,
        [Permissions.CheckInsScan] = Desk,
        [Permissions.KiosksManage] = Management,
        [Permissions.PaymentsRecord] = Desk,
        [Permissions.PaymentsRefund] = Management,
        [Permissions.CommitmentOverride] = Management,
        [Permissions.TrainersReassign] = Management,
        [Permissions.TimeClockManage] = Management,
        [Permissions.BillingManage] = OwnerOnly,
        [Permissions.ScheduleRead] = Everyone,
        [Permissions.ScheduleManage] = Management,
        [Permissions.BookingsOwn] = Everyone,
        [Permissions.BookingsManage] = Desk,
        [Permissions.AuditRead] = Management,
        [Permissions.WorkoutsLog] = [GymRole.Owner, GymRole.Manager, GymRole.Trainer],
        [Permissions.MessagesUse] = Everyone,
        [Permissions.InboxAnswer] = Desk,
        [Permissions.MessagesModerate] = Management,
        [Permissions.AnnouncementsSend] = Management,
        [Permissions.SalesUse] = Desk,
        [Permissions.ProductsManage] = Management,
        [Permissions.AnalyticsRead] = Management,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every permission name (for tests and documentation).</summary>
    public static IReadOnlyCollection<string> All => RolesByPermission.Keys;

    public static bool Has(IEnumerable<GymRole> roles, string permission) =>
        RolesByPermission.TryGetValue(permission, out var allowed) && roles.Any(allowed.Contains);

    /// <summary>All permissions of someone with these roles (several roles add up), sorted.</summary>
    public static IReadOnlyList<string> For(IEnumerable<GymRole> roles)
    {
        var set = roles.ToHashSet();
        return [.. RolesByPermission.Where(p => p.Value.Any(set.Contains)).Select(p => p.Key).Order(StringComparer.Ordinal)];
    }
}

/// <summary>ASP.NET authorization policies (for things outside a gym, decided by the login token alone).</summary>
public static class AuthorizationPolicies
{
    /// <summary>LiftArena's own staff: the /admin routes. A flag on the user, carried in the JWT as "platform_admin".</summary>
    public const string PlatformAdmin = "PlatformAdmin";

    public const string PlatformAdminClaim = "platform_admin";
}
