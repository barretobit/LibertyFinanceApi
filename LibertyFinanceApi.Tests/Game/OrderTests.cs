using LibertyFinanceGame.Engine;
using PlayedGame = LibertyFinanceGame.Engine.Game;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>Placing and filling orders. The market opens on Friday 1 January 2027; the games start the evening before.</summary>
public sealed class OrderTests
{
    private readonly TestMarket market = new();

    private static OrderRequest Buy(string symbol, decimal units) => new() { Side = OrderSide.Buy, Symbol = symbol, Units = units };
    private static OrderRequest Sell(string symbol, decimal units) => new() { Side = OrderSide.Sell, Symbol = symbol, Units = units };
    private static Dictionary<string, Bar> Bars(string symbol, decimal open, decimal high, decimal low, decimal close) => new() { [symbol] = new Bar(open, high, low, close) };
    private static Dictionary<string, Quote> Quotes(string symbol, decimal price, DateTime at) => new() { [symbol] = new Quote(price, at) };
    private static readonly Dictionary<string, Quote> None = [];
    private static decimal UnitsOf(PlayedGame game, string symbol) => game.State.Positions.Find(position => position.Symbol == symbol)?.Units ?? 0;

    /// <summary>The same game a few hours later, as the next request sees it.</summary>
    private PlayedGame Later(PlayedGame game, DateTime now) => new(game.State, market.Live(), now);

    private PlayedGame WithShares(string symbol, decimal units, string level = "normal", bool margin = false)
    {
        var game = market.Start(level: level);
        if (margin) game.SetMargin(true);
        game.Place(Buy(symbol, units));
        while (game.State.Orders.Count > 0) game.CloseDay(market.NextDay());
        Assert.Equal(units, UnitsOf(game, symbol));
        return game;
    }

    [Fact]
    public void MarketOrder_WaitsForTheNextOpening_AndPaysSpreadAndCommission()
    {
        var game = market.Start();
        var cash = game.State.Cash["USD"];
        game.Place(Buy("AAPL", 10));
        Assert.Empty(game.State.Positions);

        game.CloseDay(market.NextDay(Bars("AAPL", 202, 206, 199, 205)));

        var paid = 10 * 202 * 1.0002m + 202 * 10 * 1.0002m * 0.0005m;
        Assert.Equal(10, UnitsOf(game, "AAPL"));
        Assert.Equal(paid / 10, game.State.Positions[0].Lots[0].Price, 6);
        Assert.InRange(game.State.Cash["USD"], cash - paid, cash - paid + 5);
        Assert.Empty(game.State.Orders);
    }

    [Fact]
    public void LiveQuote_OlderThanTheOrder_NeverFillsIt()
    {
        var day = TestMarket.FirstClose.AddDays(1);
        var game = Later(market.Start(), TestMarket.At(day, 16));
        game.Place(Buy("AAPL", 10));

        game.FillWithQuotes(Quotes("AAPL", 150, TestMarket.At(day, 15)), None);
        game.FillWithQuotes(Quotes("AAPL", 150, TestMarket.At(day, 16)), None);
        Assert.Empty(game.State.Positions);
        // A price of another day does not count either.
        game.FillWithQuotes(Quotes("AAPL", 150, TestMarket.At(day.AddDays(1), 16)), None);
        Assert.Empty(game.State.Positions);

        game.FillWithQuotes(Quotes("AAPL", 201, TestMarket.At(day, 16).AddMinutes(1)), None);
        Assert.Equal(201 * 1.0002m * 1.0005m, game.State.Positions[0].Lots[0].Price, 6);
    }

    [Fact]
    public void OrderPlacedDuringTheDay_GetsTheClose_NotAnEarlierPriceOfThatDay()
    {
        var day = TestMarket.FirstClose.AddDays(1);
        var game = Later(market.Start(), TestMarket.At(day, 18));
        game.Place(Buy("AAPL", 10) with { Type = OrderType.Limit, LimitPrice = 195 });
        // The low came at an unknown hour, maybe before the order.
        game.CloseDay(market.NextDay(Bars("AAPL", 200, 201, 190, 199)));
        Assert.Empty(game.State.Positions);

        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.CloseDay(market.NextDay(Bars("AAPL", 200, 201, 190, 199)));
        Assert.Equal(195 + 0.1m, game.State.Positions[0].Lots[0].Price, 6);
    }

    [Fact]
    public void OrderPlacedAfterTheClose_WaitsForTheNextTradingDay()
    {
        var day = TestMarket.FirstClose.AddDays(1);
        var game = Later(market.Start(), TestMarket.At(day, 21));
        game.Place(Buy("AAPL", 10));
        market.CloseUntil(game, day);
        Assert.Empty(game.State.Positions);
        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        Assert.Empty(game.State.Positions);
        market.CloseUntil(game, new DateOnly(2027, 1, 4));
        Assert.Equal(10, UnitsOf(game, "AAPL"));
    }

    [Fact]
    public void NoDayTrading_UnitsBoughtTodayAreSoldTomorrowAtTheEarliest()
    {
        var day = TestMarket.FirstClose.AddDays(1);
        var game = Later(market.Start(), TestMarket.At(day, 15));
        game.Place(Buy("AAPL", 10));
        game.FillWithQuotes(Quotes("AAPL", 200, TestMarket.At(day, 15).AddMinutes(5)), None);
        game = Later(game, TestMarket.At(day, 16));
        var order = game.Place(Sell("AAPL", 10));
        Assert.Equal(0, game.ToView().Positions[0].Sellable);

        game.FillWithQuotes(Quotes("AAPL", 300, TestMarket.At(day, 17)), None);
        game.CloseDay(market.NextDay(Bars("AAPL", 200, 300, 200, 300)));
        Assert.Equal(10, UnitsOf(game, "AAPL"));
        Assert.Contains(order, game.State.Orders);

        market.CloseUntil(game, new DateOnly(2027, 1, 4));
        Assert.Empty(game.State.Positions);
    }

    [Fact]
    public void BuyingMore_DoesNotLockOlderUnits()
    {
        var game = WithShares("AAPL", 10);
        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.Place(Buy("AAPL", 5));
        game.Place(Sell("AAPL", 10));
        game.CloseDay(market.NextDay());
        Assert.Equal(5, UnitsOf(game, "AAPL"));
        Assert.Equal(new DateOnly(2027, 1, 4), game.State.Positions[0].Lots.Single().OpenedOn);
    }

    [Theory]
    [InlineData(OrderType.Limit, 210, null, 205, 215, 203, 212, 210)] // the day's high passes the limit
    [InlineData(OrderType.Limit, 210, null, 214, 215, 203, 212, 214)] // opens above it: the better price counts
    [InlineData(OrderType.Limit, 210, null, 205, 209, 203, 206, null)]
    [InlineData(OrderType.Stop, null, 190, 199, 201, 185, 195, 190)]
    [InlineData(OrderType.Stop, null, 190, 180, 185, 175, 182, 180)] // opens below the stop: a stop is no promise
    [InlineData(OrderType.Stop, null, 190, 199, 201, 191, 195, null)]
    [InlineData(OrderType.StopLimit, 188, 190, 199, 201, 185, 195, 190)]
    [InlineData(OrderType.StopLimit, 188, 190, 180, 185, 175, 182, null)] // the gap jumped over the limit
    public void SellOrders_GetThePriceTheDayAllows(OrderType type, int? limit, int? stop, int open, int high, int low, int close, int? expected)
    {
        var game = WithShares("AAPL", 10);
        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.Place(Sell("AAPL", 10) with { Type = type, LimitPrice = limit, StopPrice = stop });
        game.CloseDay(market.NextDay(Bars("AAPL", open, high, low, close)));

        Assert.Equal(expected is null ? 10 : 0, UnitsOf(game, "AAPL"));
        if (expected is null) return;
        var sale = game.Entries.Last(entry => entry.Kind == "sell");
        var price = expected.Value * (limit is null ? 1 - 0.0002m : 1);
        Assert.Equal(10 * price - Math.Max(1, 10 * price * 0.0005m), sale.Amount!.Value, 2);
    }

    [Fact]
    public void TrailingStop_FollowsThePriceUp_AndSellsOnTheWayDown()
    {
        var game = WithShares("AAPL", 10);
        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.Place(Sell("AAPL", 10) with { Type = OrderType.TrailingStop, TrailShare = 0.10m });
        game.CloseDay(market.NextDay(Bars("AAPL", 205, 250, 204, 245)));
        Assert.Equal(10, UnitsOf(game, "AAPL"));
        Assert.Equal(225, game.ToView().Orders.Single().StopPrice);
        game.CloseDay(market.NextDay(Bars("AAPL", 240, 242, 220, 230)));
        Assert.Empty(game.State.Positions);
        // 10% below the best price of 250.
        Assert.Contains("at USD 224.96", game.Entries.Last(entry => entry.Kind == "sell").Text);
    }

    [Fact]
    public void TakeProfitAndStopLoss_CancelEachOther_AndTheStopCountsFirst()
    {
        var game = market.Start();
        game.Place(Buy("AAPL", 10) with { TakeProfit = 220, StopLoss = 190 });
        game.CloseDay(market.NextDay());
        Assert.Equal(2, game.State.Orders.Count);
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1)));

        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.CloseDay(market.NextDay(Bars("AAPL", 200, 230, 180, 210)));
        Assert.Empty(game.State.Positions);
        Assert.Empty(game.State.Orders);
        Assert.Contains("loss", game.Entries.Last(entry => entry.Kind == "sell").Text);
    }

    [Fact]
    public void OrderForToday_ExpiresAtTheClose()
    {
        var game = market.Start();
        game.Place(Buy("AAPL", 10) with { Type = OrderType.Limit, LimitPrice = 150, TodayOnly = true });
        game.CloseDay(market.NextDay());
        Assert.Empty(game.State.Orders);
        Assert.Contains("expired", game.Entries[^1].Text);
    }

    [Fact]
    public void Orders_NeverSpendTheSameMoneyTwice()
    {
        var game = market.Start();
        var units = Math.Floor(game.State.Cash["USD"] / 200 * 0.9m);
        game.Place(Buy("AAPL", units));
        var exception = Assert.Throws<GameRuleException>(() => game.Place(Buy("VT", 100)));
        Assert.StartsWith("Not enough money", exception.Message);
        game.CloseDay(market.NextDay());
        game.Place(Sell("AAPL", units));
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1)));
    }

    [Fact]
    public void PriceJump_BuysLess_OrRejectsTheOrder()
    {
        var game = market.Start();
        var units = Math.Floor(game.State.Cash["USD"] / 200 * 0.99m);
        game.Place(Buy("AAPL", units));
        game.CloseDay(market.NextDay(Bars("AAPL", 210, 210, 210, 210)));
        Assert.InRange(UnitsOf(game, "AAPL"), units * 0.9m, units * 0.97m);
        Assert.True(game.State.Cash.Values.All(balance => balance >= 0));

        game = market.Start();
        game.Place(Buy("AAPL", Math.Floor(game.State.Cash["USD"] / 210 * 0.99m)));
        game.CloseDay(market.NextDay());
        game.CloseDay(market.NextDay());
        game.CloseDay(market.NextDay(Bars("AAPL", 400, 400, 400, 400)));
        Assert.Empty(game.State.Positions);
        Assert.Contains("rejected", game.Entries.Last(entry => entry.Kind == "order").Text);
    }

    [Fact]
    public void ForeignShare_ExchangesTheMoneyItNeeds()
    {
        var game = market.Start();
        game.Place(Buy("SHEL.L", 100));
        game.CloseDay(market.NextDay());
        // 0.5% British stamp duty, at least 3 pounds commission, half the spread.
        var pounds = 100 * 25 * 1.0002m * 1.005m + 3;
        Assert.Equal(pounds / 100, game.State.Positions[0].Lots[0].Price, 4);
        Assert.False(game.State.Cash.ContainsKey("GBP"));
        var paid = game.State.NetWorthAtClose;
        Assert.True(paid < 25_798.61m);
    }

    [Fact]
    public void Exchange_WaitsForANewRate_AndCostsAFee()
    {
        var day = new DateOnly(2027, 1, 1);
        var game = Later(market.Start(), TestMarket.At(day, 10));
        game.Place(new OrderRequest { Side = OrderSide.Exchange, Symbol = "USD", ToCurrency = "CHF", Units = 1_140 });
        game.FillWithQuotes(None, Quotes("CHF", 1.14m, TestMarket.At(day, 9)));
        Assert.False(game.State.Cash.ContainsKey("CHF"));
        game.FillWithQuotes(None, Quotes("CHF", 1.14m, TestMarket.At(day, 11)));
        Assert.Equal(999, game.State.Cash["CHF"]);
        Assert.Throws<GameRuleException>(() => game.Place(new OrderRequest { Side = OrderSide.Exchange, Symbol = "CHF", ToCurrency = "USD", Units = 1_000 }));
    }

    [Fact]
    public void ShortPosition_NeedsMargin_EarnsWhenThePriceFalls_AndClosesTheNextDay()
    {
        var game = market.Start();
        var request = new OrderRequest { Side = OrderSide.Short, Symbol = "AAPL", Units = 50 };
        Assert.Throws<GameRuleException>(() => game.Place(request));
        game.SetMargin(true);
        game.Place(request);
        game.CloseDay(market.NextDay());
        var before = game.State.BrokerValueAtClose;
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1)));
        Assert.Throws<GameRuleException>(() => game.SetMargin(false));

        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.Place(new OrderRequest { Side = OrderSide.Cover, Symbol = "AAPL", Units = 50 });
        game.CloseDay(market.NextDay(Bars("AAPL", 180, 180, 180, 180)));
        Assert.Empty(game.State.Shorts);
        Assert.InRange(game.State.BrokerValueAtClose - before, 980, 1_005);
        Assert.InRange(game.State.Taxes.ShortGains, 900, 960);
    }

    [Fact]
    public void MarginAccount_BuysMoreThanItsMoney_AndIsSoldWhenItFallsTooFar()
    {
        var game = market.Start();
        game.SetMargin(true);
        var money = game.State.Cash["USD"];
        game.Place(Buy("AAPL", Math.Floor(money * 1.9m / 200)));
        game.CloseDay(market.NextDay());
        Assert.True(game.State.Cash["USD"] < 0);
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 40)));

        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        game.CloseDay(market.NextDay(Bars("AAPL", 125, 125, 125, 125)));
        Assert.Empty(game.State.Positions);
        Assert.Contains(game.Entries, entry => entry.Text.StartsWith("Margin call", StringComparison.Ordinal));
        Assert.True(game.State.Cash["USD"] > 0);
    }

    [Fact]
    public void BoughtCall_IsPaidOutAtExpiry_AndCanLoseEverything()
    {
        var game = market.Start();
        var expiry = game.OptionsOf("AAPL", null).Expiries[0];
        Assert.Equal(new DateOnly(2027, 1, 15), expiry);
        var call = new OptionContract(OptionKind.Call, 200, expiry);
        game.Place(Buy("AAPL", 2) with { Option = call });
        game.Place(Buy("AAPL", 1) with { Option = call with { Kind = OptionKind.Put } });
        game.CloseDay(market.NextDay());
        Assert.Equal(2, game.State.Options.Count);
        Assert.InRange(game.State.Options[0].Price, 3, 6);

        market.CloseUntil(game, new DateOnly(2027, 1, 14));
        game.CloseDay(market.NextDay(Bars("AAPL", 220, 220, 220, 220)));
        Assert.Empty(game.State.Options);
        Assert.Contains(game.Entries, entry => entry.Kind == "option" && entry.Amount == 4_000);
        Assert.Contains(game.Entries, entry => entry.Text.StartsWith("Expired worthless", StringComparison.Ordinal));
    }

    [Fact]
    public void WrittenOptions_NeedSharesOrCash()
    {
        var game = WithShares("AAPL", 60);
        var chain = game.OptionsOf("AAPL", null);
        var call = new OptionContract(OptionKind.Call, 200, chain.Expiry);
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1) with { Option = call }));

        game = WithShares("AAPL", 100);
        game.Place(Sell("AAPL", 1) with { Option = call });
        market.CloseUntil(game, new DateOnly(2027, 1, 8));
        Assert.True(game.State.Options.Single().Written);
        // The shares cover the call now.
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 100)));
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1) with { Option = call }));
        // A written put needs the cash to buy the shares with: 20,000 dollars are not there.
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1) with { Option = call with { Kind = OptionKind.Put } }));
    }

    [Theory]
    [InlineData("AAPL", -5)]
    [InlineData("AAPL", 0)]
    [InlineData("AAPL", 0.001)]
    [InlineData("CL=F", 1)]
    [InlineData("NOPE", 1)]
    public void ImpossibleOrders_AreRefused(string symbol, double units) =>
        Assert.Throws<GameRuleException>(() => market.Start().Place(Buy(symbol, (decimal)units)));

    [Fact]
    public void ImpossiblePrices_AreRefused()
    {
        var game = WithShares("AAPL", 10);
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { Type = OrderType.Limit }));
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { Type = OrderType.Limit, LimitPrice = -1 }));
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { Type = OrderType.Limit, LimitPrice = decimal.MaxValue }));
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1) with { Type = OrderType.Stop, StopPrice = 210 }));
        Assert.Throws<GameRuleException>(() => game.Place(Sell("AAPL", 1) with { Type = OrderType.TrailingStop, TrailShare = 0 }));
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", decimal.MaxValue)));
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { StopLoss = 250 }));
        var chain = game.OptionsOf("AAPL", null);
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { Option = new OptionContract(OptionKind.Call, 1, chain.Expiry) }));
        Assert.Throws<GameRuleException>(() => game.Place(Buy("AAPL", 1) with { Option = new OptionContract(OptionKind.Call, 200, new DateOnly(2027, 1, 5)) }));
    }

    [Fact]
    public void SplitShares_KeepTheirValue_AndSoDoTheOrders()
    {
        var game = WithShares("AAPL", 100);
        game.Place(Sell("AAPL", 100) with { Type = OrderType.Stop, StopPrice = 160 });
        market.CloseUntil(game, new DateOnly(2027, 1, 3));
        var before = game.State.BrokerValueAtClose;
        game.CloseDay(market.NextDay(Bars("AAPL", 50, 50, 50, 50), new() { ["AAPL"] = 4 }));
        Assert.Equal(400, UnitsOf(game, "AAPL"));
        Assert.Equal((400m, 40m), (game.State.Orders[0].Units, game.State.Orders[0].StopPrice!.Value));
        Assert.InRange(game.State.BrokerValueAtClose - before, 0, 1);
    }

    [Fact]
    public void RequestSentTwice_CountsOnce()
    {
        var game = market.Start();
        var request = Guid.NewGuid();
        Assert.True(game.IsNewRequest(request));
        Assert.False(game.IsNewRequest(request));
        Assert.True(game.IsNewRequest(Guid.NewGuid()));
    }
}
