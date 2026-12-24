using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// Transactions of the profile's accounts. A new one on a disabled account answers 404. An account
/// with automatic values takes new buys and sells only (400).
/// </summary>
[Route("profiles/{profileId:int}/transactions")]
public sealed class TransactionsController(TransactionStore store, AccountStore accountStore) : ProfileItemsController<TransactionDto>(store)
{
    public override async Task<IActionResult> Create(int profileId, TransactionDto item) =>
        item.Type is not ("buy" or "sell") && await accountStore.HasAutomaticValuesAsync(profileId, item.AccountId)
            ? BadRequest(new ErrorResponse("The value of this account comes from the market: it takes buys and sells only."))
            : await base.Create(profileId, item);
}
