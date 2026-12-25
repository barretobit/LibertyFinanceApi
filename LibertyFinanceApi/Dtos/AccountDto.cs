namespace LibertyFinanceApi.Dtos;

/// <summary>
/// An account in a portfolio. Type: Cash Account, Investment Account, Retirement Fund, Tangible Asset,
/// Real Estate or Precious Metal; MetalType is for Precious Metal only.
/// Opening*: where the app starts tracking the account. OpeningValue is what it already held on
/// OpeningDate, never counted as money put in; OpeningCostBasis is the part of it that was the
/// user's own money (null = all of it); OpeningQuantity is metal grams.
/// AutomaticValues: worth what it holds times the market price, so it takes buys and sells only. An
/// Investment Account is one of two kinds by it: false = the user updates its value, true = it holds
/// stocks and funds, each bought with its symbol, quantity, price and the total paid.
/// Always true for Precious Metal, the user's choice for Investment Account, false for the others;
/// null in a request keeps what is stored.
/// DisabledOn: null = active; a disabled account is hidden, keeps its history and takes no new transactions.
/// </summary>
public sealed record AccountDto : IProfileItem
{
    public int? Id { get; init; }
    public required int PortfolioId { get; init; }
    public int? CustodianId { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required string Currency { get; init; }
    public string? MetalType { get; init; }
    public required DateOnly OpeningDate { get; init; }
    public required decimal OpeningValue { get; init; }
    public decimal? OpeningCostBasis { get; init; }
    public decimal? OpeningQuantity { get; init; }
    public required bool TrackPerformance { get; init; }
    public required bool ValueOnly { get; init; }
    public bool? AutomaticValues { get; init; }
    public required bool IncludeInNetWorth { get; init; }
    public required bool IncludeInLiquidNetWorth { get; init; }
    public string Notes { get; init; } = "";
    public DateOnly? DisabledOn { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
