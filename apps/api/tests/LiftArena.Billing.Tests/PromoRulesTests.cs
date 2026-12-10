using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Tests;

public sealed class PromoRulesTests
{
    private static readonly Guid Gym = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly Plan Monthly = Plan.Create(Gym, new PlanDetails(
        "Monthly", null, new Money(1_800_00, "MKD"), BillingType.Recurring, BillingInterval.Month, null, LocationAccess.AllLocations, [], 0, 0, Money.Zero("MKD"),
        [new EntitlementDetails(Guid.CreateVersion7(), AllowanceType.Unlimited, null, null)]));

    private static PromoCode Code(int? percent = 20, long? amount = null, int? max = null, DateTimeOffset? expires = null, Plan? forPlan = null) =>
        PromoCode.Create(Gym, " spring-20 ", percent, amount is null ? null : new Money(amount.Value, "MKD"), PromoDuration.Once, null, max, expires, [(forPlan ?? Monthly).Id]);

    [Fact]
    public void Codes_are_stored_upper_case_and_checked_for_shape()
    {
        Code().Code.ShouldBe("SPRING-20");
        PromoCode.IsValidCode("SPRING-20").ShouldBeTrue();
        PromoCode.IsValidCode("AB").ShouldBeFalse();
        PromoCode.IsValidCode("-START").ShouldBeFalse();
        PromoCode.IsValidCode("ЗИМА").ShouldBeFalse("Latin letters and digits only: easy to type on any keyboard");
    }

    [Fact]
    public void Percent_rounds_the_discount_down_and_amount_off_never_goes_below_zero()
    {
        Code(percent: 15).Apply(new Money(1_999_99, "MKD")).Amount.ShouldBe(1_999_99 - 299_99); // 15 % = 299.9985 → 299.99 off
        Code(percent: null, amount: 500_00).Apply(Monthly.Price).Amount.ShouldBe(1_300_00);
        Code(percent: null, amount: 5_000_00).Apply(Monthly.Price).Amount.ShouldBe(0);
    }

    [Fact]
    public void A_usable_code_passes()
    {
        PromoRules.Check(Code(max: 10, expires: Now.AddDays(1)), Monthly, Now, timesUsed: 9, usedByThisMember: false).ShouldBeNull();
    }

    [Fact]
    public void Each_reason_a_code_cant_be_used_has_its_own_code()
    {
        var other = Plan.Create(Gym, new PlanDetails("Day pass", null, new Money(300_00, "MKD"), BillingType.OneTime, null, 1, LocationAccess.AllLocations, [], 0, 0, Money.Zero("MKD"), []));
        var off = Code();
        off.SetActive(false);

        PromoRules.Check(null, Monthly, Now, 0, false)!.Code.ShouldBe("billing.promo_invalid");
        PromoRules.Check(off, Monthly, Now, 0, false)!.Code.ShouldBe("billing.promo_invalid");
        PromoRules.Check(Code(expires: Now), Monthly, Now, 0, false)!.Code.ShouldBe("billing.promo_invalid");
        PromoRules.Check(Code(forPlan: other), Monthly, Now, 0, false)!.Code.ShouldBe("billing.promo_invalid");
        PromoRules.Check(Code(max: 3), Monthly, Now, 3, false)!.Code.ShouldBe("billing.promo_used_up");
        PromoRules.Check(Code(), Monthly, Now, 1, usedByThisMember: true)!.Code.ShouldBe("billing.promo_already_used");
        PromoRules.Check(Code(percent: null, amount: 1_800_00), Monthly, Now, 0, false)!.Code.ShouldBe("billing.promo_invalid", "nothing left to pay");
    }
}
