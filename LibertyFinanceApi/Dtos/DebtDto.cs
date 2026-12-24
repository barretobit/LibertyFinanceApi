namespace LibertyFinanceApi.Dtos;

/// <summary>Money owed between the user and a person. Direction 'owe' = the user owes Person; 'owed' = Person owes the user.</summary>
public sealed record DebtDto : IProfileItem
{
    public int? Id { get; init; }
    public required string Description { get; init; }
    public string Person { get; init; } = "";
    public required string Direction { get; init; }
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }
    public required DateOnly Date { get; init; }
    public string Notes { get; init; } = "";
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
