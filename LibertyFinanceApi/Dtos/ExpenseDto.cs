namespace LibertyFinanceApi.Dtos;

/// <summary>
/// A planned expense of a year. Frequency is 'monthly', 'yearly' or 'once' (paid a single time).
/// PaymentMonth (1 to 12): none for monthly, optional for yearly (none: spread over the year),
/// required for once.
/// </summary>
public sealed record ExpenseDto : IProfileItem
{
    public int? Id { get; init; }
    public required int Year { get; init; }
    public required string Description { get; init; }
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }
    public required string Frequency { get; init; }
    public int? PaymentMonth { get; init; }
    public string Notes { get; init; } = "";
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
