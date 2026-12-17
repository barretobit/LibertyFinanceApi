using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Transactions of the profile's accounts. A new one on a disabled account, or on another profile's account, answers 404.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/transactions")]
public sealed class TransactionsController(TransactionStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<TransactionDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, TransactionDto transaction)
    {
        var created = await store.CreateAsync(profileId, transaction);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, TransactionDto transaction)
    {
        var updated = await store.UpdateAsync(profileId, id, transaction);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
