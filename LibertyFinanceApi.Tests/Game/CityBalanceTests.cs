using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Rules;
using Xunit.Abstractions;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>
/// Plays the same simple strategy in every city for ten years: all money into a world ETF that grows by 6% and
/// pays 1.5% dividends, sold at the end. No city may be the clever choice on its own.
/// </summary>
public sealed class CityBalanceTests(ITestOutputHelper output)
{
    private const decimal YearlyGrowth = 0.06m, QuarterlyDividend = 0.015m / 4;
    private const int Years = 10;

    private static decimal FreedomAfterTenYears(City city, Level level, bool invests = true, bool buysHome = false)
    {
        var market = new TestMarket();
        var game = market.Start(city.Id, level.Id, "USD");
        game.State.ReinvestDividends = true;
        var last = TestMarket.FirstClose.AddYears(Years);
        var daily = (decimal)Math.Pow(1 + (double)YearlyGrowth, 1 / 365.0);
        while (market.Day < last)
        {
            var day = market.Day.AddDays(1);
            // Invests until the ETF pays for the first home with the largest mortgage, then sells it and buys the home three days later.
            var savesForHome = false;
            if (buysHome && game.State.Homes.Count == 0 && day is { Day: 2 or 5 })
            {
                var offer = game.OfferFor(Catalog.Homes[0]);
                var view = game.ToView();
                var needed = (offer.Price - offer.LargestMortgage + offer.BuyingCosts + 2 * city.LivingCostsPerYear / 12) * market.Dollars[city.Currency] * 1.03m;
                savesForHome = view.BrokerValue > needed;
                if (view.Cash > needed) game.BuyHome(offer.Type, offer.LargestMortgage);
                else if (savesForHome && day.Day == 2 && game.State.Positions.Count > 0)
                    game.Place(new OrderRequest { Side = OrderSide.Sell, Symbol = "VT", Units = game.State.Positions[0].Units });
            }
            if (invests && !savesForHome && day is { Day: 2 } && day < last.AddDays(-40))
            {
                // Everything but two months of costs goes into the ETF.
                var view = game.ToView();
                var free = view.AvailableFunds - 2 * city.LivingCostsPerYear / 12 * market.Dollars[city.Currency];
                if (free > 50) game.Place(new OrderRequest { Side = OrderSide.Buy, Symbol = "VT", Amount = Math.Round(free, 2) });
            }
            if (invests && day == new DateOnly(last.Year, 12, 15) && game.State.Positions.Count > 0)
                game.Place(new OrderRequest { Side = OrderSide.Sell, Symbol = "VT", Units = game.State.Positions[0].Units });
            var price = market.Prices["VT"] * daily;
            var dividends = day is { Day: 15 } && day.Month % 3 == 0 ? new[] { new Dividend("VT", day, price * QuarterlyDividend) } : [];
            game.CloseDay(market.NextDay(new() { ["VT"] = TestMarket.Flat(price) }, null, dividends));
        }
        return game.Snapshots[^1].Freedom;
    }

    [Fact]
    public void NoCity_WinsOnItsOwn()
    {
        var results = Cities.All.Select(city => (city, Freedom: FreedomAfterTenYears(city, Levels.Get("normal")))).ToList();
        var average = results.Average(result => result.Freedom);
        foreach (var (city, freedom) in results.OrderByDescending(result => result.Freedom))
        {
            var net = city.IncomeTax.NetOf(city.Salary);
            output.WriteLine($"{city.Name,-12} {freedom,6:0.00}  gross {city.Salary,10:0} net {net,10:0} costs {city.LivingCostsPerYear,10:0} left {net / city.LivingCostsPerYear - 1,6:P0}");
        }
        output.WriteLine("Average " + average.ToString("0.00"));
        Assert.All(results, result => Assert.True(Math.Abs(result.Freedom / average - 1) < 0.08m, result.city.Name + " ends at " + result.Freedom + ", the average is " + average));
    }

    [Fact]
    public void BuyingAHome_HelpsAboutAsMuchInEveryCity()
    {
        // Home prices differ far more between the cities than salaries do, so the band is wider.
        var results = Cities.All.Select(city => (city, Freedom: FreedomAfterTenYears(city, Levels.Get("relaxed"), buysHome: true))).ToList();
        var average = results.Average(result => result.Freedom);
        foreach (var (city, freedom) in results.OrderByDescending(result => result.Freedom)) output.WriteLine($"home {city.Name,-12} {freedom,6:0.00}");
        output.WriteLine("home average " + average.ToString("0.00"));
        Assert.All(results, result => Assert.True(Math.Abs(result.Freedom / average - 1) < 0.25m, result.city.Name + " ends at " + result.Freedom + ", the average is " + average));
    }

    [Fact]
    public void Levels_GetHarderOneByOne_AndIdleMoneyMeltsWhenRich()
    {
        var berlin = Cities.Get("berlin");
        var results = Levels.All.Select(level => (level, Invested: FreedomAfterTenYears(berlin, level), Idle: FreedomAfterTenYears(berlin, level, invests: false))).ToList();
        foreach (var (level, invested, idle) in results) output.WriteLine($"{level.Id,-8} start {level.StartYears - level.DebtYears,5:0.00} invested {invested,6:0.00} idle {idle,6:0.00}");
        Assert.Equal(results.OrderByDescending(result => result.Invested).Select(result => result.level.Id), results.Select(result => result.level.Id));
        // The richest live beyond their pay: without investing they lose money, and even with it they grow slowest.
        Assert.True(results[0].Idle < results[0].level.StartYears);
        Assert.All(results, result => Assert.True(result.Invested > result.level.StartYears - result.level.DebtYears, result.level.Id));
    }
}
