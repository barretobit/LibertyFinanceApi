using System.Text.Json.Serialization;

namespace LibertyFinanceGame.Rules;

[JsonConverter(typeof(JsonStringEnumConverter<AssetType>))]
public enum AssetType { Stock, Etf, Crypto, Metal }

/// <summary>A place where a symbol trades. Suffix: the ending of its symbols. Rates are shares of the trade's value.</summary>
public sealed record Exchange(string Suffix, string Name, string TimeZone, TimeOnly Opens, TimeOnly Closes, string Country,
    decimal BuyTax = 0, decimal SellTax = 0, decimal DividendWithholding = 0.15m);

/// <summary>What a trade costs: a share of its value, at least Minimum, in the asset's currency.</summary>
public sealed record Commission(decimal Rate, decimal Minimum);

/// <summary>The broker's terms, close to those of the large online brokers in 2026. The level multiplies fees and interest margins.</summary>
public static class Broker
{
    /// <summary>
    /// Time zones by their Windows name: the server runs on Windows. Taxes on trades: 0.5% United Kingdom, 0.4% France,
    /// 0.2% Italy and Spain, 0.1% on both sides in Hong Kong and India, on selling in Taiwan, Korea and China.
    /// </summary>
    public static readonly Exchange[] Exchanges =
    [
        new("", "New York", "Eastern Standard Time", new(9, 30), new(16, 0), "United States"),
        new(".SW", "Zürich", "W. Europe Standard Time", new(9, 0), new(17, 30), "Switzerland"),
        new(".DE", "Frankfurt", "W. Europe Standard Time", new(9, 0), new(17, 30), "Germany"),
        new(".PA", "Paris", "Romance Standard Time", new(9, 0), new(17, 30), "France", BuyTax: 0.004m),
        new(".AS", "Amsterdam", "W. Europe Standard Time", new(9, 0), new(17, 30), "Netherlands"),
        new(".BR", "Brussels", "Romance Standard Time", new(9, 0), new(17, 30), "Belgium"),
        new(".MI", "Milan", "W. Europe Standard Time", new(9, 0), new(17, 30), "Italy", BuyTax: 0.002m),
        new(".MC", "Madrid", "Romance Standard Time", new(9, 0), new(17, 30), "Spain", BuyTax: 0.002m),
        new(".L", "London", "GMT Standard Time", new(8, 0), new(16, 30), "United Kingdom", BuyTax: 0.005m, DividendWithholding: 0),
        new(".CO", "Copenhagen", "Romance Standard Time", new(9, 0), new(17, 0), "Denmark"),
        new(".ST", "Stockholm", "W. Europe Standard Time", new(9, 0), new(17, 30), "Sweden"),
        new(".OL", "Oslo", "W. Europe Standard Time", new(9, 0), new(16, 20), "Norway"),
        new(".TO", "Toronto", "Eastern Standard Time", new(9, 30), new(16, 0), "Canada"),
        new(".T", "Tokyo", "Tokyo Standard Time", new(9, 0), new(15, 30), "Japan"),
        new(".HK", "Hong Kong", "China Standard Time", new(9, 30), new(16, 0), "Hong Kong SAR", 0.001m, 0.001m, 0),
        new(".SS", "Shanghai", "China Standard Time", new(9, 30), new(15, 0), "China", 0, 0.0005m, 0.10m),
        new(".SZ", "Shenzhen", "China Standard Time", new(9, 30), new(15, 0), "China", 0, 0.0005m, 0.10m),
        new(".KS", "Seoul", "Korea Standard Time", new(9, 0), new(15, 30), "South Korea", 0, 0.002m),
        new(".TW", "Taipei", "Taipei Standard Time", new(9, 0), new(13, 30), "Taiwan", 0, 0.003m, 0.21m),
        new(".NS", "Mumbai", "India Standard Time", new(9, 15), new(15, 30), "India", 0.001m, 0.001m, 0.20m),
        new(".SI", "Singapore", "Singapore Standard Time", new(9, 0), new(17, 0), "Singapore", DividendWithholding: 0),
        new(".AX", "Sydney", "AUS Eastern Standard Time", new(10, 0), new(16, 0), "Australia", DividendWithholding: 0),
        new(".SR", "Riyadh", "Arab Standard Time", new(10, 0), new(15, 0), "Saudi Arabia", DividendWithholding: 0.05m),
    ];

    /// <summary>
    /// Crypto, metals and currencies trade around the clock; a day of the game ends for them at 21:00 UTC, before the
    /// market data of the day is collected (21:30).
    /// </summary>
    public static readonly Exchange AroundTheClock = new("*", "Around the clock", "UTC", new(0, 0), new(21, 0), "", DividendWithholding: 0);

    private static readonly Dictionary<string, Exchange> BySuffix = Exchanges.ToDictionary(exchange => exchange.Suffix);

    public static Exchange ExchangeOf(string symbol, AssetType type)
    {
        if (type is AssetType.Crypto or AssetType.Metal) return AroundTheClock;
        var dot = symbol.LastIndexOf('.');
        return dot > 0 && BySuffix.TryGetValue(symbol[dot..], out var exchange) ? exchange : BySuffix[""];
    }

    private static readonly Dictionary<string, Commission> ShareCommissions = new()
    {
        ["USD"] = new(0.0005m, 1), ["CAD"] = new(0.0005m, 1.5m), ["EUR"] = new(0.0005m, 3), ["GBP"] = new(0.0005m, 3), ["CHF"] = new(0.0005m, 4),
        ["SEK"] = new(0.0005m, 30), ["NOK"] = new(0.0005m, 30), ["DKK"] = new(0.0005m, 25), ["JPY"] = new(0.0005m, 80), ["HKD"] = new(0.0005m, 18),
        ["AUD"] = new(0.0008m, 6), ["SGD"] = new(0.0008m, 2.5m), ["KRW"] = new(0.001m, 3_000), ["INR"] = new(0.001m, 100), ["TWD"] = new(0.001m, 80),
        ["CNY"] = new(0.0008m, 15), ["SAR"] = new(0.001m, 10),
    };

    public static Commission CommissionOf(AssetType type, string currency) => type switch
    {
        AssetType.Crypto => new(0.0025m, 2),
        AssetType.Metal => new(0.001m, 2),
        _ => ShareCommissions.GetValueOrDefault(currency, new(0.001m, 5)),
    };

    /// <summary>Half the gap between the buying and the selling price: a market order buys a bit above and sells a bit below the last price.</summary>
    public static decimal HalfSpread(AssetType type) => type switch
    {
        AssetType.Etf => 0.0001m,
        AssetType.Stock => 0.0002m,
        AssetType.Metal => 0.0004m,
        _ => 0.0008m,
    };

    /// <summary>Per option contract, in the option's currency, and half the gap between its prices.</summary>
    public const decimal OptionCommission = 0.65m;
    public const decimal OptionHalfSpread = 0.02m;
    public const int OptionUnits = 100;

    /// <summary>What an option worth this much costs, and what it sells for: in whole cents, at least one apart from its value.</summary>
    public static decimal OptionAsk(decimal value) => Math.Ceiling((value + Math.Max(0.01m, value * OptionHalfSpread)) * 100) / 100;
    public static decimal OptionBid(decimal value) => Math.Max(0, Math.Floor((value - Math.Max(0.01m, value * OptionHalfSpread)) * 100) / 100);

    /// <summary>For turning one currency into another.</summary>
    public const decimal ExchangeFee = 0.001m;

    /// <summary>
    /// The central banks' rates in December 2026. Cash earns this less CashMargin; borrowed money costs this plus LoanMargin.
    /// Sweden, Denmark, Singapore, Hong Kong and the Asian currencies are rounded estimates.
    /// </summary>
    public static readonly Dictionary<string, decimal> BaseRates = new()
    {
        ["USD"] = 0.0413m, ["EUR"] = 0.0275m, ["GBP"] = 0.04m, ["CHF"] = 0m, ["JPY"] = 0.015m, ["CAD"] = 0.0275m, ["AUD"] = 0.0485m,
        ["NOK"] = 0.045m, ["SEK"] = 0.0225m, ["DKK"] = 0.0235m, ["HKD"] = 0.0425m, ["SGD"] = 0.018m, ["AED"] = 0.0415m, ["CNY"] = 0.014m,
        ["INR"] = 0.0525m, ["KRW"] = 0.0275m, ["TWD"] = 0.02m, ["SAR"] = 0.0465m,
    };

    /// <summary>The currencies of the account, and of the cities.</summary>
    public static readonly string[] Currencies = ["USD", "EUR", "GBP", "CHF", "JPY", "CAD", "AUD", "SEK", "NOK", "DKK", "HKD", "SGD", "AED"];

    public const decimal CashMargin = 0.005m;
    public const decimal LoanMargin = 0.015m;
    /// <summary>An overdraft without a margin account.</summary>
    public const decimal OverdraftMargin = 0.08m;

    public static decimal CashRate(string currency) => Math.Max(0, BaseRates.GetValueOrDefault(currency) - CashMargin);
    public static decimal LoanRate(string currency, bool margin, decimal feeFactor) =>
        BaseRates.GetValueOrDefault(currency) + (margin ? LoanMargin * (1 + (feeFactor - 1) / 3) : OverdraftMargin);

    /// <summary>What a position needs of the player's own money: to open it (Initial) and to keep it (Maintenance).</summary>
    public static (decimal Initial, decimal Maintenance) MarginOf(AssetType type) => type switch
    {
        AssetType.Etf => (0.40m, 0.25m),
        AssetType.Stock => (0.50m, 0.30m),
        AssetType.Metal => (0.50m, 0.35m),
        _ => (1m, 1m),
    };

    public static readonly (decimal Initial, decimal Maintenance) ShortMargin = (0.50m, 0.35m);
    /// <summary>Per year, for borrowing the shares of a short position.</summary>
    public const decimal BorrowFee = 0.0075m;
    /// <summary>In dollars: a margin account needs at least this much.</summary>
    public const decimal MarginMinimum = 2_000;

    /// <summary>Prices that cannot be bought: contracts for goods by the ton or barrel, and a coin that is only a dollar.</summary>
    public static readonly HashSet<string> NotTradable = ["CL=F", "HG=F", "USDT-USD"];

    /// <summary>Options exist on American shares and ETFs and on the large European exchanges.</summary>
    public static bool HasOptions(string symbol, AssetType type) =>
        type is AssetType.Stock or AssetType.Etf && ExchangeOf(symbol, type).Suffix is "" or ".SW" or ".DE" or ".PA" or ".AS";
}
