using System.Security.Claims;
using LibertyFinanceGame.Engine;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace LibertyFinanceGame.Controllers;

/// <summary>The same shape as the errors of the rest of the API.</summary>
public sealed record GameError(string Error);

/// <summary>Turns a broken rule of the game into a 400 with the reason.</summary>
public sealed class GameRuleFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not GameRuleException exception) return;
        context.Result = new BadRequestObjectResult(new GameError(exception.Message));
        context.ExceptionHandled = true;
    }
}

/// <summary>Everything under /game: only for signed-in users, and with a limit of requests per user.</summary>
[ApiController]
[Authorize]
[EnableRateLimiting(RateLimitPolicy)]
[GameRuleFilter]
public abstract class GameControllerBase : ControllerBase
{
    public const string RateLimitPolicy = "game";

    protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    protected NotFoundObjectResult NoSuchGame() => NotFound(new GameError("This game does not exist."));
}
