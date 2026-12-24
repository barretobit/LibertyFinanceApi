namespace LibertyFinanceGame.Rules;

/// <summary>Price: new, in Germany, in euros. FirstYearLoss is lost over the first year, YearlyLoss each year after it.</summary>
public sealed record CarModel(string Id, string Brand, string Name, bool Electric, decimal Price, decimal FirstYearLoss, decimal YearlyLoss,
    /// <summary>Litres of petrol, or kilowatt hours, per 100 km.</summary>
    decimal Consumption,
    /// <summary>Insurance, tax and service compared with a small car.</summary>
    decimal UpkeepFactor,
    /// <summary>What the neighbours think of it: 1 to 5 stars.</summary>
    int Status);

/// <summary>Price in euros. Resale is the share a dealer pays right after the purchase; Growth is the yearly change of the price.</summary>
public sealed record WatchModel(string Id, string Brand, string Name, decimal Price, decimal Resale, decimal Growth, int Status);

/// <summary>AreaFactor: compared with the city's usual first flat. Area: the same everywhere, in square metres. Centre: at the price of the city centre.</summary>
public sealed record HomeType(string Id, string Name, decimal AreaFactor, decimal Area, bool Centre)
{
    public decimal AreaIn(City city) => Area > 0 ? Area : city.Housing.StarterArea * AreaFactor;
}

/// <summary>Things to spend money on. Prices are rounded list prices of 2026; what they lose or gain per year is our own estimate from used prices.</summary>
public static class Catalog
{
    public static readonly CarModel[] Cars =
    [
        new("dacia-sandero", "Dacia", "Sandero", false, 13_000, 0.15m, 0.09m, 5.3m, 0.85m, 1),
        new("toyota-yaris", "Toyota", "Yaris Hybrid", false, 25_000, 0.15m, 0.08m, 3.9m, 0.9m, 1),
        new("renault-5", "Renault", "5 E-Tech", true, 28_000, 0.20m, 0.13m, 15m, 0.8m, 2),
        new("volkswagen-golf", "Volkswagen", "Golf", false, 30_000, 0.19m, 0.11m, 5.4m, 1m, 2),
        new("mini-cooper", "MINI", "Cooper", false, 31_000, 0.18m, 0.11m, 6.0m, 1.05m, 2),
        new("tesla-model-3", "Tesla", "Model 3", true, 40_000, 0.24m, 0.15m, 13.5m, 1m, 3),
        new("tesla-model-y", "Tesla", "Model Y", true, 45_000, 0.24m, 0.15m, 15m, 1.05m, 3),
        new("bmw-3", "BMW", "3 Series", false, 50_000, 0.21m, 0.13m, 6.4m, 1.4m, 3),
        new("mercedes-c", "Mercedes-Benz", "C-Class", false, 53_000, 0.21m, 0.13m, 6.5m, 1.45m, 3),
        new("porsche-macan", "Porsche", "Macan Electric", true, 85_000, 0.22m, 0.14m, 18m, 1.8m, 4),
        new("range-rover-sport", "Land Rover", "Range Rover Sport", false, 105_000, 0.22m, 0.14m, 9.5m, 2.4m, 4),
        new("porsche-911", "Porsche", "911 Carrera", false, 135_000, 0.10m, 0.05m, 10.3m, 2.6m, 5),
    ];

    public static readonly WatchModel[] Watches =
    [
        new("casio-gshock", "Casio", "G-Shock GA-2100", 109, 0.50m, -0.05m, 1),
        new("swatch-moonswatch", "Swatch", "MoonSwatch", 270, 0.60m, -0.08m, 1),
        new("seiko-5", "Seiko", "5 Sports", 330, 0.60m, -0.04m, 1),
        new("tissot-prx", "Tissot", "PRX Powermatic 80", 775, 0.62m, -0.04m, 2),
        new("longines-spirit", "Longines", "Spirit", 2_700, 0.60m, -0.02m, 2),
        new("tudor-black-bay", "Tudor", "Black Bay 58", 4_540, 0.72m, 0.005m, 3),
        new("tag-carrera", "TAG Heuer", "Carrera", 6_500, 0.60m, -0.01m, 3),
        new("cartier-santos", "Cartier", "Santos", 8_100, 0.78m, 0.02m, 4),
        new("omega-speedmaster", "Omega", "Speedmaster Moonwatch", 8_500, 0.72m, 0.01m, 4),
        new("rolex-datejust", "Rolex", "Datejust 41", 10_500, 0.86m, 0.025m, 4),
        new("rolex-submariner", "Rolex", "Submariner", 13_500, 0.90m, 0.03m, 5),
        new("rolex-daytona", "Rolex", "Daytona", 27_000, 0.90m, 0.03m, 5),
    ];

    public static readonly HomeType[] Homes =
    [
        new("starter", "First flat", 1, 0, false),
        new("centre", "Flat in the centre", 1.4m, 0, true),
        new("family", "Family home", 0, 110, false),
    ];

    /// <summary>What a car is still worth, as a share of its price when new.</summary>
    public static decimal CarValueShare(CarModel car, int days)
    {
        var years = days / 365.0;
        var share = years <= 1
            ? Math.Pow(1 - (double)car.FirstYearLoss, years)
            : (1 - (double)car.FirstYearLoss) * Math.Pow(1 - (double)car.YearlyLoss, years - 1);
        return (decimal)share;
    }

    /// <summary>A dealer buys used cars below what they are worth.</summary>
    public const decimal CarDealerShare = 0.92m;
    public const decimal KilometresPerMonth = 1_000;

    /// <summary>A rented out home is empty now and then, and an agency wants its part.</summary>
    public const decimal RentKept = 0.85m;
    /// <summary>What the flat for one person and the home for a family of the rents measure, in square metres.</summary>
    public const decimal SmallHomeArea = 45, FamilyHomeArea = 95;
    public const int MortgageYears = 25;
    /// <summary>All mortgages together, at most this many yearly gross salaries.</summary>
    public const decimal MortgageSalaries = 4.5m;
}
