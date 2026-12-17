using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Accounts of a profile. A portfolio or custodian of another profile answers 404.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/accounts")]
public sealed class AccountsController(AccountStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<AccountDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, AccountDto account)
    {
        var created = await store.CreateAsync(profileId, account);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, AccountDto account)
    {
        var updated = await store.UpdateAsync(profileId, id, account);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
