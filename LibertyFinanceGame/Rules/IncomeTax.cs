namespace LibertyFinanceGame.Rules;

/// <summary>From this amount on, each further unit is taxed at this rate, up to the next band.</summary>
public sealed record TaxBand(decimal From, decimal Rate);

public static class TaxBands
{
    /// <summary>Bands written as pairs: From(0, 0m, 12_570, 0.20m) taxes nothing up to 12,570 and 20% above.</summary>
    public static TaxBand[] From(params decimal[] pairs) =>
        Enumerable.Range(0, pairs.Length / 2).Select(index => new TaxBand(pairs[index * 2], pairs[index * 2 + 1])).ToArray();

    /// <summary>One rate for everything.</summary>
    public static TaxBand[] Flat(decimal rate) => [new TaxBand(0, rate)];

    public static readonly TaxBand[] None = [];

    /// <summary>The tax on an amount: each band's rate on the part inside it.</summary>
    public static decimal TaxOn(this TaxBand[] bands, decimal amount)
    {
        decimal tax = 0;
        for (var index = 0; index < bands.Length && amount > bands[index].From; index++)
        {
            var upTo = index + 1 < bands.Length ? Math.Min(amount, bands[index + 1].From) : amount;
            tax += (upTo - bands[index].From) * bands[index].Rate;
        }
        return tax;
    }
}

/// <summary>A social security contribution of the employee, on the salary between Floor and Ceiling, with RateAbove beyond it.</summary>
public sealed record Contribution(decimal Rate, decimal? Ceiling = null, decimal Floor = 0, decimal RateAbove = 0);

/// <summary>
/// One income tax (national, regional, local). It taxes Share of the salary, less the contributions when
/// they are deductible, less Deduction. Multiplier: Swiss cantons and cities take a multiple of the basic tax.
/// </summary>
public sealed record TaxSchedule(decimal Deduction, TaxBand[] Bands, decimal Multiplier = 1, bool AfterContributions = true, decimal Share = 1);

/// <summary>Taken off the tax. It shrinks by PhaseOutRate for each unit of salary above PhaseOutFrom.</summary>
public sealed record TaxCredit(decimal Amount, decimal PhaseOutFrom = 0, decimal PhaseOutRate = 0);

/// <summary>What a single employee without children pays on a yearly salary.</summary>
public sealed record IncomeTax(Contribution[] Contributions, TaxSchedule[] Schedules, TaxCredit[] Credits)
{
    public static readonly IncomeTax None = new([], [], []);

    public decimal ContributionsOn(decimal gross) => Contributions.Sum(contribution =>
    {
        var ceiling = contribution.Ceiling ?? decimal.MaxValue;
        return Math.Max(0, Math.Min(gross, ceiling) - contribution.Floor) * contribution.Rate
            + Math.Max(0, gross - ceiling) * contribution.RateAbove;
    });

    public decimal TaxOn(decimal gross)
    {
        var contributions = ContributionsOn(gross);
        var tax = Schedules.Sum(schedule =>
        {
            var taxable = (gross - (schedule.AfterContributions ? contributions : 0)) * schedule.Share - schedule.Deduction;
            return schedule.Bands.TaxOn(Math.Max(0, taxable)) * schedule.Multiplier;
        });
        var credits = Credits.Sum(credit => Math.Max(0, credit.Amount - Math.Max(0, gross - credit.PhaseOutFrom) * credit.PhaseOutRate));
        return Math.Max(0, tax - credits);
    }

    public decimal NetOf(decimal gross) => gross - ContributionsOn(gross) - TaxOn(gross);
}
