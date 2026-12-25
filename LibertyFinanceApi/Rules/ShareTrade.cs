using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Rules;

/// <summary>
/// A buy or sell of an investment account that holds stocks and funds. The user gives the symbol, the
/// quantity, the price per share and the total paid or received (Amount, negative for a sell). What
/// the total has on top of the shares, or a sale brings less than them, is the fee.
/// Max shows the same fee while the user types (tradeFee in its js/transactions.js).
/// </summary>
public static class ShareTrade
{
    // Too large for the columns: left to the database, which refuses them.
    private const decimal LargestNumber = 1e13m;
    private const decimal LargestAmount = 1e15m;

    /// <summary>The trade with its symbol in capitals and its fee, or why it is refused.</summary>
    public static (TransactionDto Item, string? Refusal) Check(TransactionDto item, string currency)
    {
        var symbol = item.Symbol?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(symbol)) return (item, "A trade in this account needs the symbol of its stock or fund.");
        item = item with { Symbol = symbol };

        // Missing or not above 0: a rule of the database (CK_Transactions_Trade).
        if (item.Quantity is not (> 0 and < LargestNumber) || item.UnitPrice is not (> 0 and < LargestNumber) || Math.Abs(item.Amount) >= LargestAmount)
            return (item, null);

        var isBuy = item.Type == "buy";
        if (isBuy ? item.Amount <= 0 : item.Amount > 0)
            return (item, "The amount of a buy is above 0, that of a sell below.");

        var sharesValue = item.Quantity.Value * item.UnitPrice.Value;
        var fee = isBuy ? item.Amount - sharesValue : sharesValue + item.Amount;

        // Banks round the total to the smallest coin, and the price they print too: half a coin a share.
        var smallestCoin = currency == "JPY" ? 1m : 0.01m;
        if (fee < -smallestCoin * (1 + item.Quantity.Value / 2))
            return (item, isBuy ? "The total paid is less than the shares cost." : "The total received is more than the shares brought.");

        return (item with { Fee = fee < smallestCoin ? 0 : Math.Round(fee, 4) }, null);
    }
}
