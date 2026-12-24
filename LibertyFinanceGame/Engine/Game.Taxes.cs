using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>The taxes of the running year so far, in the city's currency.</summary>
public sealed record TaxBill(decimal Gains, decimal Income, decimal Wealth, bool IsTrader, decimal LossesLeft)
{
    public decimal Total => Gains + Income + Wealth;
}

public sealed partial class Game
{
    private void BookGain(AssetType type, int daysHeld, decimal gain)
    {
        var isLong = daysHeld >= city.CapitalTaxes.LongAfterDays;
        gain = Math.Round(gain, 4);
        if (type is AssetType.Crypto)
        {
            if (isLong) state.Taxes.CryptoLongGains += gain;
            else state.Taxes.CryptoShortGains += gain;
        }
        else if (isLong) state.Taxes.LongGains += gain;
        else state.Taxes.ShortGains += gain;
    }

    /// <summary>What the year would cost if it ended now. Losses lower the gains, whatever they come from; unused ones go to the next year.</summary>
    private TaxBill TaxBill()
    {
        var taxes = state.Taxes;
        var rules = city.CapitalTaxes;
        // Gains taxed by the same bands share them, with their allowance.
        var groups = new List<(TaxBand[] Bands, decimal Gain)>();
        foreach (var (bands, gain) in new[]
                 {
                     (rules.ShortGains, taxes.ShortGains), (rules.LongGains, taxes.LongGains),
                     (rules.CryptoShortGains, taxes.CryptoShortGains), (rules.CryptoLongGains, taxes.CryptoLongGains),
                 })
        {
            var index = groups.FindIndex(group => group.Bands.SequenceEqual(bands));
            if (index < 0) groups.Add((bands, gain));
            else groups[index] = (bands, groups[index].Gain + gain);
        }

        var losses = taxes.CarriedLosses - groups.Where(group => group.Gain < 0).Sum(group => group.Gain);
        var allGains = groups.Sum(group => group.Gain);
        decimal gainsTax = 0;
        foreach (var (bands, gain) in groups.Where(group => group.Gain > 0 && group.Bands.Length > 0))
        {
            var covered = Math.Min(losses, gain);
            losses -= covered;
            gainsTax += bands.TaxOn(gain - covered);
        }

        var isTrader = false;
        if (rules.TraderRate is decimal traderRate && allGains > 0)
        {
            var wealth = Math.Max(BrokerValue / DollarsPerCity, city.Salary);
            isTrader = taxes.Turnover > CapitalTaxes.TraderTurnover * wealth;
            if (isTrader) gainsTax = Math.Max(0, allGains - taxes.CarriedLosses) * traderRate;
        }

        // Taxes already kept back abroad count, but never bring money back.
        var incomeTax = Math.Max(0, rules.Dividends.TaxOn(Math.Max(0, taxes.Income)) - taxes.Withheld);
        return new TaxBill(Math.Round(gainsTax, 2), Math.Round(incomeTax, 2), Math.Round(taxes.WealthTax, 2), isTrader, Math.Round(losses, 2));
    }

    private decimal DollarsPerCity => market.DollarsOf(city.Currency);

    /// <summary>One day of the city's wealth tax and of the level's levy, on what is owned today.</summary>
    private void AccrueWealthTax()
    {
        var investments = Math.Max(0, BrokerValue / DollarsPerCity);
        // The home one lives in is left out, as most tax offices do.
        var wealth = Math.Max(0, investments - (state.Loan?.Balance ?? 0)
            + state.Homes.Where(home => !home.LivedIn).Sum(home => HomeValue(home) - home.Mortgage) + state.Cars.Sum(CarValue) + state.Watches.Sum(WatchValue));
        var tax = wealth * level.WealthLevy;
        if (city.CapitalTaxes.WealthTax is { } rules) tax += rules.Bands.TaxOn(rules.Base is WealthBase.NetWorth ? wealth : investments);
        state.Taxes.WealthTax += Math.Round(tax / 365, 4);
    }

    /// <summary>On the last day of the year: pays the taxes and starts a new year.</summary>
    private void PayYearlyTaxes()
    {
        var bill = TaxBill();
        Live("tax", "Tax on gains" + (bill.IsTrader ? ", as a professional trader" : ""), -bill.Gains);
        Live("tax", "Tax on dividends, interest and rents", -bill.Income);
        Live("tax", "Wealth taxes", -bill.Wealth);
        state.Taxes = new TaxYear { CarriedLosses = bill.LossesLeft };
    }
}
