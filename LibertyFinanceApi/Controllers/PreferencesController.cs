using System.Text.Json;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /preferences: the signed-in user's UI choices (accent color, corner radius, Wall Street
/// currency, metal unit), kept as one JSON object that the website reads and writes whole.
/// These are the choices of the old website: Max has its own in /style.
/// </summary>
[ApiController]
[Authorize]
[Route("preferences")]
public sealed class PreferencesController(UserStore userStore) : ControllerBase
{
    private const int MaximumLength = 10_000;

    [HttpGet]
    public async Task<IActionResult> Get() =>
        Content(await userStore.FindPreferencesAsync(User.UserId()) ?? "{}", "application/json");

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] JsonElement preferences)
    {
        var json = preferences.GetRawText();
        if (preferences.ValueKind != JsonValueKind.Object || json.Length > MaximumLength)
            return BadRequest(new ErrorResponse("Preferences must be a JSON object of at most " + MaximumLength + " characters."));

        await userStore.UpdatePreferencesAsync(User.UserId(), json);
        return NoContent();
    }
}
