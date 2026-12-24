using System.Text.Json.Serialization;

namespace LibertyFinanceGame.Rules;

/// <summary>
/// A place to live: one city per country. Money is in the city's Currency, per year unless it says
/// otherwise. Where the numbers come from is noted in Cities.cs.
/// </summary>
public sealed record City
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Country { get; init; }
    public required string Region { get; init; }
    public required string Currency { get; init; }

    /// <summary>Gross salary of an office job in this city. Set inside the city's real pay range so that every city is a fair choice (see CityBalanceTests).</summary>
    public required decimal Salary { get; init; }
    public required IncomeTax IncomeTax { get; init; }

    /// <summary>Per month, one person without rent: food, transport, energy, phone, going out.</summary>
    public required decimal LivingPerMonth { get; init; }
    /// <summary>Per month, where the employee pays health insurance on top of the taxes.</summary>
    public decimal HealthInsurancePerMonth { get; init; }
    /// <summary>Per month, a flat with one bedroom outside the centre.</summary>
    public required decimal RentPerMonth { get; init; }
    /// <summary>Per month, a home with three bedrooms outside the centre.</summary>
    public required decimal FamilyRentPerMonth { get; init; }

    public required CapitalTaxes CapitalTaxes { get; init; }
    public required HousingMarket Housing { get; init; }
    public required CarCosts Cars { get; init; }

    /// <summary>What is worth knowing about living and investing here, for the city's card.</summary>
    public required string[] Notes { get; init; }

    public decimal LivingCostsPerYear => (LivingPerMonth + HealthInsurancePerMonth + RentPerMonth) * 12;
}

[JsonConverter(typeof(JsonStringEnumConverter<WealthBase>))]
public enum WealthBase { NetWorth, Investments }

/// <summary>A yearly tax on what one owns, not on what one earns with it.</summary>
public sealed record WealthTax(string Name, WealthBase Base, TaxBand[] Bands);

/// <summary>
/// Taxes on investing. Gains are the year's realised gains less its losses, taxed in bands (an allowance is a
/// first band of 0%). A gain is long when the units were held for LongAfterDays or more.
/// </summary>
public sealed record CapitalTaxes
{
    public TaxBand[] ShortGains { get; init; } = TaxBands.None;
    public TaxBand[] LongGains { get; init; } = TaxBands.None;
    public int LongAfterDays { get; init; } = 365;
    public TaxBand[] CryptoShortGains { get; init; } = TaxBands.None;
    public TaxBand[] CryptoLongGains { get; init; } = TaxBands.None;
    /// <summary>Dividends and interest.</summary>
    public TaxBand[] Dividends { get; init; } = TaxBands.None;
    public WealthTax? WealthTax { get; init; }

    /// <summary>
    /// Where private gains are free, trading like a professional is not: a year with a turnover above
    /// TraderTurnover times the player's wealth has all its gains taxed at this rate.
    /// </summary>
    public decimal? TraderRate { get; init; }
    public const decimal TraderTurnover = 5;

    /// <summary>Paid by residents on every stock and ETF trade, of home and of foreign companies.</summary>
    public decimal HomeStampDuty { get; init; }
    public decimal ForeignStampDuty { get; init; }
    /// <summary>The ending of the home companies' symbols, for the stamp duty.</summary>
    public string? HomeSuffix { get; init; }

    /// <summary>All gains and dividends at the same rate, with an allowance for the gains.</summary>
    public static CapitalTaxes SameForAll(decimal rate, decimal allowance = 0) => new()
    {
        ShortGains = TaxBands.From(0, 0, allowance, rate),
        LongGains = TaxBands.From(0, 0, allowance, rate),
        CryptoShortGains = TaxBands.From(0, 0, allowance, rate),
        CryptoLongGains = TaxBands.From(0, 0, allowance, rate),
        Dividends = TaxBands.Flat(rate),
    };
}

/// <summary>Prices per square metre to buy; Growth is the average yearly rise of the country's home prices. Rates are shares of the price or value.</summary>
public sealed record HousingMarket
{
    /// <summary>The usual size of a first flat, in square metres.</summary>
    public required decimal StarterArea { get; init; }
    public required decimal PricePerSquareMetre { get; init; }
    public required decimal CentrePricePerSquareMetre { get; init; }
    public required decimal Growth { get; init; }
    public required decimal MortgageRate { get; init; }
    /// <summary>The least a buyer pays from their own money.</summary>
    public required decimal DownPayment { get; init; }
    /// <summary>Transfer tax, notary, registration and the buyer's agent.</summary>
    public required decimal BuyingCosts { get; init; }
    /// <summary>Extra tax on buying a home that one does not live in.</summary>
    public decimal SecondHomeSurcharge { get; init; }
    public required decimal SellingCosts { get; init; }
    /// <summary>Repairs and shared costs of the building, per year.</summary>
    public required decimal Upkeep { get; init; }
    public required decimal PropertyTax { get; init; }
    public required decimal GainsTax { get; init; }
    public required decimal RentalGainsTax { get; init; }
}

/// <summary>PriceFactor turns a model's list price in euros into this city's price in its own currency. Upkeep per year: insurance, tax, parking, service.</summary>
public sealed record CarCosts(decimal PriceFactor, decimal Upkeep, decimal PetrolPerLitre, decimal ElectricityPerKilowattHour);
