using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

public sealed record Asset(string Symbol, string Name, AssetType Type, string Currency)
{
    public Exchange Exchange { get; } = Broker.ExchangeOf(Symbol, Type);
}

/// <summary>The prices of one day, as traded.</summary>
public readonly record struct Bar(decimal Open, decimal High, decimal Low, decimal Close);

/// <summary>A price and the moment it was made.</summary>
public readonly record struct Quote(decimal Price, DateTime At);

public sealed record Dividend(string Symbol, DateOnly Day, decimal Amount);

/// <summary>
/// The market at one moment, the same for every game: the last price of each asset and currency. After a
/// close also what happened that day.
/// </summary>
public sealed class Market
{
    public required DateOnly Day { get; init; }
    public required IReadOnlyDictionary<string, Asset> Assets { get; init; }
    /// <summary>The last price per symbol, in the asset's currency.</summary>
    public required IReadOnlyDictionary<string, decimal> Prices { get; init; }
    /// <summary>The closing prices before Prices, to show how much a price moved.</summary>
    public IReadOnlyDictionary<string, decimal> PreviousPrices { get; init; } = new Dictionary<string, decimal>();
    /// <summary>What one unit of a currency costs in dollars.</summary>
    public required IReadOnlyDictionary<string, decimal> Dollars { get; init; }
    /// <summary>How much a price moves in a year, as a share: for the prices of options.</summary>
    public IReadOnlyDictionary<string, decimal> Volatilities { get; init; } = new Dictionary<string, decimal>();

    /// <summary>Only the symbols that traded on Day.</summary>
    public IReadOnlyDictionary<string, Bar> Bars { get; init; } = new Dictionary<string, Bar>();
    public IReadOnlyDictionary<string, decimal> Splits { get; init; } = new Dictionary<string, decimal>();
    public IReadOnlyList<Dividend> Dividends { get; init; } = [];

    public decimal? PriceOf(string symbol) => Prices.TryGetValue(symbol, out var price) ? price : null;

    public decimal? PreviousPriceOf(string symbol) => PreviousPrices.TryGetValue(symbol, out var price) ? price : null;

    public decimal DollarsOf(string currency) => Dollars.TryGetValue(currency, out var dollars)
        ? dollars
        : throw new InvalidOperationException("No exchange rate for " + currency + ".");

    public decimal Convert(decimal amount, string from, string to) => from == to ? amount : amount * DollarsOf(from) / DollarsOf(to);

    /// <summary>The same market with newer prices for some symbols and currencies.</summary>
    public Market With(IReadOnlyDictionary<string, decimal> prices, IReadOnlyDictionary<string, decimal> dollars) => new()
    {
        Day = Day,
        Assets = Assets,
        Prices = Overlay(Prices, prices),
        // A symbol with a live price moved since the last close; the others since the close before it.
        PreviousPrices = Overlay(PreviousPrices, Prices.Where(close => prices.ContainsKey(close.Key)).ToDictionary()),
        Dollars = Overlay(Dollars, dollars),
        Volatilities = Volatilities,
    };

    private static Dictionary<string, decimal> Overlay(IReadOnlyDictionary<string, decimal> old, IReadOnlyDictionary<string, decimal> changes)
    {
        var merged = new Dictionary<string, decimal>(old);
        foreach (var (key, value) in changes) merged[key] = value;
        return merged;
    }
}

/// <summary>When exchanges trade, in UTC, and to which day of the game a moment belongs.</summary>
public static class TradingHours
{
    /// <summary>The close of the day for everything that trades around the clock.</summary>
    private static readonly TimeSpan DayEnd = TimeSpan.FromHours(21);

    public static DateTime OpensAt(Asset asset, DateOnly day)
    {
        if (asset.Type is AssetType.Crypto) return day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        // The day of a metal starts the evening before.
        if (asset.Type is AssetType.Metal) return day.AddDays(-1).ToDateTime(new TimeOnly(22, 0), DateTimeKind.Utc);
        return ToUtc(asset.Exchange, day, asset.Exchange.Opens);
    }

    public static DateTime ClosesAt(Asset asset, DateOnly day) =>
        IsAroundTheClock(asset) ? CurrencyDayEnd(day) : ToUtc(asset.Exchange, day, asset.Exchange.Closes);

    public static DateTime CurrencyDayEnd(DateOnly day) => day.ToDateTime(TimeOnly.FromTimeSpan(DayEnd), DateTimeKind.Utc);

    /// <summary>The day of the game that a price made at this moment belongs to.</summary>
    public static DateOnly DayOf(Asset asset, DateTime moment) => IsAroundTheClock(asset)
        ? DayOfCurrency(moment)
        : DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(moment, Zone(asset.Exchange)));

    public static DateOnly DayOfCurrency(DateTime moment) => DateOnly.FromDateTime(moment + (TimeSpan.FromHours(24) - DayEnd));

    public static bool IsOpen(Asset asset, DateTime moment)
    {
        if (asset.Type is AssetType.Crypto) return true;
        var day = DayOf(asset, moment);
        if (asset.Type is AssetType.Metal) return IsCurrencyMarketOpen(moment);
        return day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && moment >= OpensAt(asset, day) && moment < ClosesAt(asset, day);
    }

    /// <summary>From Sunday 22:00 to Friday 22:00 UTC.</summary>
    public static bool IsCurrencyMarketOpen(DateTime moment) => moment.DayOfWeek switch
    {
        DayOfWeek.Saturday => false,
        DayOfWeek.Sunday => moment.Hour >= 22,
        DayOfWeek.Friday => moment.Hour < 22,
        _ => true,
    };

    private static bool IsAroundTheClock(Asset asset) => asset.Type is AssetType.Crypto or AssetType.Metal;

    private static DateTime ToUtc(Exchange exchange, DateOnly day, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), Zone(exchange));

    private static TimeZoneInfo Zone(Exchange exchange) => TimeZoneInfo.FindSystemTimeZoneById(exchange.TimeZone);
}
