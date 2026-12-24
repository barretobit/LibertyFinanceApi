namespace LibertyFinanceApi.Dtos;

/// <summary>Income of a month ('YYYY-MM'). Date is optional; when set, it falls in Month.</summary>
public sealed record IncomeDto : IProfileItem
{
    public int? Id { get; init; }
    public required string Month { get; init; }
    public DateOnly? Date { get; init; }
    public required string Source { get; init; }
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }
    public string Notes { get; init; } = "";
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
