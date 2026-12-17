using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Items of Tangible Asset and Real Estate accounts. An account of another profile answers 404.</summary>
[ApiController]
[Authorize]
[RequireOwnProfile]
[Route("profiles/{profileId:int}/assets")]
public sealed class AssetsController(AssetStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<AssetDto>> List(int profileId) => await store.ListAsync(profileId);

    [HttpPost]
    public async Task<IActionResult> Create(int profileId, AssetDto asset)
    {
        var created = await store.CreateAsync(profileId, asset);
        return created is null ? NotFound() : Created(Request.Path + "/" + created.Id, created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int profileId, int id, AssetDto asset)
    {
        var updated = await store.UpdateAsync(profileId, id, asset);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int profileId, int id) =>
        await store.DeleteAsync(profileId, id) ? NoContent() : NotFound();
}
