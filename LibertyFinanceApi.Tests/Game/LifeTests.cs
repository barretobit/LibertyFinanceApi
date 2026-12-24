using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Rules;
using PlayedGame = LibertyFinanceGame.Engine.Game;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>Days, months, taxes, homes, cars and trouble.</summary>
public sealed class LifeTests
{
    private readonly TestMarket market = new();
    private static readonly DateOnly EndOfJanuary = new(2027, 1, 31);

    private void Buy(PlayedGame game, string symbol, decimal units)
    {
        game.Place(new OrderRequest { Side = OrderSide.Buy, Symbol = symbol, Units = units });
        while (game.State.Positions.All(position => position.Symbol != symbol)) game.CloseDay(market.NextDay());
    }

    private static decimal Total(PlayedGame game, string kind) => game.Entries.Where(entry => entry.Kind == kind).Sum(entry => entry.Amount ?? 0);

    [Fact]
    public void MonthEnd_PaysTheSalary_AndTheBills()
    {
        var game = market.Start("berlin", currency: "EUR");
        var budget = game.MonthlyBudget();
        market.CloseUntil(game, EndOfJanuary);

        Assert.Equal(budget.NetSalary, Total(game, "salary"));
        Assert.Equal(-budget.Rent, Total(game, "rent"));
        Assert.Equal(-budget.Living, Total(game, "living"));
        Assert.InRange(budget.NetSalary, 47_500 / 12m * 0.55m, 47_500 / 12m * 0.7m);
        Assert.True(budget.Left > 0);
        // Salary and bills are no result of investing: only the interest is.
        Assert.InRange(game.State.ReturnIndex, 1, 1.003m);
    }

    [Fact]
    public void FirstMonth_CountsOnlyTheDaysPlayed()
    {
        market.NextDay();
        while (market.Day < new DateOnly(2027, 1, 21)) market.NextDay();
        var game = market.Start("berlin", currency: "EUR");
        market.CloseUntil(game, EndOfJanuary);
        Assert.Equal(Math.Round(game.MonthlyBudget().NetSalary * 10 / 31, 2), Total(game, "salary"));
    }

    [Fact]
    public void TodayChange_IsMeasuredInTheCurrencyOfTheAccount()
    {
        var game = market.Start("berlin", currency: "EUR");
        market.Dollars["EUR"] *= 1.02m;
        var view = new PlayedGame(game.State, market.Live(), DateTime.UtcNow).ToView();
        // Euros in an account in euros are worth the same, whatever the dollar does.
        Assert.InRange(view.TodayChange, -0.01m, 0.01m);
    }

    [Fact]
    public void ReturnShare_MovesWithLivePrices_AndIsTheSameOnceTheDayCloses()
    {
        var game = market.Start("berlin");
        game.Place(new OrderRequest { Side = OrderSide.Buy, Symbol = "AAPL", Units = 20 });
        game.CloseDay(market.NextDay());
        market.Prices["AAPL"] = 220;
        var live = new PlayedGame(game.State, market.Live(), DateTime.UtcNow).ToView().ReturnShare;
        Assert.True(live > game.ToView().ReturnShare);
        game.CloseDay(market.NextDay());
        Assert.InRange(game.ToView().ReturnShare, live - 0.0005m, live + 0.0005m);
    }

    [Fact]
    public void EverybodyHasTheSameSurprises()
    {
        for (var month = 1; month <= 12; month++) Assert.Equal(Surprises.Of(2027, month), Surprises.Of(2027, month));
        Assert.True(Enumerable.Range(1, 12).Select(month => Surprises.Of(2027, month).Text).Distinct().Count() > 3);
    }

    [Fact]
    public void Dividends_AreForWhoHeldTheShareBefore_AndForeignStatesKeepAPart()
    {
        var game = market.Start("berlin");
        Buy(game, "AAPL", 10);
        var exDay = new DateOnly(2027, 1, 5);
        market.CloseUntil(game, new DateOnly(2027, 1, 4));
        game.CloseDay(market.NextDay(null, null, new Dividend("AAPL", exDay, 1), new Dividend("VT", exDay, 1)));
        var dividend = Assert.Single(game.Entries, entry => entry.Kind == "dividend");
        Assert.Equal(8.50m, dividend.Amount);

        var late = market.Start("berlin");
        Buy(late, "AAPL", 10);
        late.CloseDay(market.NextDay(null, null, new Dividend("AAPL", late.State.Positions[0].Lots[0].OpenedOn, 1)));
        Assert.DoesNotContain(late.Entries, entry => entry.Kind == "dividend");
    }

    [Fact]
    public void Gains_AreTaxedAtTheEndOfTheYear_AsTheCityDoes()
    {
        decimal TaxIn(string city)
        {
            var place = new TestMarket();
            var game = place.Start(city);
            game.Place(new OrderRequest { Side = OrderSide.Buy, Symbol = "VT", Units = 150 });
            game.CloseDay(place.NextDay());
            place.Prices["VT"] = 200;
            game.Place(new OrderRequest { Side = OrderSide.Sell, Symbol = "VT", Units = 150 });
            place.CloseUntil(game, new DateOnly(2027, 1, 5));
            Assert.Empty(game.State.Positions);
            place.CloseUntil(game, new DateOnly(2027, 12, 31));
            Assert.Equal(0, game.State.Taxes.ShortGains);
            return game.Entries.Where(entry => entry.Text.StartsWith("Tax on gains", StringComparison.Ordinal)).Sum(entry => entry.Amount ?? 0);
        }
        // About 15,000 dollars: 14,040 euros, less the German allowance of 1,000, at 26.375%.
        Assert.InRange(TaxIn("berlin"), -3_460, -3_400);
        Assert.Equal(0, TaxIn("singapore"));
        Assert.Equal(0, TaxIn("dubai"));
    }

    [Fact]
    public void Losses_LowerTheGainsOfTheNextYear()
    {
        var game = market.Start("berlin");
        Buy(game, "VT", 100);
        market.Prices["VT"] = 50;
        game.Place(new OrderRequest { Side = OrderSide.Sell, Symbol = "VT", Units = 100 });
        market.CloseUntil(game, new DateOnly(2027, 12, 31));
        Assert.InRange(game.State.Taxes.CarriedLosses, 4_650, 4_750);
        Assert.DoesNotContain(game.Entries, entry => entry.Text.StartsWith("Tax on gains", StringComparison.Ordinal));
    }

    [Fact]
    public void Home_ReplacesTheRent_AndTheMortgageShrinks()
    {
        var game = market.Start("berlin", "easy", "EUR");
        var offer = game.OfferFor(Catalog.Homes[0]);
        Assert.Throws<GameRuleException>(() => game.BuyHome("starter", offer.LargestMortgage + 1));
        Assert.Throws<GameRuleException>(() => game.BuyHome("starter", -1));
        var before = game.ToView().NetWorth;
        game.BuyHome("starter", offer.LargestMortgage);
        var home = game.State.Homes.Single();
        Assert.True(home.LivedIn);
        Assert.Equal(before - offer.BuyingCosts, game.ToView().NetWorth, 0);
        Assert.Equal(0, game.MonthlyBudget().Rent);
        Assert.Throws<GameRuleException>(() => game.SellHome(home.Id));

        market.CloseUntil(game, new DateOnly(2027, 12, 31));
        Assert.True(home.Mortgage < offer.LargestMortgage);
        // Germany's average rise, not a lucky one.
        Assert.InRange(game.OfferFor(Catalog.Homes[0]).Price / offer.Price - 1, Cities.Get("berlin").Housing.Growth - 0.001m, Cities.Get("berlin").Housing.Growth + 0.001m);
        game.SellHome(home.Id);
        Assert.Empty(game.State.Homes);
    }

    [Fact]
    public void Cars_LoseValue_AndNobodyBuysThemOnCredit()
    {
        var game = market.Start("berlin", "relaxed", "EUR");
        game.SetMargin(true);
        Assert.Throws<GameRuleException>(() => game.BuyCar("porsche-911"));
        var before = game.MonthlyBudget().Cars;
        game.BuyCar("volkswagen-golf");
        Assert.Equal(0, before);
        Assert.InRange(game.MonthlyBudget().Cars, 200, 500);
        var car = game.State.Cars.Single();
        Assert.Throws<GameRuleException>(() => game.SellCar(car.Id));
        market.CloseUntil(game, new DateOnly(2027, 12, 31));
        Assert.InRange(game.ToView().Cars[0].Value, car.Paid * 0.80m, car.Paid * 0.82m);
    }

    [Fact]
    public void HopelessDebt_EndsTheGame()
    {
        var game = market.Start("new-york", "extreme");
        // Nothing earns while a debt grows that no salary can carry.
        game.State.Cash["USD"] = -80_000;
        game.CloseDay(market.NextDay());
        Assert.True(game.State.Bankrupt);
        Assert.Contains(game.Entries, entry => entry.Kind == "bankrupt");
        Assert.Throws<GameRuleException>(() => game.Place(new OrderRequest { Side = OrderSide.Buy, Symbol = "VT", Units = 1 }));
        var last = game.State.LastDay;
        game.CloseDay(market.NextDay());
        Assert.Equal(last, game.State.LastDay);
    }

    [Fact]
    public void SavingsPlan_BuysEveryMonth()
    {
        var game = market.Start("berlin", currency: "EUR");
        game.AddPlan("VT", 200, weekly: false);
        market.CloseUntil(game, new DateOnly(2027, 3, 31));
        var lots = game.State.Positions.Single().Lots;
        Assert.Equal(3, lots.Count);
        Assert.InRange(lots.Sum(lot => lot.Units * lot.Price), 600 * 1.068m * 0.99m, 600 * 1.068m);
    }

    [Fact]
    public void SavedGame_IsTheSameAfterReadingItAgain()
    {
        var game = market.Start("zurich", "easy", "CHF");
        game.SetMargin(true);
        Buy(game, "AAPL", 100);
        game.Place(new OrderRequest { Side = OrderSide.Sell, Symbol = "AAPL", Units = 1, Option = new OptionContract(OptionKind.Call, 200, game.OptionsOf("AAPL", null).Expiry) });
        game.Place(new OrderRequest { Side = OrderSide.Short, Symbol = "VT", Units = 5 });
        game.AddPlan("NESN.SW", 100, true);
        game.BuyWatch("rolex-datejust");
        game.BuyCar("renault-5");
        market.CloseUntil(game, EndOfJanuary);

        var json = GameStore.Serialize(game.State);
        var again = GameStore.Deserialize(json);
        Assert.Equal(json, GameStore.Serialize(again));
        var market2 = market.Live();
        Assert.Equal(new PlayedGame(game.State, market2, DateTime.UtcNow).ToView().NetWorth, new PlayedGame(again, market2, DateTime.UtcNow).ToView().NetWorth);
    }

    /// <summary>Tries thousands of random actions while no price moves: whoever ends up richer than their salary and interest found a way to cheat.</summary>
    [Fact]
    public void RandomActions_NeverMakeMoneyOutOfNothing()
    {
        string[] symbols = ["VT", "AAPL", "NESN.SW", "SHEL.L", "BTC-USD", "GC=F"];
        string[] currencies = ["USD", "EUR", "GBP", "CHF", "JPY"];
        var accepted = 0;
        Parallel.For(1, 41, seed =>
        {
            var random = new Random(seed);
            var place = new TestMarket();
            var level = Levels.All[seed % Levels.All.Length].Id;
            var city = Cities.All[seed % Cities.All.Length].Id;
            var game = place.Start(city, level);
            var idle = new TestMarket();
            var lazy = idle.Start(city, level);
            for (var day = 0; day < 150; day++)
            {
                for (var action = 0; action < 6; action++)
                {
                    try
                    {
                        var symbol = symbols[random.Next(symbols.Length)];
                        var price = place.Prices[symbol];
                        var type = (OrderType)random.Next(5);
                        var side = (OrderSide)random.Next(4);
                        var near = price * (decimal)(0.98 + random.NextDouble() * 0.04);
                        switch (random.Next(8))
                        {
                            case 0: game.SetMargin(random.Next(2) == 0); break;
                            case 1: game.Place(new OrderRequest { Side = OrderSide.Exchange, Symbol = currencies[random.Next(5)], ToCurrency = currencies[random.Next(5)], Units = random.Next(1, 5_000) }); break;
                            case 2 when game.State.Orders.Count > 0: game.Cancel(game.State.Orders[random.Next(game.State.Orders.Count)].Id); break;
                            case 3: game.BuyWatch(Catalog.Watches[random.Next(5)].Id); break;
                            case 4 when game.State.Watches.Count > 0: game.SellWatch(game.State.Watches[0].Id); break;
                            default:
                                game.Place(new OrderRequest
                                {
                                    Side = side, Symbol = symbol, Type = type, Units = (decimal)random.NextDouble() * 15_000 / price, LimitPrice = near, StopPrice = near,
                                    TrailShare = 0.05m, TakeProfit = random.Next(4) == 0 ? price * 1.05m : null, StopLoss = random.Next(4) == 0 ? price * 0.95m : null,
                                });
                                break;
                        }
                        Interlocked.Increment(ref accepted);
                    }
                    catch (GameRuleException)
                    {
                    }
                }
                // Shares are split at random: that changes nothing either.
                var splits = random.Next(30) == 0 ? new Dictionary<string, decimal> { ["AAPL"] = 2 } : null;
                if (splits is not null) place.Prices["AAPL"] /= 2;
                game.CloseDay(place.NextDay(null, splits));
                lazy.CloseDay(idle.NextDay());

                Assert.All(game.State.Positions.Concat(game.State.Shorts).SelectMany(position => position.Lots), lot => Assert.True(lot.Units > 0));
                Assert.DoesNotContain(game.State.Positions, position => game.State.Shorts.Any(other => other.Symbol == position.Symbol));
                // Other currencies earn at most 5% a year.
                var most = lazy.State.NetWorthAtClose + Math.Max(10_000, lazy.State.NetWorthAtClose) * 0.05m * (day + 1) / 365 + 5;
                Assert.True(game.State.NetWorthAtClose <= most, $"Seed {seed}, day {day}: {game.State.NetWorthAtClose} instead of at most {most}");
                Assert.True(game.State.ReturnIndex <= 1 + 0.05m * (day + 1) / 365 + 0.001m, $"Seed {seed}, day {day}: return index {game.State.ReturnIndex}");
            }
        });
        Assert.True(accepted > 5_000, "Only " + accepted + " actions were allowed.");
    }

    /// <summary>The same with wild prices, options, homes and loans: whatever happens, the books stay in order.</summary>
    [Fact]
    public void RandomLives_NeverBreakTheBooks()
    {
        string[] symbols = ["VT", "AAPL", "NESN.SW", "BTC-USD"];
        var bankrupt = 0;
        Parallel.For(1, 61, seed =>
        {
            var random = new Random(seed);
            var place = new TestMarket();
            var game = place.Start(Cities.All[seed % Cities.All.Length].Id, Levels.All[seed % Levels.All.Length].Id, Broker.Currencies[seed % Broker.Currencies.Length]);
            for (var day = 0; day < 300 && !game.State.Bankrupt; day++)
            {
                for (var action = 0; action < 5; action++)
                {
                    try
                    {
                        var symbol = symbols[random.Next(symbols.Length)];
                        var price = place.Prices[symbol];
                        switch (random.Next(10))
                        {
                            case 0: game.SetMargin(true); break;
                            case 1: game.BuyHome(Catalog.Homes[random.Next(3)].Id, game.OfferFor(Catalog.Homes[random.Next(3)]).LargestMortgage); break;
                            case 2 when game.State.Homes.Count > 0 && random.Next(20) == 0: game.SellHome(game.State.Homes[0].Id); break;
                            case 3 when game.State.Homes.Count > 0: game.MoveInto(game.State.Homes[^1].Id); break;
                            case 4 when symbol != "BTC-USD":
                                var chain = game.OptionsOf(symbol, null);
                                var contract = new OptionContract((OptionKind)random.Next(2), chain.Quotes[random.Next(chain.Quotes.Count)].Strike, chain.Expiries[random.Next(chain.Expiries.Count)]);
                                game.Place(new OrderRequest { Side = (OrderSide)random.Next(2), Symbol = symbol, Units = random.Next(1, 4), Option = contract });
                                break;
                            case 5: game.RepayLoan(500); break;
                            case 6 when game.State.Homes.Count > 0: game.RepayMortgage(game.State.Homes[0].Id, 1_000); break;
                            case 7: game.AddPlan(symbol, 100, true); break;
                            default:
                                game.Place(new OrderRequest
                                {
                                    Side = (OrderSide)random.Next(4), Symbol = symbol, Type = (OrderType)random.Next(5), Units = (decimal)random.NextDouble() * 40_000 / price,
                                    LimitPrice = price * 0.99m, StopPrice = price * (random.Next(2) == 0 ? 1.01m : 0.99m), TrailShare = 0.03m,
                                });
                                break;
                        }
                    }
                    catch (GameRuleException)
                    {
                    }
                }
                var bars = symbols.ToDictionary(symbol => symbol, symbol =>
                {
                    var open = place.Prices[symbol] * (decimal)Math.Exp((random.NextDouble() - 0.5) * 0.1);
                    var close = open * (decimal)Math.Exp((random.NextDouble() - 0.5) * 0.12);
                    return new Bar(Math.Round(open, 4), Math.Round(Math.Max(open, close) * 1.01m, 4), Math.Round(Math.Min(open, close) * 0.99m, 4), Math.Round(close, 4));
                });
                game.CloseDay(place.NextDay(bars, null, new Dividend(symbols[random.Next(3)], place.Day.AddDays(1), 0.2m)));

                var state = game.State;
                Assert.All(state.Positions.Concat(state.Shorts).SelectMany(position => position.Lots), lot => Assert.True(lot.Units > 0));
                Assert.All(state.Homes, home => Assert.True(home.Mortgage >= 0));
                Assert.True(state.Homes.Count == 0 || state.Homes.Count(home => home.LivedIn) <= 1);
                Assert.True(state.ReturnIndex > 0);
                // Every written call is covered by shares.
                foreach (var written in state.Options.Where(option => option.Written && option.Contract.Kind is OptionKind.Call).GroupBy(option => option.Symbol))
                    Assert.True(state.Positions.Single(position => position.Symbol == written.Key).Units >= written.Sum(option => option.Units), $"Seed {seed}, day {day}: a naked call");
                var view = game.ToView();
                Assert.InRange(view.Cash + view.Invested - view.BrokerValue, -0.02m, 0.02m);
            }
            if (game.State.Bankrupt) Interlocked.Increment(ref bankrupt);
            Assert.Equal(GameStore.Serialize(game.State), GameStore.Serialize(GameStore.Deserialize(GameStore.Serialize(game.State))));
        });
        Assert.InRange(bankrupt, 0, 50);
    }
}
