using LiftArena.SharedKernel.Domain;

namespace LiftArena.SharedKernel.UnitTests;

public sealed class MoneyTests
{
    [Fact]
    public void Adds_and_subtracts_in_minor_units()
    {
        var monthly = new Money(199_000, "MKD");
        var joiningFee = new Money(50_000, "MKD");

        (monthly + joiningFee).ShouldBe(new Money(249_000, "MKD"));
        (monthly - joiningFee).ShouldBe(new Money(149_000, "MKD"));
    }

    [Fact]
    public void Multiplies_by_a_quantity()
    {
        var protein = new Money(12_000, "MKD");

        (protein * 3).ShouldBe(new Money(36_000, "MKD"));
    }

    [Fact]
    public void Refuses_to_mix_currencies()
    {
        var mkd = new Money(100, "MKD");
        var eur = new Money(100, "EUR");

        Should.Throw<InvalidOperationException>(() => mkd + eur);
    }

    [Theory]
    [InlineData("mkd")]
    [InlineData("MK")]
    [InlineData("MKDX")]
    [InlineData("")]
    public void Rejects_invalid_currency_codes(string currency) =>
        Should.Throw<ArgumentException>(() => new Money(100, currency));

    [Fact]
    public void Overflow_throws_instead_of_wrapping_around()
    {
        var huge = new Money(long.MaxValue, "MKD");

        Should.Throw<OverflowException>(() => huge + new Money(1, "MKD"));
    }
}
