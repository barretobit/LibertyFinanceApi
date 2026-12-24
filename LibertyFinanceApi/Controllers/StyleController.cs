using System.Text.Json;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /style: how the signed-in user likes Max (the look, how numbers are written, the cards of the
/// dashboard), the same for all their profiles. One JSON object that Max reads and writes whole;
/// {} when none was saved. VAULTY has another one, at its own address.
/// </summary>
[ApiController]
[Authorize]
[Route("style")]
public sealed class StyleController(StyleStore styles) : ControllerBase
{
    /// <summary>As long as the column.</summary>
    private const int MaximumLength = 4_000;

    [HttpGet]
    public async Task<IActionResult> Get() => Content(await styles.FindAsync(User.UserId()) ?? "{}", "application/json");

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] JsonElement style)
    {
        var choices = style.GetRawText();
        if (style.ValueKind != JsonValueKind.Object || choices.Length > MaximumLength)
            return BadRequest(new ErrorResponse("A style must be a JSON object of at most " + MaximumLength + " characters."));

        await styles.SaveAsync(User.UserId(), choices);
        return NoContent();
    }
}
