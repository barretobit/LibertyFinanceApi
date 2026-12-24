using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame;

/// <summary>
/// Opens games, brings them up to date and saves them. Every read and every change first settles the days that
/// closed since, then fills the orders that live prices allow: the player cannot act on a day before it is settled.
/// </summary>
public sealed class GameService(GameStore store, MarketData marketData, ILiveQuotes liveQuotes, TimeProvider clock)
{
    private const int Attempts = 4;
    public const int GamesPerLevelAndMonth = 3;
    /// <summary>A live price further away from the last close is a mistake or a share split: orders wait for the close then.</summary>
    private const decimal LargestShareMove = 0.18m, LargestCryptoMove = 0.4m;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<int> StartAsync(int userId, string city, string level, string currency)
    {
        var market = (await marketData.GetAsync()).Latest ?? throw new GameRuleException("The market data is not there yet. Try again in a few minutes.");
        var game = Game.Start(city, level, currency, market, Now);
        if (await store.CountStartedSinceAsync(userId, game.Level.Id, Now.AddDays(-30)) >= GamesPerLevelAndMonth)
            throw new GameRuleException("You started this level " + GamesPerLevelAndMonth + " times in the last 30 days. Try another level.");
        var row = await store.CreateAsync(userId, game) ?? throw new GameRuleException("You already have a game on this level.");
        return row.Id;
    }

    /// <summary>The game as it is now, or null when it is not the user's. Ended games stay as they were on their last day.</summary>
    public Task<Game?> OpenAsync(int userId, int gameId, CancellationToken cancellation = default) => ChangeAsync(userId, gameId, null, null, null, cancellation);

    /// <summary>
    /// Changes a game. A request id that was already handled changes nothing the second time. When another request
    /// saved the game in between, everything is done again on the newer state. Symbol: needs a live price for the change.
    /// </summary>
    public async Task<Game?> ChangeAsync(int userId, int gameId, Guid? requestId, Action<Game>? change, string? symbol = null, CancellationToken cancellation = default)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            if (await store.FindAsync(userId, gameId) is not { } row) return null;
            var isRunning = row.Status == "active";
            if (!isRunning && change is not null) throw new GameRuleException("This game is over.");
            var (game, changed) = await BringUpToDateAsync(row, isRunning, symbol, cancellation);
            if (!game.State.Bankrupt && change is not null && (requestId is null || game.IsNewRequest(requestId.Value)))
            {
                change(game);
                changed = true;
            }
            if (!changed || await store.SaveAsync(row, game)) return game;
        }
        throw new GameRuleException("Too many changes at the same time. Try again.");
    }

    private async Task<(Game Game, bool Changed)> BringUpToDateAsync(GameRow row, bool isRunning, string? symbol, CancellationToken cancellation)
    {
        var state = GameStore.Deserialize(row.State);
        var history = await marketData.GetAsync(cancellation);
        // An ended game whose prices are gone shows today's.
        var market = history.Find(state.LastDay) ?? history.Latest ?? throw new GameRuleException("The market data is not there yet. Try again in a few minutes.");
        var game = new Game(state, market, Now);
        if (!isRunning) return (game, false);

        var changed = false;
        while (!state.Bankrupt && history.Find(state.LastDay.AddDays(1)) is { } next)
        {
            game.CloseDay(next);
            changed = true;
        }
        if (state.Bankrupt) return (game, changed);

        var live = await LivePricesAsync(state, game.Market, symbol, cancellation);
        var current = new Game(state, game.Market.With(PricesOf(live.Quotes), PricesOf(live.Dollars)), Now);
        current.Entries.AddRange(game.Entries);
        current.Snapshots.AddRange(game.Snapshots);
        var entries = current.Entries.Count;
        if (state.Orders.Count > 0) current.FillWithQuotes(live.Quotes, live.Dollars);
        // A trailing stop remembers the best price, which leaves no entry.
        var follows = state.Orders.Any(order => order.Type is OrderType.TrailingStop or OrderType.StopLimit) && live.Quotes.Count > 0;
        return (current, changed || follows || current.Entries.Count > entries);
    }

    /// <summary>The live prices of what the game holds and waits for. Only prices made after the last settled close count.</summary>
    private async Task<LivePrices> LivePricesAsync(GameState state, Market market, string? symbol, CancellationToken cancellation)
    {
        var exchanges = state.Orders.Where(order => order.Side is OrderSide.Exchange).ToList();
        IEnumerable<string> held = [.. state.Positions.Select(position => position.Symbol), .. state.Shorts.Select(position => position.Symbol), .. state.Options.Select(option => option.Symbol)];
        IEnumerable<string> waitedFor = state.Orders.Where(order => order.Side is not OrderSide.Exchange).Select(order => order.Symbol);
        IEnumerable<string> askedFor = symbol is not null && market.Assets.ContainsKey(symbol) ? [symbol] : [];
        var symbols = held.Concat(waitedFor).Concat(askedFor).Distinct().ToList();

        IEnumerable<string> ofTheGame = [.. state.Cash.Keys, state.Currency, Cities.Get(state.City).Currency];
        var currencies = symbols.Select(symbol => market.Assets[symbol].Currency).Concat(ofTheGame)
            .Concat(exchanges.SelectMany(order => new[] { order.Symbol, order.ToCurrency! })).Distinct().ToList();

        return Usable(await liveQuotes.GetAsync(symbols, currencies, cancellation), market);
    }

    public async Task<LivePrices> LivePricesAsync(IReadOnlyCollection<string> symbols, CancellationToken cancellation)
    {
        var market = (await marketData.GetAsync(cancellation)).Latest;
        if (market is null) return LivePrices.None;
        var known = symbols.Where(market.Assets.ContainsKey).ToList();
        return Usable(await liveQuotes.GetAsync(known, [], cancellation), market);
    }

    private static LivePrices Usable(LivePrices live, Market market)
    {
        bool IsUsable(string symbol, Quote quote)
        {
            var asset = market.Assets[symbol];
            if (quote.At <= TradingHours.ClosesAt(asset, market.Day) || market.PriceOf(symbol) is not decimal close) return false;
            return Math.Abs(quote.Price / close - 1) <= (asset.Type is AssetType.Crypto ? LargestCryptoMove : LargestShareMove);
        }
        const decimal largestCurrencyMove = 0.1m;
        return new LivePrices(
            live.Quotes.Where(entry => IsUsable(entry.Key, entry.Value)).ToDictionary(),
            live.Dollars.Where(entry => entry.Value.At > TradingHours.CurrencyDayEnd(market.Day)
                && Math.Abs(entry.Value.Price / market.DollarsOf(entry.Key) - 1) <= largestCurrencyMove).ToDictionary());
    }

    /// <summary>A copy of the game with live prices for one more symbol, to try things out on. It is never saved.</summary>
    public async Task<Game?> TryOutAsync(int userId, int gameId, string symbol, CancellationToken cancellation)
    {
        if (await OpenAsync(userId, gameId, cancellation) is not { } game) return null;
        if (!game.Market.Assets.ContainsKey(symbol)) return game;
        var live = await LivePricesAsync([symbol], cancellation);
        return new Game(GameStore.Deserialize(GameStore.Serialize(game.State)), game.Market.With(PricesOf(live.Quotes), new Dictionary<string, decimal>()), Now);
    }

    private static Dictionary<string, decimal> PricesOf(IReadOnlyDictionary<string, Quote> quotes) => quotes.ToDictionary(entry => entry.Key, entry => entry.Value.Price);

    /// <summary>For the background: settles every running game, and fills waiting orders.</summary>
    public async Task SettleAllAsync(Action<int, Exception> onError, CancellationToken cancellation)
    {
        if ((await marketData.GetAsync(cancellation)).Latest is not { } latest) return;
        foreach (var (userId, gameId) in await store.ListToSettleAsync(latest.Day, withOrders: true, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                await OpenAsync(userId, gameId, cancellation);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                onError(gameId, exception);
            }
        }
    }
}
