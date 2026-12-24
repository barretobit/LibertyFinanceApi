using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceGame.Controllers;

public sealed record StartRequest
{
    public required string City { get; init; }
    public required string Level { get; init; }
    public required string Currency { get; init; }
}

public sealed record StartResponse(int Id);

/// <summary>Something the player wants to do.</summary>
public record GameAction
{
    /// <summary>Made by the page for each click, so that a request sent twice counts once.</summary>
    public required Guid RequestId { get; init; }
}

public sealed record OrderAction : GameAction
{
    public required OrderRequest Order { get; init; }
}

public sealed record PlanAction : GameAction
{
    public required string Symbol { get; init; }
    /// <summary>In the account's currency.</summary>
    public required decimal Amount { get; init; }
    public required bool Weekly { get; init; }
}

public sealed record HomeAction : GameAction
{
    public required string Type { get; init; }
    public required decimal Mortgage { get; init; }
}

/// <summary>A car or a watch.</summary>
public sealed record ModelAction : GameAction
{
    public required string Model { get; init; }
}

public sealed record AmountAction : GameAction
{
    public required decimal Amount { get; init; }
}

public sealed record SettingsAction : GameAction
{
    public required bool Margin { get; init; }
    public required bool ReinvestDividends { get; init; }
}

/// <summary>
/// /game/games: the player's games and everything they can do in them. The page sends wishes only; prices, times and
/// results are worked out here. Every action answers with the whole game as it is afterwards.
/// </summary>
[Route("game/games")]
public sealed class GamesController(GameService games, GameStore store) : GameControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<GameSummary>> List() => store.ListAsync(UserId);

    [HttpPost]
    public async Task<StartResponse> Start(StartRequest request) => new(await games.StartAsync(UserId, request.City, request.Level, request.Currency));

    [HttpGet("{gameId:int}")]
    public async Task<ActionResult<GameView>> Get(int gameId, CancellationToken cancellation) => await games.OpenAsync(UserId, gameId, cancellation) is { } game ? game.ToView() : NoSuchGame();

    /// <summary>Gives the game up. It counts as started, but leaves the scoreboard.</summary>
    [HttpPost("{gameId:int}/end")]
    public async Task<IActionResult> End(int gameId) => await store.EndAsync(UserId, gameId) ? NoContent() : NoSuchGame();

    /// <summary>One entry per settled day, in dollars.</summary>
    [HttpGet("{gameId:int}/days")]
    public async Task<ActionResult<IReadOnlyList<DayRow>>> Days(int gameId) =>
        await store.FindAsync(UserId, gameId) is null ? NoSuchGame() : Ok(await store.DaysAsync(gameId));

    [HttpGet("{gameId:int}/activity")]
    public async Task<ActionResult<IReadOnlyList<ActivityRow>>> Activity(int gameId, long? before, int count = 50) =>
        await store.FindAsync(UserId, gameId) is null ? NoSuchGame() : Ok(await store.ActivityAsync(gameId, before, Math.Clamp(count, 1, 200)));

    // ----- Trading -----

    [HttpPost("{gameId:int}/orders/preview")]
    public async Task<ActionResult<OrderPreview>> Preview(int gameId, OrderRequest order, CancellationToken cancellation) =>
        await games.TryOutAsync(UserId, gameId, order.Symbol, cancellation) is { } game ? game.Preview(order) : NoSuchGame();

    [HttpPost("{gameId:int}/orders")]
    public Task<ActionResult<GameView>> PlaceOrder(int gameId, OrderAction action) =>
        Change(gameId, action.RequestId, game => game.Place(action.Order), action.Order.Symbol);

    [HttpPost("{gameId:int}/orders/{orderId:int}/cancel")]
    public Task<ActionResult<GameView>> CancelOrder(int gameId, int orderId, GameAction action) => Change(gameId, action.RequestId, game => game.Cancel(orderId));

    [HttpGet("{gameId:int}/options/{symbol}")]
    public async Task<ActionResult<OptionChain>> Options(int gameId, string symbol, DateOnly? expiry, CancellationToken cancellation) =>
        await games.TryOutAsync(UserId, gameId, symbol, cancellation) is { } game ? game.OptionsOf(symbol, expiry) : NoSuchGame();

    [HttpPost("{gameId:int}/plans")]
    public Task<ActionResult<GameView>> AddPlan(int gameId, PlanAction action) => Change(gameId, action.RequestId, game => game.AddPlan(action.Symbol, action.Amount, action.Weekly));

    [HttpPost("{gameId:int}/plans/{planId:int}/stop")]
    public Task<ActionResult<GameView>> RemovePlan(int gameId, int planId, GameAction action) => Change(gameId, action.RequestId, game => game.RemovePlan(planId));

    [HttpPut("{gameId:int}/settings")]
    public Task<ActionResult<GameView>> UpdateSettings(int gameId, SettingsAction action) => Change(gameId, action.RequestId, game =>
    {
        game.SetMargin(action.Margin);
        game.SetReinvestDividends(action.ReinvestDividends);
    });

    // ----- Life -----

    [HttpPost("{gameId:int}/homes")]
    public Task<ActionResult<GameView>> BuyHome(int gameId, HomeAction action) => Change(gameId, action.RequestId, game => game.BuyHome(action.Type, action.Mortgage));

    [HttpPost("{gameId:int}/homes/{homeId:int}/sell")]
    public Task<ActionResult<GameView>> SellHome(int gameId, int homeId, GameAction action) => Change(gameId, action.RequestId, game => game.SellHome(homeId));

    [HttpPost("{gameId:int}/homes/{homeId:int}/move-in")]
    public Task<ActionResult<GameView>> MoveIn(int gameId, int homeId, GameAction action) => Change(gameId, action.RequestId, game => game.MoveInto(homeId));

    [HttpPost("{gameId:int}/homes/{homeId:int}/repay")]
    public Task<ActionResult<GameView>> RepayMortgage(int gameId, int homeId, AmountAction action) => Change(gameId, action.RequestId, game => game.RepayMortgage(homeId, action.Amount));

    [HttpPost("{gameId:int}/cars")]
    public Task<ActionResult<GameView>> BuyCar(int gameId, ModelAction action) => Change(gameId, action.RequestId, game => game.BuyCar(action.Model));

    [HttpPost("{gameId:int}/cars/{carId:int}/sell")]
    public Task<ActionResult<GameView>> SellCar(int gameId, int carId, GameAction action) => Change(gameId, action.RequestId, game => game.SellCar(carId));

    [HttpPost("{gameId:int}/watches")]
    public Task<ActionResult<GameView>> BuyWatch(int gameId, ModelAction action) => Change(gameId, action.RequestId, game => game.BuyWatch(action.Model));

    [HttpPost("{gameId:int}/watches/{watchId:int}/sell")]
    public Task<ActionResult<GameView>> SellWatch(int gameId, int watchId, GameAction action) => Change(gameId, action.RequestId, game => game.SellWatch(watchId));

    [HttpPost("{gameId:int}/loan/repay")]
    public Task<ActionResult<GameView>> RepayLoan(int gameId, AmountAction action) => Change(gameId, action.RequestId, game => game.RepayLoan(action.Amount));

    /// <summary>Once started, a change is finished even when the browser goes away: no cancellation here.</summary>
    private async Task<ActionResult<GameView>> Change(int gameId, Guid requestId, Action<Game> change, string? symbol = null) =>
        await games.ChangeAsync(UserId, gameId, requestId, change, symbol) is { } game ? game.ToView() : NoSuchGame();
}
