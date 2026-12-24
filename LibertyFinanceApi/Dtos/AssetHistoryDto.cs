namespace LibertyFinanceApi.Dtos;

/// <summary>
/// A dated value of an asset, applying from its date on. Kind 'value' is the full market value
/// (100%, before the mortgage); 'mortgage' is the full mortgage still owed.
/// </summary>
public sealed record AssetHistoryDto : IProfileItem
{
    public int? Id { get; init; }
    public required int AssetId { get; init; }
    public required string Kind { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
