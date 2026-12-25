namespace LibertyFinanceApi.Dtos;

/// <summary>
/// A transaction of an account: deposit, withdrawal, valuation, buy or sell. Amount is signed
/// (withdrawals and sells negative) and includes the fee. Buy and sell are metal trades, or
/// stock and ETF trades with Symbol (a Randata symbol). Quantity is grams or shares; UnitPrice
/// is per gram or share, in the account's currency. In an investment account with automatic values
/// the API works out the fee of a trade from its Amount (see ShareTrade), whatever Fee says.
/// </summary>
public sealed record TransactionDto : IProfileItem
{
    public int? Id { get; init; }
    public required int AccountId { get; init; }
    public required string Type { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public string? Symbol { get; init; }
    public decimal? Quantity { get; init; }
    public decimal? UnitPrice { get; init; }
    public decimal? Fee { get; init; }
    public string Notes { get; init; } = "";
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
