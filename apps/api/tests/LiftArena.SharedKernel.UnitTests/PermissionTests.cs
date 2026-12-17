using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.SharedKernel.UnitTests;

/// <summary>#25: the role → permission map, checked against the rules in CLAUDE.md and docs/api-design.md.</summary>
public class PermissionTests
{
    private static readonly string[] OwnerOnly =
        [Permissions.GymEdit, Permissions.OnboardingRead, Permissions.BrandingEdit, Permissions.LocationsManage, Permissions.StaffAssignRoles, Permissions.BillingManage, Permissions.WaiverManage];

    [Fact]
    public void Owner_can_do_everything()
    {
        RolePermissions.For([GymRole.Owner]).ShouldBe(RolePermissions.All.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void Manager_can_do_everything_except_the_owner_only_permissions()
    {
        var manager = RolePermissions.For([GymRole.Manager]);

        manager.ShouldNotContain(p => OwnerOnly.Contains(p));
        RolePermissions.All.Except(OwnerOnly).ShouldAllBe(p => manager.Contains(p));
    }

    [Fact]
    public void Front_desk_handles_the_desk_but_not_money_back_or_staff()
    {
        var desk = RolePermissions.For([GymRole.FrontDesk]);

        desk.ShouldContain(Permissions.CheckInsScan);
        desk.ShouldContain(Permissions.PaymentsRecord);
        desk.ShouldContain(Permissions.MembersRead);
        desk.ShouldNotContain(Permissions.PaymentsRefund);
        desk.ShouldNotContain(Permissions.StaffInvite);
        desk.ShouldNotContain(Permissions.SettingsManage);
    }

    [Theory]
    [InlineData(GymRole.Trainer)]
    [InlineData(GymRole.Specialist)]
    public void Trainers_and_specialists_only_read_the_gym_its_locations_catalog_and_schedule(GymRole role)
    {
        List<string> expected = [Permissions.BookingsOwn, Permissions.CatalogRead, Permissions.OwnCheckInCode, Permissions.GymRead, Permissions.LocationsRead, Permissions.MessagesUse, Permissions.OwnPlansRead, Permissions.PlansPurchase, Permissions.ScheduleRead, Permissions.WaiverSign];
        if (role == GymRole.Trainer)
        {
            expected.Add(Permissions.WorkoutsLog); // logging for their assigned members (#183)
        }

        RolePermissions.For([role]).ShouldBe(expected);
    }

    [Fact]
    public void Members_read_and_buy_their_own_plans_get_their_own_code_and_see_the_schedule()
    {
        RolePermissions.For([GymRole.Member]).ShouldBe([Permissions.BookingsOwn, Permissions.OwnCheckInCode, Permissions.MessagesUse, Permissions.OwnPlansRead, Permissions.PlansPurchase, Permissions.ScheduleRead, Permissions.WaiverSign]);
    }

    [Fact]
    public void Several_roles_add_up()
    {
        var trainerAndDesk = RolePermissions.For([GymRole.Trainer, GymRole.FrontDesk]);

        trainerAndDesk.ShouldContain(Permissions.CheckInsScan);
        trainerAndDesk.ShouldContain(Permissions.LocationsRead);
    }

    [Fact]
    public void Unknown_permissions_are_never_granted()
    {
        RolePermissions.Has([GymRole.Owner], "Made.Up").ShouldBeFalse();
    }

    [Fact]
    public void Owners_act_at_every_location_other_staff_only_at_their_own()
    {
        var centar = Guid.CreateVersion7();
        var aerodrom = Guid.CreateVersion7();
        var owner = new TenantContext();
        owner.Resolve(Guid.CreateVersion7(), Guid.CreateVersion7(), [GymRole.Owner], []);
        var manager = new TenantContext();
        manager.Resolve(Guid.CreateVersion7(), Guid.CreateVersion7(), [GymRole.Manager], [centar]);

        ((ITenantContext)owner).CanActAt(aerodrom).ShouldBeTrue();
        ((ITenantContext)manager).CanActAt(centar).ShouldBeTrue();
        ((ITenantContext)manager).CanActAt(aerodrom).ShouldBeFalse();
    }
}
