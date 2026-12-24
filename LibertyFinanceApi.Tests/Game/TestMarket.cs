using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Rules;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>A market made up for the tests: every price is what the test says, and stands still otherwise.</summary>
public sealed class TestMarket
{
    public static readonly DateOnly FirstClose = new(2026, 12, 31);

    private static readonly Asset[] Assets =
    [
        new("VT", "World ETF", AssetType.Etf, "USD"),
        new("AAPL", "Apple", AssetType.Stock, "USD"),
        new("NESN.SW", "Nestlé", AssetType.Stock, "CHF"),
        new("SHEL.L", "Shell", AssetType.Stock, "GBP"),
        new("BTC-USD", "Bitcoin", AssetType.Crypto, "USD"),
        new("GC=F", "Gold", AssetType.Metal, "USD"),
        new("CL=F", "Crude oil", AssetType.Metal, "USD"),
    ];

    public Dictionary<string, decimal> Prices { get; } = new()
    {
        ["VT"] = 100, ["AAPL"] = 200, ["NESN.SW"] = 80, ["SHEL.L"] = 25, ["BTC-USD"] = 50_000, ["GC=F"] = 3_600, ["CL=F"] = 60,
    };

    public Dictionary<string, decimal> Dollars { get; } = new()
    {
        ["USD"] = 1, ["EUR"] = 1.068m, ["GBP"] = 1.28m, ["CHF"] = 1.14m, ["JPY"] = 0.0064m, ["CAD"] = 0.70m, ["AUD"] = 0.64m, ["SEK"] = 0.097m,
        ["NOK"] = 0.092m, ["DKK"] = 0.143m, ["HKD"] = 0.1285m, ["SGD"] = 0.75m, ["AED"] = 0.2723m,
    };

    public DateOnly Day { get; private set; } = FirstClose;

    public LibertyFinanceGame.Engine.Game Start(string city = "berlin", string level = "normal", string currency = "USD") =>
        LibertyFinanceGame.Engine.Game.Start(city, level, currency, Closed(), At(Day, 22));

    public static DateTime At(DateOnly day, int hour) => day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);

    /// <summary>The next day's market. Bars: days with more than one price; weekends have no bars for shares.</summary>
    public Market NextDay(Dictionary<string, Bar>? bars = null, Dictionary<string, decimal>? splits = null, params Dividend[] dividends)
    {
        Day = Day.AddDays(1);
        foreach (var (symbol, bar) in bars ?? []) Prices[symbol] = bar.Close;
        return Closed(bars, splits, dividends);
    }

    private Market Closed(Dictionary<string, Bar>? bars = null, Dictionary<string, decimal>? splits = null, params Dividend[] dividends)
    {
        var isWeekend = Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        return new Market
        {
            Day = Day, Assets = Assets.ToDictionary(asset => asset.Symbol), Prices = new Dictionary<string, decimal>(Prices), Dollars = new Dictionary<string, decimal>(Dollars),
            Volatilities = Assets.ToDictionary(asset => asset.Symbol, _ => 0.25m),
            Bars = Assets.Where(asset => !isWeekend || asset.Type is AssetType.Crypto)
                .ToDictionary(asset => asset.Symbol, asset => bars?.GetValueOrDefault(asset.Symbol) is { Close: > 0 } bar ? bar : Flat(Prices[asset.Symbol])),
            Splits = splits ?? [], Dividends = dividends,
        };
    }

    public static Bar Flat(decimal price) => new(price, price, price, price);

    /// <summary>The market during the day after the last close, with live prices.</summary>
    public Market Live() => Closed();

    /// <summary>Closes days until this one, with prices that stand still.</summary>
    public void CloseUntil(LibertyFinanceGame.Engine.Game game, DateOnly day)
    {
        while (Day < day) game.CloseDay(NextDay());
    }
}
