using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Markets;

/// <summary>All closed days of the market, from the oldest to the newest, ready for the engine. Never changes once made.</summary>
public sealed class MarketHistory
{
    /// <summary>For the options: how far back the moves of a price count.</summary>
    private const int LongWindow = 90, ShortWindow = 20;
    private const decimal DefaultVolatility = 0.3m;

    /// <summary>The dirham is fixed to the dollar, so the market data leaves it out.</summary>
    public const decimal DollarsPerDirham = 1 / 3.6725m;

    private readonly Dictionary<DateOnly, Market> byDay;

    public IReadOnlyList<Market> Days { get; }
    public Market? Latest => Days.Count > 0 ? Days[^1] : null;

    private MarketHistory(IReadOnlyList<Market> days)
    {
        Days = days;
        byDay = days.ToDictionary(market => market.Day);
    }

    public Market? Find(DateOnly day) => byDay.GetValueOrDefault(day);

    public static MarketHistory From(StoredMarket stored)
    {
        var assets = stored.Symbols.Where(symbol => symbol.Type != "fx").ToDictionary(
            symbol => symbol.Symbol, symbol => new Asset(symbol.Symbol, symbol.Name, Enum.Parse<AssetType>(symbol.Type, ignoreCase: true), symbol.Currency));
        var pricesByDay = stored.Prices.ToLookup(price => price.Day);
        var splitsByDay = stored.Splits.ToLookup(split => split.Day);
        var dividendsByDay = stored.Dividends.ToLookup(dividend => dividend.PaidOn);

        // What is known at the end of a day, carried on to the next one.
        var prices = new Dictionary<string, decimal>();
        var dollars = new Dictionary<string, decimal> { ["USD"] = 1, ["AED"] = DollarsPerDirham };
        var moves = new Dictionary<string, List<double>>();

        var days = new List<Market>();
        foreach (var day in stored.Days)
        {
            // Yesterday's prices as if today's splits had happened already: else a split would look like a fall.
            var splits = splitsByDay[day].ToDictionary(split => split.Symbol, split => split.Ratio);
            foreach (var (symbol, ratio) in splits) if (prices.ContainsKey(symbol)) prices[symbol] /= ratio;
            var previous = new Dictionary<string, decimal>(prices);

            foreach (var row in pricesByDay[day].Where(IsCurrency)) dollars[row.Symbol[..3]] = row.ClosePrice;
            var bars = new Dictionary<string, Bar>();
            foreach (var row in pricesByDay[day].Where(row => !IsCurrency(row) && assets.ContainsKey(row.Symbol)))
            {
                if (prices.TryGetValue(row.Symbol, out var last)) AddMove(moves, row.Symbol, row.ClosePrice / last);
                prices[row.Symbol] = row.ClosePrice;
                bars[row.Symbol] = new Bar(row.OpenPrice, row.HighPrice, row.LowPrice, row.ClosePrice);
            }

            days.Add(new Market
            {
                Day = DateOnly.FromDateTime(day),
                Assets = assets,
                Prices = new Dictionary<string, decimal>(prices),
                PreviousPrices = previous,
                Dollars = new Dictionary<string, decimal>(dollars),
                Volatilities = moves.ToDictionary(entry => entry.Key, entry => VolatilityOf(entry.Value, assets[entry.Key].Type)),
                Bars = bars,
                Splits = splits,
                Dividends = dividendsByDay[day].Select(row => new Dividend(row.Symbol, DateOnly.FromDateTime(row.Day), row.Amount)).ToList(),
            });
        }
        return new MarketHistory(days);
    }

    /// <summary>An exchange rate, such as CHFUSD=X.</summary>
    private static bool IsCurrency(PriceRow row) => row.Symbol.EndsWith("USD=X", StringComparison.Ordinal);

    private static void AddMove(Dictionary<string, List<double>> moves, string symbol, decimal ratio)
    {
        if (!moves.TryGetValue(symbol, out var ofSymbol)) moves[symbol] = ofSymbol = [];
        ofSymbol.Add(Math.Log((double)ratio));
    }

    /// <summary>Per year. The larger of the last month's and the last months' one, as the market fears what just happened.</summary>
    private static decimal VolatilityOf(List<double> moves, AssetType type)
    {
        double Of(int window)
        {
            var recent = moves.TakeLast(window).ToList();
            var average = recent.Average();
            return Math.Sqrt(recent.Sum(move => (move - average) * (move - average)) / (recent.Count - 1));
        }
        if (moves.Count < ShortWindow) return DefaultVolatility;
        return (decimal)(Math.Max(Of(ShortWindow), Of(LongWindow)) * Math.Sqrt(type is AssetType.Crypto ? 365 : 252));
    }
}
