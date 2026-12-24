using LibertyFinanceGame.Markets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LibertyFinanceGame;

/// <summary>
/// Runs in the background every few minutes: stores new closing prices, settles the games and fills waiting orders. When the
/// host puts the API to sleep nothing is lost: games catch up day by day when it wakes. "Game:Worker": false switches it off.
/// </summary>
public sealed class GameWorker(IServiceScopeFactory scopes, MarketData marketData, IConfiguration configuration, ILogger<GameWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(3);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (!configuration.GetValue("Game:Worker", true)) return;
        using var timer = new PeriodicTimer(Pause);
        do
        {
            try
            {
                await marketData.UpdateAsync(stopping);
            }
            catch (Exception exception) when (!stopping.IsCancellationRequested)
            {
                logger.LogWarning(exception, "The game's market could not be updated.");
            }
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GameService>().SettleAllAsync(
                    (gameId, exception) => logger.LogError(exception, "Game {GameId} could not be settled.", gameId), stopping);
            }
            catch (Exception exception) when (!stopping.IsCancellationRequested)
            {
                logger.LogWarning(exception, "The games could not be settled.");
            }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
