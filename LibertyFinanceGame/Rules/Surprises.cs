namespace LibertyFinanceGame.Rules;

/// <summary>Months: what it costs (negative) or brings, in months of living costs.</summary>
public sealed record Surprise(string Text, decimal Months);

/// <summary>
/// Something happens every month. Everybody has the same surprise in the same month, so luck decides no
/// ranking and starting over does not help. Together they cost a little: life does.
/// </summary>
public static class Surprises
{
    private static readonly Surprise[] All =
    [
        new("A quiet month", 0),
        new("The dentist found something", -0.35m),
        new("Bonus for a good project", 0.5m),
        new("The washing machine gave up", -0.3m),
        new("A quiet month", 0),
        new("Tax refund from last year", 0.3m),
        new("Best friend's wedding abroad", -0.45m),
        new("Sold old furniture online", 0.1m),
        new("Laptop fell off the table", -0.4m),
        new("A quiet month", 0),
        new("Overtime paid out", 0.25m),
        new("Parking fines", -0.1m),
        new("Won a bet on the football final", 0.1m),
        new("Phone screen broken, again", -0.15m),
        new("A quiet month", 0),
        new("Birthday money from grandmother", 0.08m),
        new("Water damage in the kitchen", -0.4m),
        new("Paid focus group on toothpaste", 0.05m),
    ];

    public static Surprise Of(int year, int month)
    {
        // A fixed mix of the month's number: nobody can choose it, and it needs no table.
        var mixed = (uint)(year * 12 + month) * 2654435761u;
        return All[(int)((mixed ^ (mixed >> 15)) % (uint)All.Length)];
    }
}
