using System.Text.RegularExpressions;
using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceGame.Controllers;

public sealed record PlayerResponse(string? Nickname);
public sealed record PlayerRequest
{
    public required string Nickname { get; init; }
}

/// <summary>/game/player: the public name on the scoreboard. Players without one can play, but are not listed.</summary>
[Route("game/player")]
public sealed partial class PlayerController(PlayerStore players) : GameControllerBase
{
    [GeneratedRegex(@"^[\p{L}\p{Nd}][\p{L}\p{Nd} _.\-]{1,18}[\p{L}\p{Nd}]$")]
    private static partial Regex AllowedNickname();

    [HttpGet]
    public async Task<PlayerResponse> Get() => new(await players.NicknameAsync(UserId));

    [HttpPut]
    public async Task<PlayerResponse> Update(PlayerRequest request)
    {
        var nickname = request.Nickname.Trim();
        if (!AllowedNickname().IsMatch(nickname) || nickname.Contains("  ")) throw new GameRuleException("A nickname has 3 to 20 letters and digits, with spaces, dots or dashes in between.");
        if (!await players.SaveAsync(UserId, nickname)) throw new GameRuleException("Another player has this nickname.");
        return new PlayerResponse(nickname);
    }
}
