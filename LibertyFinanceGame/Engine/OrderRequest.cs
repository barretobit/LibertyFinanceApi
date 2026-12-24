using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>What the player wants to trade. Only wishes: no price paid, no time, no result.</summary>
public sealed record OrderRequest
{
    public required OrderSide Side { get; init; }
    public OrderType Type { get; init; } = OrderType.Market;
    /// <summary>For an exchange: the currency to give.</summary>
    public required string Symbol { get; init; }
    /// <summary>Units, contracts of an option, or the money to exchange.</summary>
    public decimal? Units { get; init; }
    /// <summary>Instead of units: how much money to buy for, in the asset's currency.</summary>
    public decimal? Amount { get; init; }
    public OptionContract? Option { get; init; }
    public string? ToCurrency { get; init; }
    public decimal? LimitPrice { get; init; }
    public decimal? StopPrice { get; init; }
    public decimal? TrailShare { get; init; }
    public bool TodayOnly { get; init; }
    public decimal? TakeProfit { get; init; }
    public decimal? StopLoss { get; init; }
}

/// <summary>What an order would cost at the last price. Money in the asset's currency; FundsBefore and FundsAfter in the account's.</summary>
public sealed record OrderPreview(
    decimal Units, decimal Price, decimal Value, decimal Commission, decimal Tax, decimal ExchangeCost, decimal Total, string Currency,
    decimal FundsBefore, decimal FundsAfter, bool MarketIsOpen, string When, string? Problem);
