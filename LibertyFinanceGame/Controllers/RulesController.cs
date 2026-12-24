using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using LibertyFinanceGame.Rules;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceGame.Controllers;

/// <summary>A city on its card. Money is in the city's currency, per month unless the name says otherwise, for a normal level.</summary>
public sealed record CityCard(
    string Id, string Name, string Country, string Region, string Currency, decimal SalaryPerYear, decimal NetSalary, decimal Living, decimal HealthInsurance, decimal Rent, decimal Left,
    decimal LivingCostsPerYear, decimal FirstHomePrice, decimal FirstHomeArea, decimal HomeGrowth, decimal MortgageRate, decimal HomeUpkeep, decimal HomeBuyingCosts,
    decimal ShortGainsRate, decimal LongGainsRate, int LongAfterDays, decimal CryptoShortGainsRate, decimal CryptoLongGainsRate, decimal GainsAllowance, decimal DividendsRate, string? WealthTax, decimal? TraderRate,
    decimal DollarsPerUnit, IReadOnlyList<string> Notes);

public sealed record LevelCard(
    string Id, string Name, string Title, string Story, decimal StartYears, decimal DebtYears, decimal SalaryFactor, decimal LifestyleFactor, decimal BrokerFeeFactor, decimal WealthLevy, decimal SurpriseFactor);

public sealed record CarCard(string Id, string Brand, string Name, bool Electric, int Status);
public sealed record WatchCard(string Id, string Brand, string Name, int Status);
public sealed record HomeCard(string Id, string Name, bool Centre);

/// <summary>The broker's terms as rates, before the level's factor.</summary>
public sealed record BrokerTerms(
    IReadOnlyList<string> Currencies, decimal ExchangeFee, decimal OptionCommission, int OptionUnits, decimal ShareInitialMargin, decimal ShareMaintenanceMargin,
    decimal EtfInitialMargin, decimal EtfMaintenanceMargin, decimal ShortInitialMargin, decimal ShortMaintenanceMargin, decimal BorrowFee, decimal MarginMinimum, decimal PersonalLoanRate);

public sealed record RulesResponse(
    IReadOnlyList<LevelCard> Levels, IReadOnlyList<CityCard> Cities, IReadOnlyList<HomeCard> Homes, IReadOnlyList<CarCard> Cars, IReadOnlyList<WatchCard> Watches,
    BrokerTerms Broker, int RankedAfterDays, int GamesPerLevelAndMonth);

/// <summary>GET /game/rules: levels, cities, catalogs and the broker's terms. The pages show them and never work with rules of their own.</summary>
[Route("game/rules")]
public sealed class RulesController(MarketData marketData) : GameControllerBase
{
    [HttpGet]
    public async Task<RulesResponse> Get(CancellationToken cancellation)
    {
        var dollars = (await marketData.GetAsync(cancellation)).Latest?.Dollars;
        var share = Broker.MarginOf(AssetType.Stock);
        var etf = Broker.MarginOf(AssetType.Etf);
        return new RulesResponse(
            Levels.All.Select(level => new LevelCard(level.Id, level.Name, level.Title, level.Story, level.StartYears, level.DebtYears, level.SalaryFactor, level.LifestyleFactor,
                level.BrokerFeeFactor, level.WealthLevy, level.SurpriseFactor)).ToList(),
            Cities.All.Select(city => CardOf(city, dollars?.GetValueOrDefault(city.Currency) ?? 0)).ToList(),
            Catalog.Homes.Select(home => new HomeCard(home.Id, home.Name, home.Centre)).ToList(),
            Catalog.Cars.Select(car => new CarCard(car.Id, car.Brand, car.Name, car.Electric, car.Status)).ToList(),
            Catalog.Watches.Select(watch => new WatchCard(watch.Id, watch.Brand, watch.Name, watch.Status)).ToList(),
            new BrokerTerms(Broker.Currencies, Broker.ExchangeFee, Broker.OptionCommission, Broker.OptionUnits, share.Initial, share.Maintenance, etf.Initial, etf.Maintenance,
                Broker.ShortMargin.Initial, Broker.ShortMargin.Maintenance, Broker.BorrowFee, Broker.MarginMinimum, Levels.PersonalLoanRate),
            ScoreboardController.RankedAfterDays, GameService.GamesPerLevelAndMonth);
    }

    private static CityCard CardOf(City city, decimal dollars)
    {
        var netSalary = Math.Round(city.IncomeTax.NetOf(city.Salary) / 12, 0);
        var taxes = city.CapitalTaxes;
        var housing = city.Housing;
        return new CityCard(
            city.Id, city.Name, city.Country, city.Region, city.Currency, city.Salary, netSalary, city.LivingPerMonth, city.HealthInsurancePerMonth, city.RentPerMonth,
            netSalary - city.LivingCostsPerYear / 12, city.LivingCostsPerYear, housing.PricePerSquareMetre * housing.StarterArea, housing.StarterArea, housing.Growth, housing.MortgageRate,
            housing.Upkeep + housing.PropertyTax, housing.BuyingCosts, RateOn(taxes.ShortGains, city), RateOn(taxes.LongGains, city), taxes.LongAfterDays,
            RateOn(taxes.CryptoShortGains, city), RateOn(taxes.CryptoLongGains, city),
            taxes.ShortGains.Length > 1 && taxes.ShortGains[0].Rate == 0 ? taxes.ShortGains[1].From : 0, RateOn(taxes.Dividends, city), taxes.WealthTax?.Name, taxes.TraderRate, dollars, city.Notes);
    }

    /// <summary>The rate on the last unit of a gain as large as a year of living costs: what a good year costs.</summary>
    private static decimal RateOn(TaxBand[] bands, City city) => bands.LastOrDefault(band => band.From <= city.LivingCostsPerYear)?.Rate ?? 0;
}
