namespace LibertyFinanceApi.Monitoring;

/// <summary>Writes the waiting requests every few seconds, and the last ones when the API stops. "RequestLog:Worker": false switches it off.</summary>
public sealed class RequestLogWorker(RequestLog log, IConfiguration configuration) : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (!configuration.GetValue("RequestLog:Worker", true)) return;
        using var timer = new PeriodicTimer(Pause);
        try
        {
            while (await timer.WaitForNextTickAsync(stopping)) await log.WriteAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // The API stops.
        }
        await log.WriteAsync(CancellationToken.None);
    }
}
