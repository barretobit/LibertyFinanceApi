using System.Collections.Concurrent;
using System.Text.Json;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LibertyFinanceGame.Markets;

/// <summary>Prices during the day, each with the moment it was made.</summary>
public interface ILiveQuotes
{
    /// <summary>The symbols and currencies that have a price; the others are left out.</summary>
    Task<LivePrices> GetAsync(IReadOnlyCollection<string> symbols, IReadOnlyCollection<string> currencies, CancellationToken cancellation);
}

/// <summary>Quotes per symbol in the asset's currency; Dollars per currency for one unit.</summary>
public sealed record LivePrices(IReadOnlyDictionary<string, Quote> Quotes, IReadOnlyDictionary<string, Quote> Dollars)
{
    public static readonly LivePrices None = new(new Dictionary<string, Quote>(), new Dictionary<string, Quote>());
}

/// <summary>
/// Yahoo Finance's public price list, kept for a minute. It is free and comes without a promise: when it does not
/// answer, orders wait for the closing prices instead. "Game:LiveQuotes": false switches it off.
/// </summary>
public sealed class YahooQuotes(IHttpClientFactory clients, IConfiguration configuration, TimeProvider clock, ILogger<YahooQuotes> logger) : ILiveQuotes
{
    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(60), PauseAfterFailure = TimeSpan.FromMinutes(2);
    private const int SymbolsPerCall = 20;
    /// <summary>These are quoted in dollars. The others are asked for the other way round, as a yen in dollars has too few digits.</summary>
    private static readonly HashSet<string> InDollars = ["EUR", "GBP", "AUD", "NZD"];

    private readonly ConcurrentDictionary<string, (Quote Quote, DateTime ReadAt)> known = new();
    private readonly SemaphoreSlim reading = new(1, 1);
    private DateTime pausedUntil = DateTime.MinValue;

    public async Task<LivePrices> GetAsync(IReadOnlyCollection<string> symbols, IReadOnlyCollection<string> currencies, CancellationToken cancellation)
    {
        if (!configuration.GetValue("Game:LiveQuotes", true)) return LivePrices.None;
        var tickers = symbols.Concat(currencies.Where(currency => currency is not ("USD" or "AED")).Select(TickerOf)).Distinct().ToList();
        await ReadMissingAsync(tickers, cancellation);

        var quotes = new Dictionary<string, Quote>();
        foreach (var symbol in symbols.Distinct())
            if (Known(symbol) is { } quote) quotes[symbol] = quote with { Price = quote.Price * RandataFeed.PriceUnit(symbol) };
        var dollars = new Dictionary<string, Quote>();
        foreach (var currency in currencies.Distinct())
        {
            // The dirham does not move, so its rate is always a new one.
            if (currency == "AED") dollars[currency] = new Quote(MarketHistory.DollarsPerDirham, clock.GetUtcNow().UtcDateTime);
            else if (currency != "USD" && Known(TickerOf(currency)) is { } rate) dollars[currency] = InDollars.Contains(currency) ? rate : rate with { Price = 1 / rate.Price };
        }
        return new LivePrices(quotes, dollars);
    }

    private static string TickerOf(string currency) => InDollars.Contains(currency) ? currency + "USD=X" : currency + "=X";

    private Quote? Known(string ticker) => known.TryGetValue(ticker, out var entry) && clock.GetUtcNow().UtcDateTime - entry.ReadAt < Freshness * 5 ? entry.Quote : null;

    private bool IsFresh(string ticker) => known.TryGetValue(ticker, out var entry) && clock.GetUtcNow().UtcDateTime - entry.ReadAt < Freshness;

    private async Task ReadMissingAsync(List<string> tickers, CancellationToken cancellation)
    {
        if (tickers.All(IsFresh)) return;
        await reading.WaitAsync(cancellation);
        try
        {
            if (clock.GetUtcNow().UtcDateTime < pausedUntil) return;
            foreach (var part in tickers.Where(ticker => !IsFresh(ticker)).Chunk(SymbolsPerCall))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(6));
                var path = "v8/finance/spark?range=1d&interval=1d&symbols=" + Uri.EscapeDataString(string.Join(',', part));
                await using var body = await clients.CreateClient(nameof(YahooQuotes)).GetStreamAsync(path, timeout.Token);
                using var answer = await JsonDocument.ParseAsync(body, cancellationToken: timeout.Token);
                foreach (var (ticker, quote) in Parse(answer.RootElement)) known[ticker] = (quote, clock.GetUtcNow().UtcDateTime);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            logger.LogWarning("No live prices: {Message}", exception.Message);
            pausedUntil = clock.GetUtcNow().UtcDateTime + PauseAfterFailure;
        }
        finally
        {
            reading.Release();
        }
    }

    /// <summary>{ "AAPL": { "timestamp": [1798059601], "close": [342.43] }, ... }</summary>
    public static IEnumerable<(string Ticker, Quote Quote)> Parse(JsonElement answer)
    {
        if (answer.ValueKind is not JsonValueKind.Object) yield break;
        foreach (var entry in answer.EnumerateObject())
        {
            if (entry.Value.ValueKind is not JsonValueKind.Object
                || !entry.Value.TryGetProperty("timestamp", out var times) || times.ValueKind is not JsonValueKind.Array
                || !entry.Value.TryGetProperty("close", out var closes) || closes.ValueKind is not JsonValueKind.Array) continue;
            for (var index = Math.Min(times.GetArrayLength(), closes.GetArrayLength()) - 1; index >= 0; index--)
            {
                if (closes[index].ValueKind is not JsonValueKind.Number || !closes[index].TryGetDecimal(out var price) || price <= 0) continue;
                yield return (entry.Name, new Quote(price, DateTimeOffset.FromUnixTimeSeconds(times[index].GetInt64()).UtcDateTime));
                break;
            }
        }
    }
}
