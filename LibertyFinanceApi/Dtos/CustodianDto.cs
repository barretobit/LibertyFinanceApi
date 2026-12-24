namespace LibertyFinanceApi.Dtos;

/// <summary>A bank, broker or other institution that holds accounts.</summary>
public sealed record CustodianDto : IProfileItem
{
    public int? Id { get; init; }
    public required string Name { get; init; }
    public string Notes { get; init; } = "";
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
