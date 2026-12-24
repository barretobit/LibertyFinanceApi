namespace LibertyFinanceApi.Dtos;

/// <summary>An item of a Tangible Asset or Real Estate account. Sold when SaleDate and SaleValue are set.</summary>
public sealed record AssetDto : IProfileItem
{
    public int? Id { get; init; }
    public required int AccountId { get; init; }
    public required string Name { get; init; }
    public required string Currency { get; init; }
    public required DateOnly PurchaseDate { get; init; }
    public required decimal PurchaseValue { get; init; }
    public decimal? MortgageAtPurchase { get; init; }
    public required decimal DepreciationPercent { get; init; }
    public required decimal OwnershipPercent { get; init; }
    public DateOnly? SaleDate { get; init; }
    public decimal? SaleValue { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
