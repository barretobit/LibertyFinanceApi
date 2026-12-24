using LibertyFinanceGame.Data;
using LibertyFinanceGame.Rules;
using Microsoft.Extensions.Logging;

namespace LibertyFinanceGame.Markets;

/// <summary>
/// Keeps the market of the game up to date. A day closes once the feed has collected its data after the last
/// exchange closed; its prices are then stored and never change, so every game settles with the same ones.
/// </summary>
public sealed class MarketData(IMarketFeed feed, MarketStore store, TimeProvider clock, ILogger<MarketData> logger)
{
    /// <summary>New York closes at 21:00 UTC in winter; the feed collects at 21:30.</summary>
    private static readonly TimeSpan ReadyAfter = new(21, 15, 0);
    /// <summary>Days of prices for a new database, and to keep: enough for the prices of options.</summary>
    private const int FirstDays = 130, KeptDays = 200;
    private const int LateDividendDays = 10;

    private readonly SemaphoreSlim updating = new(1, 1);
    private volatile MarketHistory? history;

    /// <summary>What is known now: read from the database the first time.</summary>
    public async Task<MarketHistory> GetAsync(CancellationToken cancellation = default)
    {
        if (history is { } known) return known;
        await updating.WaitAsync(cancellation);
        try
        {
            return history ??= MarketHistory.From(await store.ReadAsync(cancellation));
        }
        finally
        {
            updating.Release();
        }
    }

    /// <summary>Asks the feed for days that closed since the last time. True when there are new ones.</summary>
    public async Task<bool> UpdateAsync(CancellationToken cancellation)
    {
        var latest = (await GetAsync(cancellation)).Latest;
        await updating.WaitAsync(cancellation);
        try
        {
            var lastReady = LastReadyDay(await feed.LoadedAtAsync(cancellation), clock.GetUtcNow().UtcDateTime);
            if (latest is not null && lastReady <= latest.Day) return false;

            if (await ReadUpdateAsync(latest, lastReady, cancellation) is not { } update) return false;
            await store.AddAsync(update, cancellation);
            await store.RemoveBeforeAsync(lastReady.AddDays(-KeptDays), cancellation);
            history = MarketHistory.From(await store.ReadAsync(cancellation));
            logger.LogInformation("The game's market is settled until {Day}.", lastReady);
            return true;
        }
        finally
        {
            updating.Release();
        }
    }

    /// <summary>What the feed has on the days after the latest one, until the last ready one. Null when it has no prices.</summary>
    private async Task<MarketUpdate?> ReadUpdateAsync(Engine.Market? latest, DateOnly lastReady, CancellationToken cancellation)
    {
        var symbols = await feed.SymbolsAsync(cancellation);
        var types = symbols.ToDictionary(symbol => symbol.Symbol, symbol => symbol.Type);

        // The last known day is read again: a price that changed since then shows a share split.
        var from = latest?.Day ?? lastReady.AddDays(-FirstDays);
        var prices = (await feed.PricesAsync(from, lastReady, cancellation)).Where(price => types.ContainsKey(price.Symbol)).ToList();
        if (prices.Count == 0) return null;

        // A dividend that came late is paid on the first new day.
        var firstNewDay = latest is null ? from : latest.Day.AddDays(1);
        var firstNew = firstNewDay.ToDateTime(TimeOnly.MinValue);
        var dividends = (await feed.DividendsAsync(latest is null ? from : latest.Day.AddDays(-LateDividendDays), cancellation))
            .Where(dividend => dividend.Day <= lastReady.ToDateTime(TimeOnly.MinValue) && types.ContainsKey(dividend.Symbol))
            .Select(dividend => dividend.Day >= firstNew ? dividend : dividend with { PaidOn = firstNew }).ToList();

        var newDays = Enumerable.Range(0, lastReady.DayNumber - firstNewDay.DayNumber + 1).Select(firstNewDay.AddDays).ToList();
        var newPrices = prices.Where(price => price.Day >= firstNew).ToList();
        return new MarketUpdate(newDays, symbols, newPrices, latest is null ? [] : FindSplits(latest, prices, types), dividends);
    }

    /// <summary>The last day whose exchanges had all closed when the feed collected its data.</summary>
    public static DateOnly LastReadyDay(DateTime loadedAt, DateTime now) => DateOnly.FromDateTime((loadedAt < now ? loadedAt : now) - ReadyAfter);

    /// <summary>
    /// The feed rewrites old prices after a split. When the price it now gives for the last known day differs from the
    /// stored one by a simple ratio (2, 10, 1.5, 0.1 ...), the share was split since.
    /// </summary>
    private static List<SplitRow> FindSplits(Engine.Market latest, IReadOnlyList<PriceRow> prices, Dictionary<string, string> types)
    {
        const decimal smallestSplit = 1.2m, tolerance = 0.005m;
        var lastDay = latest.Day.ToDateTime(TimeOnly.MinValue);
        var splits = new List<SplitRow>();
        foreach (var again in prices.Where(price => price.Day == lastDay && types[price.Symbol] is "stock" or "etf"))
        {
            if (!latest.Bars.TryGetValue(again.Symbol, out var bar)) continue;
            var change = bar.Close / again.ClosePrice;
            if (change < smallestSplit && change > 1 / smallestSplit) continue;
            var ratio = (from old in Enumerable.Range(1, 5) from fresh in Enumerable.Range(1, 50) select (decimal)fresh / old)
                .Concat(Enumerable.Range(2, 49).Select(old => 1m / old)).MinBy(candidate => Math.Abs(candidate / change - 1));
            if (Math.Abs(ratio / change - 1) > tolerance) continue;
            var firstTraded = prices.Where(price => price.Symbol == again.Symbol && price.Day > lastDay).Select(price => price.Day).DefaultIfEmpty(lastDay.AddDays(1)).Min();
            splits.Add(new SplitRow(again.Symbol, firstTraded, Math.Round(ratio, 8)));
        }
        return splits;
    }
}
