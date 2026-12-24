using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LibertyFinanceGame.Data;

namespace LibertyFinanceGame.Markets;

/// <summary>Daily market data for the game.</summary>
public interface IMarketFeed
{
    /// <summary>When the data was last collected, in UTC.</summary>
    Task<DateTime> LoadedAtAsync(CancellationToken cancellation);
    Task<IReadOnlyList<SymbolRow>> SymbolsAsync(CancellationToken cancellation);
    /// <summary>Prices as traded, first and last day included. British shares in pounds.</summary>
    Task<IReadOnlyList<PriceRow>> PricesAsync(DateOnly from, DateOnly to, CancellationToken cancellation);
    /// <summary>PaidOn is the ex-day: the updater moves it.</summary>
    Task<IReadOnlyList<DividendRow>> DividendsAsync(DateOnly from, CancellationToken cancellation);
}

/// <summary>Reads the Randata API. Its open, high, low and close are lowered by later dividends; real_close is not, so the bars are scaled to it.</summary>
public sealed class RandataFeed(IHttpClientFactory clients) : IMarketFeed
{
    private const string Pence = "GBp";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, NumberHandling = JsonNumberHandling.AllowReadingFromString };
    private static readonly HashSet<string> GameTypes = ["stock", "etf", "crypto", "metal", "fx"];

    private sealed record Health(DateTimeOffset LoadedAt);
    private sealed record Overview(List<OverviewAsset> Assets);
    private sealed record OverviewAsset(string Symbol, string Name, string Type, string? Currency);
    private sealed record History(List<HistoryBar> Data);
    private sealed record HistoryBar(string Symbol, DateOnly Date, decimal? Open, decimal? High, decimal? Low, decimal? Close, decimal? RealClose);
    private sealed record Dividends(Dictionary<string, DividendList> Symbols);
    private sealed record DividendList(List<DateOnly> Date, List<decimal> Amount);

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellation) =>
        await clients.CreateClient(nameof(RandataFeed)).GetFromJsonAsync<T>(path, Json, cancellation) ?? throw new InvalidOperationException("Empty answer from " + path + ".");

    public async Task<DateTime> LoadedAtAsync(CancellationToken cancellation) => (await GetAsync<Health>("health/data", cancellation)).LoadedAt.UtcDateTime;

    public async Task<IReadOnlyList<SymbolRow>> SymbolsAsync(CancellationToken cancellation) =>
        (await GetAsync<Overview>("finance/overview", cancellation)).Assets.Where(asset => GameTypes.Contains(asset.Type) && asset.Symbol.Length <= 20)
        .Select(asset => new SymbolRow(asset.Symbol, asset.Name, asset.Type, asset.Currency is null or Pence ? (asset.Currency is null ? "USD" : "GBP") : asset.Currency)).ToList();

    public async Task<IReadOnlyList<PriceRow>> PricesAsync(DateOnly from, DateOnly to, CancellationToken cancellation)
    {
        var history = await GetAsync<History>($"finance/history/range?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", cancellation);
        var rows = new List<PriceRow>();
        foreach (var bar in history.Data)
        {
            if (bar.Close is not > 0) continue;
            var close = bar.RealClose is > 0 ? bar.RealClose.Value : bar.Close.Value;
            var scale = close / bar.Close.Value * PriceUnit(bar.Symbol);
            close *= PriceUnit(bar.Symbol);
            var open = bar.Open is > 0 ? bar.Open.Value * scale : close;
            var high = Math.Max(Math.Max(open, close), bar.High is > 0 ? bar.High.Value * scale : close);
            var low = Math.Min(Math.Min(open, close), bar.Low is > 0 ? bar.Low.Value * scale : close);
            rows.Add(new PriceRow(bar.Date.ToDateTime(TimeOnly.MinValue), bar.Symbol, Math.Round(open, 8), Math.Round(high, 8), Math.Round(low, 8), Math.Round(close, 8)));
        }
        return rows;
    }

    public async Task<IReadOnlyList<DividendRow>> DividendsAsync(DateOnly from, CancellationToken cancellation) =>
        (await GetAsync<Dividends>("finance/dividends", cancellation)).Symbols.SelectMany(entry => entry.Value.Date.Zip(entry.Value.Amount)
            .Where(dividend => dividend.First >= from && dividend.Second > 0)
            .Select(dividend => new DividendRow(entry.Key, dividend.First.ToDateTime(TimeOnly.MinValue), Math.Round(dividend.Second * PriceUnit(entry.Key), 8), dividend.First.ToDateTime(TimeOnly.MinValue))))
        .ToList();

    /// <summary>Shares in London are quoted in pence.</summary>
    public static decimal PriceUnit(string symbol) => symbol.EndsWith(".L", StringComparison.Ordinal) ? 0.01m : 1;
}
