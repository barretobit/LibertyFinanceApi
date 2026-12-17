using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Planned expenses of a profile.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/expenses")]
public sealed class ExpensesController(ExpenseStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<ExpenseDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, ExpenseDto expense)
    {
        var created = await store.CreateAsync(profileId, expense);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, ExpenseDto expense)
    {
        var updated = await store.UpdateAsync(profileId, id, expense);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
