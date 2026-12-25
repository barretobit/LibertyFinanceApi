using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Rules;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// Transactions of the profile's accounts. A new one on a disabled account answers 404. An account
/// with automatic values takes buys and sells only (400); a deposit, withdrawal or valuation from
/// before it had them can still be changed. When it holds stocks and funds, ShareTrade checks the
/// trade and works out its fee.
/// </summary>
[Route("profiles/{profileId:int}/transactions")]
public sealed class TransactionsController(TransactionStore store, AccountStore accountStore) : ProfileItemsController<TransactionDto>(store)
{
    public override async Task<IActionResult> Create(int profileId, TransactionDto item)
    {
        var (checkedItem, refusal) = await CheckAsync(profileId, null, item);
        return refusal is null ? await base.Create(profileId, checkedItem) : BadRequest(new ErrorResponse(refusal));
    }

    public override async Task<IActionResult> Update(int profileId, int id, TransactionDto item)
    {
        var (checkedItem, refusal) = await CheckAsync(profileId, id, item);
        return refusal is null ? await base.Update(profileId, id, checkedItem) : BadRequest(new ErrorResponse(refusal));
    }

    /// <summary>The transaction to save, or why it is refused.</summary>
    private async Task<(TransactionDto Item, string? Refusal)> CheckAsync(int profileId, int? id, TransactionDto item)
    {
        if (await accountStore.FindMarketAccountAsync(profileId, item.AccountId) is not { } account) return (item, null);

        if (item.Type is "buy" or "sell") return account.HoldsShares ? ShareTrade.Check(item, account.Currency) : (item, null);

        return id is { } existingId && await store.IsManualEntryOfAsync(profileId, existingId, item.AccountId)
            ? (item, null)
            : (item, "The value of this account comes from the market: it takes buys and sells only.");
    }
}
