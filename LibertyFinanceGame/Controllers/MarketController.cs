using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using LibertyFinanceGame.Rules;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceGame.Controllers;

/// <summary>Price and PreviousPrice: the last two closes, in the asset's currency.</summary>
public sealed record MarketAsset(
    string Symbol, string Name, AssetType Type, string Currency, string Exchange, decimal Price, decimal? PreviousPrice, decimal? Volatility, bool HasOptions, bool CanBeShort, bool IsOpen,
    TimeOnly Opens, TimeOnly Closes, decimal CommissionRate, decimal CommissionMinimum, decimal BuyTax, decimal SellTax);
public sealed record MarketResponse(DateOnly Day, IReadOnlyDictionary<string, decimal> Dollars, IReadOnlyList<MarketAsset> Assets);
public sealed record LiveQuote(string Symbol, decimal Price, decimal PreviousPrice, DateTime At, bool IsOpen);
public sealed record DayBar(DateOnly Day, decimal Open, decimal High, decimal Low, decimal Close);

/// <summary>/game/market: the prices the game trades at.</summary>
[Route("game/market")]
public sealed class MarketController(MarketData marketData, GameService games, TimeProvider clock) : GameControllerBase
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    [HttpGet]
    public async Task<ActionResult<MarketResponse>> Get(CancellationToken cancellation)
    {
        if ((await marketData.GetAsync(cancellation)).Latest is not { } market) return NotFound(new GameError("The market data is not there yet. Try again in a few minutes."));
        var assets = market.Assets.Values
            .Where(asset => market.Prices.ContainsKey(asset.Symbol) && !Broker.NotTradable.Contains(asset.Symbol))
            .OrderBy(asset => asset.Symbol, StringComparer.Ordinal)
            .Select(asset => Describe(asset, market));
        return new MarketResponse(market.Day, market.Dollars, assets.ToList());
    }

    private MarketAsset Describe(Asset asset, Market market)
    {
        var commission = Broker.CommissionOf(asset.Type, asset.Currency);
        return new MarketAsset(
            asset.Symbol, asset.Name, asset.Type, asset.Currency, asset.Exchange.Name,
            market.Prices[asset.Symbol], market.PreviousPriceOf(asset.Symbol),
            Volatility: market.Volatilities.TryGetValue(asset.Symbol, out var volatility) ? volatility : null,
            HasOptions: Broker.HasOptions(asset.Symbol, asset.Type),
            CanBeShort: asset.Type is AssetType.Stock or AssetType.Etf,
            IsOpen: TradingHours.IsOpen(asset, Now),
            asset.Exchange.Opens, asset.Exchange.Closes, commission.Rate, commission.Minimum, asset.Exchange.BuyTax, asset.Exchange.SellTax);
    }

    /// <summary>Live prices for a few symbols, separated by commas. Without an answer from the live source the list is empty.</summary>
    [HttpGet("quotes")]
    public async Task<ActionResult<IReadOnlyList<LiveQuote>>> Quotes(string symbols, CancellationToken cancellation)
    {
        const int most = 60;
        var wanted = symbols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(most).ToList();
        if ((await marketData.GetAsync(cancellation)).Latest is not { } market) return Ok(Array.Empty<LiveQuote>());
        var live = await games.LivePricesAsync(wanted, cancellation);
        return live.Quotes.Select(entry => new LiveQuote(entry.Key, entry.Value.Price, market.Prices[entry.Key], entry.Value.At, TradingHours.IsOpen(market.Assets[entry.Key], Now))).ToList();
    }

    /// <summary>The days the game knows, with earlier prices divided by later share splits, so the line has no steps.</summary>
    [HttpGet("{symbol}/bars")]
    public async Task<ActionResult<IReadOnlyList<DayBar>>> Bars(string symbol, CancellationToken cancellation)
    {
        var history = await marketData.GetAsync(cancellation);
        if (history.Latest?.Assets.ContainsKey(symbol) != true) return NotFound(new GameError("Unknown symbol."));
        var bars = new List<DayBar>();
        var splits = 1m;
        foreach (var market in history.Days.Reverse())
        {
            if (market.Bars.TryGetValue(symbol, out var bar)) bars.Add(new DayBar(market.Day, bar.Open / splits, bar.High / splits, bar.Low / splits, bar.Close / splits));
            if (market.Splits.TryGetValue(symbol, out var ratio)) splits *= ratio;
        }
        bars.Reverse();
        return bars;
    }
}
