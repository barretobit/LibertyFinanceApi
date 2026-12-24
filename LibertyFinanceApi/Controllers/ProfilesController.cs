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
public sealed class ProfilesController(ProfileStore store, ProfileDataStore dataStore) : ControllerBase
{
    private const int MaximumProfiles = 10;

    [HttpGet]
    public async Task<IEnumerable<ProfileDto>> List() => await store.ListAsync(User.UserId());

    /// <summary>
    /// The profile and the lists named in ?collections=accounts,transactions,... (names as in
    /// /profiles/{profileId}/{collection}), in one answer: what a page needs to open.
    /// </summary>
    [HttpGet("{id:int}/data")]
    public async Task<IActionResult> Data(int id, [FromQuery] string? collections)
    {
        var names = (collections ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct()
            .ToList();
        if (!names.All(ProfileDataStore.IsCollection))
            return BadRequest(new ErrorResponse("Unknown collection."));

        var data = await dataStore.FindAsync(User.UserId(), id, names);
        return data is null ? NotFound() : Ok(data);
    }

    [HttpPost]
    public async Task<IActionResult> Create(ProfileDto profile)
    {
        if ((await store.ListAsync(User.UserId())).Count() >= MaximumProfiles)
            return Conflict(new ErrorResponse("You already have " + MaximumProfiles + " profiles, the most there can be."));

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
