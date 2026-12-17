using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Monthly incomes of a profile.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/incomes")]
public sealed class IncomesController(IncomeStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<IncomeDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, IncomeDto income)
    {
        var created = await store.CreateAsync(profileId, income);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, IncomeDto income)
    {
        var updated = await store.UpdateAsync(profileId, id, income);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
