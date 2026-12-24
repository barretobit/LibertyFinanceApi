using System.Text.Json;
using LibertyFinanceGame.Data;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceGame.Controllers;

/// <summary>/game/style: the settings the player picked for the game (look, numbers, layout). One JSON object that the page reads and writes whole; {} when none was saved.</summary>
[Route("game/style")]
public sealed class StyleController(StyleStore styles) : GameControllerBase
{
    /// <summary>As long as the column.</summary>
    private const int MaximumLength = 4_000;

    [HttpGet]
    public async Task<IActionResult> Get() => Content(await styles.FindAsync(UserId) ?? "{}", "application/json");

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] JsonElement style)
    {
        var choices = style.GetRawText();
        if (style.ValueKind != JsonValueKind.Object || choices.Length > MaximumLength)
            return BadRequest(new GameError("A style must be a JSON object of at most " + MaximumLength + " characters."));

        await styles.SaveAsync(UserId, choices);
        return NoContent();
    }
}
