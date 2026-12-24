namespace LibertyFinanceGame.Rules;

/// <summary>
/// The cities of the game, one per country. Where the numbers come from (December 2026):
/// - Rents, living costs, home prices, mortgage rates, petrol: Numbeo, "Cost of Living in ...".
/// - Income tax, social security, taxes on gains, dividends and wealth: PwC Worldwide Tax Summaries 2026,
///   completed with the tax offices' own tables (Hong Kong IRD, Revenue.ie, economie.gouv.fr, tax.ny.gov).
///   Single employee, no children. Small national details are simplified; the comments say where.
/// - Housing.Growth: average yearly rise 2001-2026 of the country's home prices, BIS "Selected residential
///   property prices" (nominal). Dubai is not in that data: 4% is our own estimate.
/// - Salary: inside the real pay range of an office job in the city, tuned so that no city wins on its own
///   (CityBalanceTests). Housing.StarterArea evens out homes the same way: small first flats where owning
///   pays little, larger ones where rents are high. Buying costs, car upkeep and electricity are our own estimates.
/// </summary>
public static class Cities
{
    private static TaxBand[] Bands(params decimal[] pairs) => TaxBands.From(pairs);
    private static TaxBand[] Flat(decimal rate) => TaxBands.Flat(rate);

    public static readonly City[] All =
    [
        new City
        {
            Id = "zurich", Name = "Zürich", Country = "Switzerland", Region = "Europe", Currency = "CHF",
            Salary = 70_500,
            IncomeTax = new(
                // Old age and disability, unemployment, accident, occupational pension (half of the 10% at age 35-44).
                [new(0.053m), new(0.011m, 148_200), new(0.012m, 148_200), new(0.05m, 90_720, 26_460)],
                [
                    new(4_000, Bands(0, 0, 15_200, 0.0077m, 33_200, 0.0088m, 43_500, 0.0264m, 58_000, 0.0297m, 76_200, 0.0594m,
                        82_100, 0.066m, 108_900, 0.088m, 141_500, 0.11m, 185_100, 0.132m, 793_900, 0.115m)),
                    // Canton 95% plus city 119% of the basic tax.
                    new(5_500, Bands(0, 0, 7_000, 0.02m, 12_000, 0.03m, 16_800, 0.04m, 24_800, 0.05m, 34_500, 0.06m, 45_700, 0.07m,
                        58_800, 0.08m, 76_400, 0.09m, 110_400, 0.10m, 144_100, 0.11m, 197_400, 0.12m, 266_700, 0.13m), 2.14m),
                ],
                []),
            LivingPerMonth = 1_518, HealthInsurancePerMonth = 430, RentPerMonth = 1_838, FamilyRentPerMonth = 3_380,
            CapitalTaxes = new()
            {
                Dividends = Flat(0.25m),
                WealthTax = new("Wealth tax", WealthBase.NetWorth, Bands(0, 0, 81_000, 0.00107m, 322_000, 0.00214m, 726_000, 0.00321m,
                    1_371_000, 0.00428m, 2_339_000, 0.00535m, 3_304_000, 0.00642m)),
                TraderRate = 0.30m, HomeStampDuty = 0.00075m, ForeignStampDuty = 0.0015m, HomeSuffix = ".SW",
            },
            Housing = new()
            {
                StarterArea = 28, Upkeep = 0.013m, PricePerSquareMetre = 14_633, CentrePricePerSquareMetre = 23_546, Growth = 0.0373m, MortgageRate = 0.0209m, DownPayment = 0.20m,
                BuyingCosts = 0.015m, SellingCosts = 0.03m, PropertyTax = 0, GainsTax = 0.30m, RentalGainsTax = 0.30m,
            },
            Cars = new(1.005m, 5_200, 1.99m, 0.27m),
            Notes = ["No tax on private share gains", "Yearly wealth tax", "Health insurance is paid from your own pocket", "Homes cost a fortune"],
        },
        new City
        {
            Id = "london", Name = "London", Country = "United Kingdom", Region = "Europe", Currency = "GBP",
            Salary = 55_500,
            IncomeTax = new(
                [new(0.08m, 50_270, 12_570, 0.02m)],
                [new(12_570, Bands(0, 0.20m, 37_700, 0.40m, 112_570, 0.45m), AfterContributions: false)],
                []),
            LivingPerMonth = 1_069, RentPerMonth = 1_715, FamilyRentPerMonth = 2_752,
            CapitalTaxes = new()
            {
                // The first gains still fit in the basic band (18%), the rest is taxed at 24%.
                ShortGains = Bands(0, 0, 3_000, 0.18m, 13_000, 0.24m), LongGains = Bands(0, 0, 3_000, 0.18m, 13_000, 0.24m),
                CryptoShortGains = Bands(0, 0, 3_000, 0.18m, 13_000, 0.24m), CryptoLongGains = Bands(0, 0, 3_000, 0.18m, 13_000, 0.24m),
                Dividends = Bands(0, 0, 500, 0.1075m, 5_500, 0.3575m),
            },
            Housing = new()
            {
                StarterArea = 50, Upkeep = 0.02m, PricePerSquareMetre = 6_158, CentrePricePerSquareMetre = 11_418, Growth = 0.0439m, MortgageRate = 0.0531m, DownPayment = 0.20m,
                BuyingCosts = 0.03m, SecondHomeSurcharge = 0.05m, SellingCosts = 0.02m, PropertyTax = 0.004m, GainsTax = 0, RentalGainsTax = 0.24m,
            },
            Cars = new(0.93m, 3_000, 1.64m, 0.27m),
            Notes = ["First £3,000 of gains are tax free", "0.5% stamp duty on British shares", "High rents"],
        },
        new City
        {
            Id = "paris", Name = "Paris", Country = "France", Region = "Europe", Currency = "EUR",
            Salary = 50_300,
            IncomeTax = new(
                [new(0.22m)],
                // 10% off the salary for work expenses.
                [new(0, Bands(0, 0, 11_600, 0.11m, 29_579, 0.30m, 84_577, 0.41m, 181_917, 0.45m), Share: 0.9m)],
                []),
            LivingPerMonth = 1_058, RentPerMonth = 1_216, FamilyRentPerMonth = 2_214,
            CapitalTaxes = CapitalTaxes.SameForAll(0.314m),
            Housing = new()
            {
                StarterArea = 28, Upkeep = 0.008m, PricePerSquareMetre = 8_738, CentrePricePerSquareMetre = 13_015, Growth = 0.0352m, MortgageRate = 0.0346m, DownPayment = 0.20m,
                BuyingCosts = 0.08m, SellingCosts = 0.05m, PropertyTax = 0.004m, GainsTax = 0, RentalGainsTax = 0.362m,
            },
            Cars = new(1.02m, 2_600, 2.04m, 0.20m),
            Notes = ["31.4% flat tax on gains and dividends", "0.4% tax on buying French shares"],
        },
        new City
        {
            Id = "berlin", Name = "Berlin", Country = "Germany", Region = "Europe", Currency = "EUR",
            Salary = 47_500,
            IncomeTax = new(
                [new(0.106m, 106_200), new(0.1115m, 76_500)],
                // The German rate rises in a curve; these steps follow it.
                [new(1_266, Bands(0, 0, 12_348, 0.165m, 15_000, 0.215m, 17_800, 0.257m, 26_500, 0.287m, 35_000, 0.317m, 44_000, 0.348m,
                    52_500, 0.378m, 61_000, 0.405m, 69_879, 0.42m, 277_825, 0.45m))],
                []),
            LivingPerMonth = 1_039, RentPerMonth = 974, FamilyRentPerMonth = 1_884,
            CapitalTaxes = CapitalTaxes.SameForAll(0.26375m, 1_000) with
            {
                CryptoShortGains = Bands(0, 0, 1_000, 0.35m), CryptoLongGains = TaxBands.None,
            },
            Housing = new()
            {
                StarterArea = 28, Upkeep = 0.009m, PricePerSquareMetre = 4_861, CentrePricePerSquareMetre = 7_376, Growth = 0.0232m, MortgageRate = 0.0403m, DownPayment = 0.20m,
                BuyingCosts = 0.115m, SellingCosts = 0.036m, PropertyTax = 0.003m, GainsTax = 0, RentalGainsTax = 0.30m,
            },
            Cars = new(1.00m, 2_000, 2.09m, 0.38m),
            Notes = ["First €1,000 of gains are tax free", "Crypto is tax free after one year", "High social contributions"],
        },
        new City
        {
            Id = "amsterdam", Name = "Amsterdam", Country = "Netherlands", Region = "Europe", Currency = "EUR",
            Salary = 68_500,
            IncomeTax = new(
                [],
                [new(0, Bands(0, 0.3575m, 38_883, 0.3756m, 78_426, 0.495m))],
                // General and employment tax credit.
                [new(3_115, 29_736, 0.06398m), new(5_685, 45_592, 0.0651m)]),
            LivingPerMonth = 1_115, HealthInsurancePerMonth = 170, RentPerMonth = 1_862, FamilyRentPerMonth = 2_666,
            // Box 3: 36% of an assumed return of 6%, whatever the real one was.
            CapitalTaxes = new() { WealthTax = new("Box 3 tax", WealthBase.Investments, Bands(0, 0, 59_357, 0.0216m)) },
            Housing = new()
            {
                StarterArea = 62, Upkeep = 0.018m, PricePerSquareMetre = 6_144, CentrePricePerSquareMetre = 9_384, Growth = 0.0376m, MortgageRate = 0.0393m, DownPayment = 0.20m,
                BuyingCosts = 0.04m, SecondHomeSurcharge = 0.06m, SellingCosts = 0.015m, PropertyTax = 0.001m, GainsTax = 0, RentalGainsTax = 0,
            },
            Cars = new(1.12m, 2_900, 2.32m, 0.28m),
            Notes = ["No tax on gains", "2.16% a year of everything invested above €59,357, also in a bad year"],
        },
        new City
        {
            Id = "lisbon", Name = "Lisbon", Country = "Portugal", Region = "Europe", Currency = "EUR",
            Salary = 42_000,
            IncomeTax = new(
                [new(0.11m)],
                [new(0, Bands(0, 0.122m, 8_342, 0.152m, 12_587, 0.207m, 17_838, 0.236m, 23_089, 0.306m, 29_397, 0.346m, 43_090, 0.431m,
                    46_566, 0.446m, 86_634, 0.48m))],
                []),
            LivingPerMonth = 759, RentPerMonth = 1_093, FamilyRentPerMonth = 1_843,
            CapitalTaxes = CapitalTaxes.SameForAll(0.28m) with { CryptoLongGains = TaxBands.None },
            Housing = new()
            {
                StarterArea = 48, Upkeep = 0.015m, PricePerSquareMetre = 4_302, CentrePricePerSquareMetre = 7_245, Growth = 0.0423m, MortgageRate = 0.0446m, DownPayment = 0.20m,
                BuyingCosts = 0.06m, SellingCosts = 0.06m, PropertyTax = 0.003m, GainsTax = 0.14m, RentalGainsTax = 0.14m,
            },
            Cars = new(1.00m, 1_500, 2.04m, 0.24m),
            Notes = ["Cheap daily life, modest pay", "28% tax on gains and dividends", "Crypto is tax free after one year"],
        },
        new City
        {
            Id = "madrid", Name = "Madrid", Country = "Spain", Region = "Europe", Currency = "EUR",
            Salary = 41_500,
            IncomeTax = new(
                [new(0.065m, 61_214)],
                [
                    new(2_000, Bands(0, 0.095m, 12_450, 0.12m, 20_200, 0.15m, 35_200, 0.185m, 60_000, 0.225m, 300_000, 0.245m)),
                    new(2_000, Bands(0, 0.085m, 13_362, 0.107m, 19_005, 0.128m, 35_426, 0.174m, 57_320, 0.205m)),
                ],
                // The personal minimum of €5,550, at the lowest rate.
                [new(999)]),
            LivingPerMonth = 842, RentPerMonth = 1_178, FamilyRentPerMonth = 1_889,
            CapitalTaxes = new()
            {
                ShortGains = SpanishSavings, LongGains = SpanishSavings, CryptoShortGains = SpanishSavings, CryptoLongGains = SpanishSavings,
                Dividends = SpanishSavings,
            },
            Housing = new()
            {
                StarterArea = 52, Upkeep = 0.017m, PricePerSquareMetre = 4_368, CentrePricePerSquareMetre = 8_367, Growth = 0.0448m, MortgageRate = 0.0347m, DownPayment = 0.20m,
                BuyingCosts = 0.08m, SellingCosts = 0.04m, PropertyTax = 0.002m, GainsTax = 0.21m, RentalGainsTax = 0.21m,
            },
            Cars = new(0.87m, 1_500, 1.66m, 0.22m),
            Notes = ["Gains are taxed from 19% up to 30%", "Cars are cheap to buy and to run"],
        },
        new City
        {
            Id = "milan", Name = "Milan", Country = "Italy", Region = "Europe", Currency = "EUR",
            Salary = 48_300,
            IncomeTax = new(
                [new(0.0919m, 122_295)],
                [
                    new(0, Bands(0, 0.23m, 28_000, 0.33m, 50_000, 0.43m)),
                    // Region of Lombardy and city of Milan.
                    new(0, Flat(0.024m)),
                ],
                // Credit for employees.
                [new(1_910, 30_800, 0.0788m)]),
            LivingPerMonth = 1_022, RentPerMonth = 1_024, FamilyRentPerMonth = 1_791,
            CapitalTaxes = CapitalTaxes.SameForAll(0.26m) with
            {
                CryptoShortGains = Flat(0.33m), CryptoLongGains = Flat(0.33m),
                WealthTax = new("Stamp duty on investments", WealthBase.Investments, Flat(0.002m)),
            },
            Housing = new()
            {
                StarterArea = 32, Upkeep = 0.011m, PricePerSquareMetre = 4_523, CentrePricePerSquareMetre = 9_593, Growth = 0.0187m, MortgageRate = 0.036m, DownPayment = 0.20m,
                BuyingCosts = 0.075m, SecondHomeSurcharge = 0.05m, SellingCosts = 0.037m, PropertyTax = 0.002m, GainsTax = 0, RentalGainsTax = 0.26m,
            },
            Cars = new(1.04m, 2_000, 1.96m, 0.31m),
            Notes = ["26% tax on gains, 33% on crypto", "0.2% a year on investments", "Home prices hardly grow"],
        },
        new City
        {
            Id = "vienna", Name = "Vienna", Country = "Austria", Region = "Europe", Currency = "EUR",
            Salary = 39_500,
            IncomeTax = new(
                [new(0.1807m, 97_020)],
                // Two of the fourteen salaries are taxed at 6% only.
                [
                    new(132, Bands(0, 0, 13_539, 0.20m, 21_992, 0.30m, 36_458, 0.40m, 70_365, 0.48m, 104_859, 0.50m, 1_000_000, 0.55m), Share: 0.857m),
                    new(620, Flat(0.06m), Share: 0.143m),
                ],
                [new(496)]),
            LivingPerMonth = 1_027, RentPerMonth = 861, FamilyRentPerMonth = 1_649,
            CapitalTaxes = CapitalTaxes.SameForAll(0.275m),
            Housing = new()
            {
                StarterArea = 32, Upkeep = 0.01m, PricePerSquareMetre = 5_204, CentrePricePerSquareMetre = 11_505, Growth = 0.0399m, MortgageRate = 0.0379m, DownPayment = 0.20m,
                BuyingCosts = 0.10m, SellingCosts = 0.036m, PropertyTax = 0.001m, GainsTax = 0, RentalGainsTax = 0.30m,
            },
            Cars = new(0.86m, 2_300, 1.84m, 0.33m),
            Notes = ["Low rents for a capital", "27.5% tax on gains, dividends and crypto"],
        },
        new City
        {
            Id = "dublin", Name = "Dublin", Country = "Ireland", Region = "Europe", Currency = "EUR",
            Salary = 65_000,
            IncomeTax = new(
                [new(0.0435m)],
                [
                    new(0, Bands(0, 0.20m, 44_000, 0.40m), AfterContributions: false),
                    // Universal Social Charge.
                    new(0, Bands(0, 0.005m, 12_012, 0.02m, 28_700, 0.03m, 70_044, 0.08m), AfterContributions: false),
                ],
                // Personal and employee credit.
                [new(4_000)]),
            LivingPerMonth = 1_071, RentPerMonth = 1_965, FamilyRentPerMonth = 3_035,
            CapitalTaxes = CapitalTaxes.SameForAll(0.31m, 1_270) with { Dividends = Flat(0.47m) },
            Housing = new()
            {
                StarterArea = 65, Upkeep = 0.02m, PricePerSquareMetre = 5_344, CentrePricePerSquareMetre = 7_715, Growth = 0.0363m, MortgageRate = 0.0366m, DownPayment = 0.20m,
                BuyingCosts = 0.025m, SellingCosts = 0.02m, PropertyTax = 0.001m, GainsTax = 0, RentalGainsTax = 0.31m,
            },
            Cars = new(1.09m, 2_000, 1.93m, 0.36m),
            Notes = ["Good pay, brutal rents", "31% tax on gains above €1,270", "Dividends are taxed like salary"],
        },
        new City
        {
            Id = "stockholm", Name = "Stockholm", Country = "Sweden", Region = "Europe", Currency = "SEK",
            Salary = 413_000,
            IncomeTax = new(
                // The 7% pension fee comes back as a tax credit, so it is left out.
                [],
                [new(17_400, Flat(0.3055m)), new(17_400, Bands(0, 0, 643_000, 0.20m))],
                // Credit for earned income.
                [new(48_000)]),
            LivingPerMonth = 12_013, RentPerMonth = 10_311, FamilyRentPerMonth = 17_546,
            // The investment savings account (ISK): a small tax on the capital instead of one on gains and dividends.
            CapitalTaxes = new()
            {
                CryptoShortGains = Flat(0.30m), CryptoLongGains = Flat(0.30m),
                WealthTax = new("Investment account tax (ISK)", WealthBase.Investments, Bands(0, 0, 300_000, 0.01065m)),
            },
            Housing = new()
            {
                StarterArea = 35, Upkeep = 0.016m, PricePerSquareMetre = 71_047, CentrePricePerSquareMetre = 120_742, Growth = 0.0524m, MortgageRate = 0.0371m, DownPayment = 0.20m,
                BuyingCosts = 0.01m, SellingCosts = 0.035m, PropertyTax = 0.0015m, GainsTax = 0.22m, RentalGainsTax = 0.22m,
            },
            Cars = new(10.4m, 22_000, 17.96m, 2.2m),
            Notes = ["No tax on share gains", "1.07% a year of investments above SEK 300,000", "Crypto gains are taxed at 30%"],
        },
        new City
        {
            Id = "oslo", Name = "Oslo", Country = "Norway", Region = "Europe", Currency = "NOK",
            Salary = 653_000,
            IncomeTax = new(
                [new(0.076m)],
                [
                    // 22% after the standard and the personal deduction, then the bracket tax on all of the salary.
                    new(210_240, Flat(0.22m), AfterContributions: false),
                    new(0, Bands(0, 0, 226_100, 0.017m, 318_300, 0.04m, 725_050, 0.137m, 980_100, 0.168m, 1_467_200, 0.178m), AfterContributions: false),
                ],
                []),
            LivingPerMonth = 15_280, RentPerMonth = 15_928, FamilyRentPerMonth = 23_657,
            CapitalTaxes = CapitalTaxes.SameForAll(0.3784m) with
            {
                CryptoShortGains = Flat(0.22m), CryptoLongGains = Flat(0.22m),
                WealthTax = new("Wealth tax", WealthBase.NetWorth, Bands(0, 0, 1_900_000, 0.01m, 21_500_000, 0.011m)),
            },
            Housing = new()
            {
                StarterArea = 48, Upkeep = 0.019m, PricePerSquareMetre = 69_200, CentrePricePerSquareMetre = 113_083, Growth = 0.053m, MortgageRate = 0.0512m, DownPayment = 0.20m,
                BuyingCosts = 0.025m, SellingCosts = 0.025m, PropertyTax = 0.002m, GainsTax = 0, RentalGainsTax = 0.22m,
            },
            Cars = new(13.6m, 28_000, 24.37m, 1.3m),
            Notes = ["37.84% tax on gains and dividends", "1% wealth tax above NOK 1.9 million", "Home prices have grown fast"],
        },
        new City
        {
            Id = "copenhagen", Name = "Copenhagen", Country = "Denmark", Region = "Europe", Currency = "DKK",
            Salary = 460_000,
            IncomeTax = new(
                // Labour market tax.
                [new(0.08m)],
                [
                    new(54_100, Bands(0, 0.1201m, 587_100, 0.1951m, 723_800, 0.2701m)),
                    // City tax, after the personal and the employment deduction.
                    new(109_000, Flat(0.2339m)),
                ],
                []),
            LivingPerMonth = 8_939, RentPerMonth = 10_513, FamilyRentPerMonth = 16_838,
            CapitalTaxes = new()
            {
                ShortGains = Bands(0, 0.27m, 79_400, 0.42m), LongGains = Bands(0, 0.27m, 79_400, 0.42m),
                CryptoShortGains = Flat(0.40m), CryptoLongGains = Flat(0.40m), Dividends = Bands(0, 0.27m, 79_400, 0.42m),
            },
            Housing = new()
            {
                StarterArea = 37, Upkeep = 0.012m, PricePerSquareMetre = 62_915, CentrePricePerSquareMetre = 80_457, Growth = 0.0427m, MortgageRate = 0.04m, DownPayment = 0.20m,
                BuyingCosts = 0.018m, SellingCosts = 0.03m, PropertyTax = 0.008m, GainsTax = 0, RentalGainsTax = 0.42m,
            },
            Cars = new(11.5m, 19_000, 17.49m, 2.6m),
            Notes = ["27% tax on gains, 42% above DKK 79,400", "High income tax, high pay"],
        },
        new City
        {
            Id = "new-york", Name = "New York", Country = "United States", Region = "Americas", Currency = "USD",
            Salary = 103_500,
            IncomeTax = new(
                [new(0.062m, 184_500), new(0.0145m, 200_000, 0, 0.0235m)],
                [
                    new(16_100, Bands(0, 0.10m, 12_400, 0.12m, 50_400, 0.22m, 105_700, 0.24m, 201_775, 0.32m, 256_225, 0.35m, 640_600, 0.37m), AfterContributions: false),
                    new(8_000, Bands(0, 0.039m, 8_500, 0.044m, 11_700, 0.0515m, 13_900, 0.054m, 80_650, 0.059m, 215_400, 0.0685m), AfterContributions: false),
                    new(8_000, Bands(0, 0.03078m, 12_000, 0.03762m, 25_000, 0.03819m, 50_000, 0.03876m), AfterContributions: false),
                ],
                []),
            LivingPerMonth = 1_622, HealthInsurancePerMonth = 130, RentPerMonth = 2_987, FamilyRentPerMonth = 5_348,
            // Federal plus state and city: 22% or 15%, plus 9%.
            CapitalTaxes = new()
            {
                ShortGains = Flat(0.31m), LongGains = Flat(0.24m), LongAfterDays = 366, CryptoShortGains = Flat(0.31m), CryptoLongGains = Flat(0.24m),
                Dividends = Flat(0.24m),
            },
            Housing = new()
            {
                StarterArea = 45, Upkeep = 0.03m, PricePerSquareMetre = 6_893, CentrePricePerSquareMetre = 18_510, Growth = 0.0424m, MortgageRate = 0.0729m, DownPayment = 0.20m,
                BuyingCosts = 0.03m, SellingCosts = 0.07m, PropertyTax = 0.009m, GainsTax = 0, RentalGainsTax = 0.24m,
            },
            Cars = new(0.96m, 7_500, 1.16m, 0.26m),
            Notes = ["Gains held over a year are taxed at 24% instead of 31%", "The highest rent of all cities", "Mortgages above 7%"],
        },
        new City
        {
            Id = "toronto", Name = "Toronto", Country = "Canada", Region = "Americas", Currency = "CAD",
            Salary = 71_500,
            IncomeTax = new(
                // Pension plan and employment insurance.
                [new(0.0595m, 74_600, 3_500), new(0.04m, 85_000, 74_600), new(0.0163m, 68_900)],
                [
                    new(0, Bands(0, 0.14m, 58_523, 0.205m, 117_045, 0.26m, 181_440, 0.29m, 258_482, 0.33m), AfterContributions: false),
                    new(0, Bands(0, 0.0505m, 53_891, 0.0915m, 107_785, 0.1116m, 150_000, 0.1216m, 220_000, 0.1316m), AfterContributions: false),
                ],
                // Basic amounts and contributions, less the Ontario health premium.
                [new(3_350)]),
            LivingPerMonth = 1_492, RentPerMonth = 2_059, FamilyRentPerMonth = 2_964,
            // Half of a gain is taxed like salary.
            CapitalTaxes = CapitalTaxes.SameForAll(0.148m) with { Dividends = Flat(0.25m) },
            Housing = new()
            {
                StarterArea = 40, Upkeep = 0.018m, PricePerSquareMetre = 9_214, CentrePricePerSquareMetre = 11_183, Growth = 0.0551m, MortgageRate = 0.0471m, DownPayment = 0.20m,
                BuyingCosts = 0.038m, SellingCosts = 0.05m, PropertyTax = 0.007m, GainsTax = 0, RentalGainsTax = 0.148m,
            },
            Cars = new(1.06m, 5_500, 1.76m, 0.14m),
            Notes = ["Only half of a gain is taxed", "Car insurance is expensive"],
        },
        new City
        {
            Id = "tokyo", Name = "Tokyo", Country = "Japan", Region = "Asia and Pacific", Currency = "JPY",
            Salary = 5_190_000,
            IncomeTax = new(
                [new(0.1469m, 9_000_000)],
                [
                    new(2_160_000, Bands(0, 0.05m, 1_950_000, 0.10m, 3_300_000, 0.20m, 6_950_000, 0.23m, 9_000_000, 0.33m, 18_000_000, 0.40m, 40_000_000, 0.45m), 1.021m),
                    new(1_910_000, Flat(0.10m)),
                ],
                []),
            LivingPerMonth = 146_600, RentPerMonth = 116_000, FamilyRentPerMonth = 243_800,
            CapitalTaxes = CapitalTaxes.SameForAll(0.20315m) with { CryptoShortGains = Flat(0.30m), CryptoLongGains = Flat(0.30m) },
            Housing = new()
            {
                StarterArea = 18, Upkeep = 0.007m, PricePerSquareMetre = 880_667, CentrePricePerSquareMetre = 1_730_769, Growth = 0.0035m, MortgageRate = 0.0226m, DownPayment = 0.20m,
                BuyingCosts = 0.065m, SellingCosts = 0.035m, PropertyTax = 0.009m, GainsTax = 0, RentalGainsTax = 0.20315m,
            },
            Cars = new(92m, 600_000, 169.89m, 31m),
            Notes = ["20.3% tax on gains and dividends", "Cheap to live in with a weak yen", "Home prices have stood still for 25 years"],
        },
        new City
        {
            Id = "singapore", Name = "Singapore", Country = "Singapore", Region = "Asia and Pacific", Currency = "SGD",
            Salary = 88_000,
            IncomeTax = new(
                // Central Provident Fund.
                [new(0.20m, 102_000)],
                [new(1_000, Bands(0, 0, 20_000, 0.02m, 30_000, 0.035m, 40_000, 0.07m, 80_000, 0.115m, 120_000, 0.15m, 160_000, 0.18m,
                    200_000, 0.19m, 240_000, 0.195m, 280_000, 0.20m, 320_000, 0.22m, 500_000, 0.23m, 1_000_000, 0.24m))],
                []),
            LivingPerMonth = 1_540, RentPerMonth = 2_948, FamilyRentPerMonth = 5_227,
            CapitalTaxes = new() { TraderRate = 0.115m },
            Housing = new()
            {
                StarterArea = 25, Upkeep = 0.016m, PricePerSquareMetre = 19_891, CentrePricePerSquareMetre = 29_579, Growth = 0.0361m, MortgageRate = 0.0226m, DownPayment = 0.25m,
                BuyingCosts = 0.04m, SecondHomeSurcharge = 0.20m, SellingCosts = 0.02m, PropertyTax = 0.002m, GainsTax = 0, RentalGainsTax = 0,
            },
            Cars = new(6.3m, 6_000, 3.27m, 0.30m),
            Notes = ["No tax on gains and dividends", "A Golf costs S$200,000", "20% extra tax on a second home"],
        },
        new City
        {
            Id = "hong-kong", Name = "Hong Kong", Country = "Hong Kong SAR", Region = "Asia and Pacific", Currency = "HKD",
            Salary = 386_000,
            IncomeTax = new(
                [new(0.05m, 360_000)],
                [new(145_000, Bands(0, 0.02m, 50_000, 0.06m, 100_000, 0.10m, 150_000, 0.14m, 200_000, 0.17m))],
                []),
            LivingPerMonth = 8_996, RentPerMonth = 14_142, FamilyRentPerMonth = 28_633,
            CapitalTaxes = new() { TraderRate = 0.15m },
            Housing = new()
            {
                StarterArea = 16, Upkeep = 0.021m, PricePerSquareMetre = 147_774, CentrePricePerSquareMetre = 223_851, Growth = 0.0578m, MortgageRate = 0.0411m, DownPayment = 0.25m,
                BuyingCosts = 0.04m, SellingCosts = 0.01m, PropertyTax = 0.0015m, GainsTax = 0, RentalGainsTax = 0,
            },
            Cars = new(10.0m, 48_000, 33.48m, 1.5m),
            Notes = ["No tax on gains and dividends", "Tiny flats at giant prices", "Petrol costs more than anywhere else"],
        },
        new City
        {
            Id = "dubai", Name = "Dubai", Country = "United Arab Emirates", Region = "Asia and Pacific", Currency = "AED",
            Salary = 153_000,
            IncomeTax = IncomeTax.None,
            // The rent includes the housing fee of 5%.
            LivingPerMonth = 4_253, RentPerMonth = 5_842, FamilyRentPerMonth = 11_746,
            CapitalTaxes = new(),
            Housing = new()
            {
                StarterArea = 52, Upkeep = 0.022m, PricePerSquareMetre = 16_070, CentrePricePerSquareMetre = 25_547, Growth = 0.04m, MortgageRate = 0.045m, DownPayment = 0.20m,
                BuyingCosts = 0.07m, SellingCosts = 0.02m, PropertyTax = 0.008m, GainsTax = 0, RentalGainsTax = 0,
            },
            Cars = new(2.72m, 6_500, 3.61m, 0.38m),
            Notes = ["No income tax and no tax on gains", "Pay is lower because it is tax free", "Home prices swing a lot"],
        },
        new City
        {
            Id = "sydney", Name = "Sydney", Country = "Australia", Region = "Asia and Pacific", Currency = "AUD",
            Salary = 89_500,
            IncomeTax = new(
                [],
                [new(0, Bands(0, 0, 18_200, 0.15m, 45_000, 0.30m, 135_000, 0.37m, 190_000, 0.45m)), new(0, Flat(0.02m))],
                []),
            LivingPerMonth = 1_851, RentPerMonth = 2_742, FamilyRentPerMonth = 4_520,
            // Half of a gain held over a year is tax free.
            CapitalTaxes = new()
            {
                ShortGains = Flat(0.32m), LongGains = Flat(0.16m), LongAfterDays = 366, CryptoShortGains = Flat(0.32m), CryptoLongGains = Flat(0.16m),
                Dividends = Flat(0.32m),
            },
            Housing = new()
            {
                StarterArea = 38, Upkeep = 0.018m, PricePerSquareMetre = 12_193, CentrePricePerSquareMetre = 19_207, Growth = 0.0613m, MortgageRate = 0.0677m, DownPayment = 0.20m,
                BuyingCosts = 0.045m, SellingCosts = 0.025m, PropertyTax = 0.002m, GainsTax = 0, RentalGainsTax = 0.16m,
            },
            Cars = new(1.26m, 4_500, 2.16m, 0.34m),
            Notes = ["Gains held over a year are taxed at half the rate", "Home prices grew the most of all cities", "Mortgages near 7%"],
        },
    ];

    private static readonly Dictionary<string, City> ById = All.ToDictionary(city => city.Id);

    public static City? Find(string id) => ById.GetValueOrDefault(id);
    public static City Get(string id) => ById[id];

    private static TaxBand[] SpanishSavings => Bands(0, 0.19m, 6_000, 0.21m, 50_000, 0.23m, 200_000, 0.27m, 300_000, 0.30m);
}
