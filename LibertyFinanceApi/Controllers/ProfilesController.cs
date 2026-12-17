using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /profiles: the signed-in user's profiles. The data inside a profile has its own controllers
/// under /profiles/{profileId}. In every request body, ids and times are ignored: ids come
/// from the URL or the database, times from the API clock.
/// </summary>
[ApiController]
[Authorize]
[Route("profiles")]
public sealed class ProfilesController(ProfileStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<ProfileDto>> List() => await store.ListAsync(User.UserId());

    [HttpPost]
    public async Task<IActionResult> Create(ProfileDto profile)
    {
        var created = await store.CreateAsync(User.UserId(), profile);
        return Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ProfileDto profile)
    {
        var updated = await store.UpdateAsync(User.UserId(), id, profile);
        return updated is null ? NotFound() : Ok(updated);
    }

    /// <summary>Deletes the profile with everything in it.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await store.DeleteAsync(User.UserId(), id) ? NoContent() : NotFound();
}
