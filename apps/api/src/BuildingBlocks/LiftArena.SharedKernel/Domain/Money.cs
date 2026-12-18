using System.Text.Json.Serialization;

namespace LiftArena.SharedKernel.Domain;

/// <summary>
/// An amount of money in minor units (MKD has 2 decimals in ISO 4217, so 1,990.00 MKD = 199000). Integers only:
/// floating point can't represent most decimal amounts exactly. Serialized as <c>{ "amount": 199000, "currency": "MKD" }</c>.
/// </summary>
public readonly record struct Money
{
    /// <summary>
    /// Also the JSON constructor: a struct always has a hidden parameterless constructor, which System.Text.Json would
    /// otherwise use, leaving Amount and Currency (no setters) empty when money arrives in a request.
    /// </summary>
    [JsonConstructor]
    public Money(long amount, string currency)
    {
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("Currency must be a 3-letter upper-case ISO 4217 code.", nameof(currency));
        }

        Amount = amount;
        Currency = currency;
    }

    /// <summary>Amount in minor units. Negative values are allowed for refunds and corrections.</summary>
    public long Amount { get; }

    public string Currency { get; }

    public static Money Zero(string currency) => new(0, currency);

    /// <summary>
    /// Decimals of the currency's minor unit (ISO 4217): 2 for MKD, EUR, USD; 0 for JPY or ISK; 3 for KWD. Amounts are
    /// stored in minor units, so showing them divides by 10^this, the same rule as the clients' Intl formatting
    /// (code review item 16).
    /// </summary>
    public static int MinorUnits(string currency) => currency.ToUpperInvariant() switch
    {
        "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or "KRW" or "PYG" or "RWF" or "UGX" or "UYI" or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 0,
        "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 3,
        "CLF" or "UYW" => 4,
        _ => 2,
    };

    /// <summary>The amount in whole units of the currency (e.g. 199000 MKD minor units → 1990.00). A method, not a property,
    /// so it never appears in JSON or the database.</summary>
    public decimal ToMajorUnits() => Amount / (decimal)Math.Pow(10, MinorUnits(Currency));

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(checked(left.Amount + right.Amount), left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(checked(left.Amount - right.Amount), left.Currency);
    }

    public static Money operator *(Money money, int quantity) => new(checked(money.Amount * quantity), money.Currency);

    public Money Add(Money other) => this + other;

    public Money Subtract(Money other) => this - other;

    public Money Multiply(int quantity) => this * quantity;

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (left.Currency != right.Currency)
        {
            throw new InvalidOperationException($"Cannot combine {left.Currency} with {right.Currency}.");
        }
    }
}
