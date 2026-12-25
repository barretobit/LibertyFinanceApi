using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// List, create, update and delete for one list of a profile. The controllers that inherit it give
/// their address, and the rules that only they have. 404: the profile is not the user's, or the item,
/// or something it points to, is not in the profile.
/// </summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
public abstract class ProfileItemsController<T>(ProfileItemStore<T> store) : ControllerBase
    where T : class, IProfileItem
{
    [HttpGet]
    public async Task<IEnumerable<T>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public virtual async Task<IActionResult> Create(int profileId, T item)
    {
        if (await store.IsFullAsync(profileId))
            return Conflict(new ErrorResponse("This list is full: it already has " + store.MaximumRows + " items."));

        var created = await store.CreateAsync(profileId, item);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public virtual async Task<IActionResult> Update(int profileId, int id, T item)
    {
        var updated = await store.UpdateAsync(profileId, id, item);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public virtual async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
