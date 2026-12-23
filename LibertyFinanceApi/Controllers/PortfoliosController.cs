using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Groups of accounts. One that has accounts, closed ones too, is not deleted (409): their history would go with it.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/portfolios")]
public sealed class PortfoliosController(PortfolioStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<PortfolioDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, PortfolioDto portfolio)
    {
        var created = await store.CreateAsync(profileId, portfolio);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, PortfolioDto portfolio)
    {
        var updated = await store.UpdateAsync(profileId, id, portfolio);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id)
    {
        if (await store.HasAccountsAsync(profileId, id))
            return Conflict(new ErrorResponse("This portfolio has accounts, also counting closed ones. Move them to another portfolio first."));
        return await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
    }
}
