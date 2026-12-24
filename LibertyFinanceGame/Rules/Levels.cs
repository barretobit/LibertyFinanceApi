namespace LibertyFinanceGame.Rules;

/// <summary>
/// A difficulty. Start money and debt are counted in years of living costs of the chosen city, so the same
/// level is equally rich everywhere. Who starts with more also lives more expensively, pays a private bank's
/// fees and a yearly levy on their wealth: the head start melts when the money does not work.
/// </summary>
public sealed record Level
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Title { get; init; }
    public required string Story { get; init; }
    /// <summary>Cash on the first day, in years of living costs.</summary>
    public required decimal StartYears { get; init; }
    /// <summary>A personal loan on the first day, in years of living costs.</summary>
    public decimal DebtYears { get; init; }
    public decimal SalaryFactor { get; init; } = 1;
    /// <summary>Living costs and rent compared with the city's normal ones.</summary>
    public decimal LifestyleFactor { get; init; } = 1;
    /// <summary>Commissions, exchange fees and interest margins compared with a cheap online broker.</summary>
    public decimal BrokerFeeFactor { get; init; } = 1;
    /// <summary>Per year, on the whole net worth.</summary>
    public decimal WealthLevy { get; init; }
    /// <summary>How much the surprises of life cost (or bring).</summary>
    public decimal SurpriseFactor { get; init; } = 1;
}

public static class Levels
{
    /// <summary>From the easiest to the hardest. Every level has a ranking of its own.</summary>
    public static readonly Level[] All =
    [
        new()
        {
            Id = "easy", Name = "Easy", Title = "Old money",
            Story = "The family left you a fortune, and expensive habits. The private bank charges for every smile and the state wants its share.",
            StartYears = 8, LifestyleFactor = 1.5m, BrokerFeeFactor = 4, WealthLevy = 0.012m, SurpriseFactor = 2,
        },
        new()
        {
            Id = "relaxed", Name = "Relaxed", Title = "Head start",
            Story = "Years of saving paid off. You live well, and your bank knows it.",
            StartYears = 3, LifestyleFactor = 1.2m, BrokerFeeFactor = 2, WealthLevy = 0.005m, SurpriseFactor = 1.25m,
        },
        new()
        {
            Id = "normal", Name = "Normal", Title = "Steady job",
            Story = "An office job, a small flat and one year of living costs in the bank.",
            StartYears = 1,
        },
        new()
        {
            Id = "hard", Name = "Hard", Title = "Paycheck to paycheck",
            Story = "Two months of living costs and a smaller salary. Every fee hurts.",
            StartYears = 0.17m, SalaryFactor = 0.96m,
        },
        new()
        {
            Id = "extreme", Name = "Extreme", Title = "Deep in debt",
            Story = "Half a year of living costs owed to the bank at 9% interest, and almost nothing in your pocket.",
            StartYears = 0.08m, DebtYears = 0.5m, SalaryFactor = 0.92m, LifestyleFactor = 0.9m,
        },
    ];

    public static Level? Find(string id) => All.FirstOrDefault(level => level.Id == id);
    public static Level Get(string id) => All.First(level => level.Id == id);

    public const decimal PersonalLoanRate = 0.09m;
    public const int PersonalLoanMonths = 72;
}
