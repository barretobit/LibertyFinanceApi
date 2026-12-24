using System.Threading.Channels;
using LibertyFinanceApi.Data;

namespace LibertyFinanceApi.Monitoring;

/// <summary>
/// The requests that wait to be written in the Requests table. They are kept in memory and written
/// together by RequestLogWorker, so no request waits for the log. When more come in than fit, the
/// newest are left out: a flood of requests cannot fill the memory.
/// </summary>
public sealed class RequestLog(IServiceScopeFactory scopes, IpLocator locator, ILogger<RequestLog> logger)
{
    private const int Capacity = 5_000;

    private readonly Channel<RequestEntry> waiting = Channel.CreateBounded<RequestEntry>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Add(RequestEntry entry) => waiting.Writer.TryWrite(entry);

    /// <summary>Looks up where the waiting requests came from and writes them. A failure is logged, never thrown.</summary>
    public async Task WriteAsync(CancellationToken cancellation = default)
    {
        var entries = TakeWaiting();
        if (entries.Count == 0) return;
        try
        {
            var locations = await locator.FindAsync(entries.Select(entry => entry.ClientAddress), cancellation);
            var located = entries.Select(entry => entry with { Location = locations.GetValueOrDefault(entry.ClientAddress) }).ToList();

            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RequestStore>().AddAsync(located);
        }
        catch (Exception exception) when (!cancellation.IsCancellationRequested)
        {
            logger.LogWarning(exception, "{Count} requests could not be written to the Requests table.", entries.Count);
        }
    }

    /// <summary>Of the requests refused for coming too often, one per client is enough to see it.</summary>
    private List<RequestEntry> TakeWaiting()
    {
        var entries = new List<RequestEntry>();
        while (entries.Count < Capacity && waiting.Reader.TryRead(out var entry)) entries.Add(entry);

        var refused = entries.Where(IsRefused).DistinctBy(entry => entry.ClientAddress);
        return entries.Where(entry => !IsRefused(entry)).Concat(refused).OrderBy(entry => entry.CreatedAt).ToList();
    }

    private static bool IsRefused(RequestEntry entry) => entry.StatusCode == StatusCodes.Status429TooManyRequests;
}
