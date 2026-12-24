using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Groups of accounts. One that has accounts, closed ones too, is not deleted (409): their history would go with it.</summary>
[Route("profiles/{profileId:int}/portfolios")]
public sealed class PortfoliosController(PortfolioStore store) : ProfileItemsController<PortfolioDto>(store)
{
    public override async Task<IActionResult> Delete(int profileId, int id) =>
        await store.HasAccountsAsync(profileId, id)
            ? Conflict(new ErrorResponse("This portfolio has accounts, also counting closed ones. Move them to another portfolio first."))
            : await base.Delete(profileId, id);
}
