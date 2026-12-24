using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// Accounts of a profile. An account that ever held anything is not deleted (409): PUT its
/// disabledOn to close it, null to open it again.
/// </summary>
[Route("profiles/{profileId:int}/accounts")]
public sealed class AccountsController(AccountStore store) : ProfileItemsController<AccountDto>(store)
{
    public override async Task<IActionResult> Delete(int profileId, int id) =>
        await store.HasHistoryAsync(profileId, id)
            ? Conflict(new ErrorResponse("This account has a history, which would be lost. Close it instead."))
            : await base.Delete(profileId, id);
}
