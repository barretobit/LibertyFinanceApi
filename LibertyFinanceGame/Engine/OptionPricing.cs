namespace LibertyFinanceGame.Engine;

/// <summary>What an option is worth, by the Black-Scholes formula.</summary>
public static class OptionPricing
{
    private const double MinimumVolatility = 0.12, MaximumVolatility = 2;
    /// <summary>Options cost more than the past moves alone would justify, most of all shortly before they expire.</summary>
    private const double Markup = 1.10, ShortTermMarkup = 0.25;

    public static decimal PriceOf(OptionContract contract, decimal spot, decimal volatility, decimal interestRate, DateOnly day)
    {
        var days = contract.Expiry.DayNumber - day.DayNumber;
        if (days <= 0) return ValueAtExpiry(contract, spot);
        var (first, second, years, _) = Terms(contract, spot, volatility, interestRate, days);
        var discountedStrike = (double)contract.Strike * Math.Exp(-(double)interestRate * years);
        var value = contract.Kind is OptionKind.Call
            ? (double)spot * Normal(first) - discountedStrike * Normal(second)
            : discountedStrike * Normal(-second) - (double)spot * Normal(-first);
        return Math.Max(0, (decimal)value);
    }

    /// <summary>How much the option moves when the share moves by one.</summary>
    public static decimal DeltaOf(OptionContract contract, decimal spot, decimal volatility, decimal interestRate, DateOnly day)
    {
        var days = contract.Expiry.DayNumber - day.DayNumber;
        if (days <= 0) return 0;
        var first = Terms(contract, spot, volatility, interestRate, days).First;
        return (decimal)(contract.Kind is OptionKind.Call ? Normal(first) : Normal(first) - 1);
    }

    public static decimal ValueAtExpiry(OptionContract contract, decimal spot) =>
        Math.Max(0, contract.Kind is OptionKind.Call ? spot - contract.Strike : contract.Strike - spot);

    /// <summary>The volatility the prices are made with.</summary>
    public static double MarketVolatility(decimal volatility, int days) =>
        Math.Clamp((double)volatility * (Markup + ShortTermMarkup * Math.Exp(-days / 30.0)), MinimumVolatility, MaximumVolatility);

    private static (double First, double Second, double Years, double Volatility) Terms(
        OptionContract contract, decimal spot, decimal volatility, decimal interestRate, int days)
    {
        var years = days / 365.0;
        var marketVolatility = MarketVolatility(volatility, days);
        var spread = marketVolatility * Math.Sqrt(years);
        var first = (Math.Log((double)(spot / contract.Strike)) + ((double)interestRate + marketVolatility * marketVolatility / 2) * years) / spread;
        return (first, first - spread, years, marketVolatility);
    }

    /// <summary>The normal distribution (Abramowitz and Stegun 26.2.17, error below 0.0000001).</summary>
    private static double Normal(double value)
    {
        var scale = 1 / (1 + 0.2316419 * Math.Abs(value));
        var tail = Math.Exp(-value * value / 2) / Math.Sqrt(2 * Math.PI)
            * scale * (0.319381530 + scale * (-0.356563782 + scale * (1.781477937 + scale * (-1.821255978 + scale * 1.330274429))));
        return value >= 0 ? 1 - tail : tail;
    }

    /// <summary>The third Fridays of the next three months, of the two quarters after them and of the January after next.</summary>
    public static IReadOnlyList<DateOnly> ExpiriesAfter(DateOnly day)
    {
        var month = new DateOnly(day.Year, day.Month, 1);
        var expiries = new SortedSet<DateOnly>();
        for (var ahead = 0; expiries.Count < 3; ahead++)
            if (ThirdFriday(month.AddMonths(ahead)) is var expiry && expiry.DayNumber - day.DayNumber >= MinimumDays) expiries.Add(expiry);
        var quarter = expiries.Max.AddMonths(1);
        for (var found = 0; found < 2; quarter = quarter.AddMonths(1))
            if (quarter.Month % 3 == 0) { expiries.Add(ThirdFriday(new DateOnly(quarter.Year, quarter.Month, 1))); found++; }
        expiries.Add(ThirdFriday(new DateOnly(expiries.Max.Year + 1, 1, 1)));
        return [.. expiries];
    }

    /// <summary>An option bought today runs for at least this long.</summary>
    public const int MinimumDays = 7;

    private static DateOnly ThirdFriday(DateOnly firstOfMonth) =>
        firstOfMonth.AddDays((DayOfWeek.Friday - firstOfMonth.DayOfWeek + 7) % 7 + 14);

    /// <summary>Round strikes around the price: six below, six above.</summary>
    public static IReadOnlyList<decimal> StrikesAround(decimal spot)
    {
        var rough = (double)spot * 0.025;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = (decimal)(magnitude * new[] { 1, 2, 2.5, 5, 10 }.First(candidate => candidate * magnitude >= rough));
        var middle = Math.Round(spot / step) * step;
        return Enumerable.Range(-6, 13).Select(index => middle + index * step).Where(strike => strike > 0).ToArray();
    }
}
