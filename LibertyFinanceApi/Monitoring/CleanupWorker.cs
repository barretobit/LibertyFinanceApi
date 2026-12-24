using LibertyFinanceApi.Data;

namespace LibertyFinanceApi.Monitoring;

/// <summary>Deletes what nobody needs any more, at the start and twice a day: old requests, old logs and expired sessions.</summary>
public sealed class CleanupWorker(IServiceScopeFactory scopes, ILogger<CleanupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(Pause);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RequestStore>().DeleteOldAsync();
                await scope.ServiceProvider.GetRequiredService<LogStore>().DeleteOldAsync();
                await scope.ServiceProvider.GetRequiredService<SessionStore>().DeleteExpiredAsync();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Old rows could not be deleted.");
            }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
