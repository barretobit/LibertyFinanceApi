using System.Net;
using System.Text;
using System.Text.Json;
using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using LibertyFinanceGame.Rules;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>A clock the test moves by hand.</summary>
public sealed class TestClock(DateTime start) : TimeProvider
{
    public DateTime Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>Market data made up by the test, instead of the internet's.</summary>
public sealed class TestFeed : IMarketFeed
{
    public DateTime LoadedAt { get; set; }
    public List<PriceRow> Prices { get; set; } = [];
    public List<DividendRow> Dividends { get; } = [];
    public List<SymbolRow> Symbols { get; } =
    [
        new("AAPL", "Apple", "stock", "USD"), new("VT", "World ETF", "etf", "USD"), new("SHEL.L", "Shell", "stock", "GBP"), new("BTC-USD", "Bitcoin", "crypto", "USD"),
        .. Broker.Currencies.Except(["USD", "AED"]).Select(currency => new SymbolRow(currency + "USD=X", currency, "fx", "USD")),
    ];

    public void AddDay(DateOnly day, decimal apple, decimal world = 100)
    {
        void Add(string symbol, decimal price) => Prices.Add(new PriceRow(day.ToDateTime(TimeOnly.MinValue), symbol, price, price * 1.01m, price * 0.99m, price));
        Add("BTC-USD", 50_000);
        if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return;
        Add("AAPL", apple);
        Add("VT", world);
        Add("SHEL.L", 25);
        foreach (var symbol in Symbols.Where(symbol => symbol.Type == "fx")) Add(symbol.Symbol, symbol.Symbol[..3] switch { "JPY" => 0.0064m, "EUR" => 1.17m, "HKD" => 0.13m, _ => 0.9m });
    }

    /// <summary>Days with prices that stand still, collected at 21:30.</summary>
    public void AddDays(DateOnly from, DateOnly to, decimal apple = 200)
    {
        for (var day = from; day <= to; day = day.AddDays(1)) AddDay(day, apple);
        LoadedAt = to.ToDateTime(new TimeOnly(21, 30), DateTimeKind.Utc);
    }

    public Task<DateTime> LoadedAtAsync(CancellationToken cancellation) => Task.FromResult(LoadedAt);
    public Task<IReadOnlyList<SymbolRow>> SymbolsAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<SymbolRow>>(Symbols);
    public Task<IReadOnlyList<PriceRow>> PricesAsync(DateOnly from, DateOnly to, CancellationToken cancellation) => Task.FromResult<IReadOnlyList<PriceRow>>(
        Prices.Where(price => DateOnly.FromDateTime(price.Day) is var day && day >= from && day <= to).ToList());
    public Task<IReadOnlyList<DividendRow>> DividendsAsync(DateOnly from, CancellationToken cancellation) => Task.FromResult<IReadOnlyList<DividendRow>>(
        Dividends.Where(dividend => DateOnly.FromDateTime(dividend.Day) >= from).ToList());
}

public sealed class TestQuotes : ILiveQuotes
{
    public Dictionary<string, Quote> Quotes { get; } = [];
    public Dictionary<string, Quote> Dollars { get; } = [];

    public Task<LivePrices> GetAsync(IReadOnlyCollection<string> symbols, IReadOnlyCollection<string> currencies, CancellationToken cancellation) => Task.FromResult(new LivePrices(
        Quotes.Where(entry => symbols.Contains(entry.Key)).ToDictionary(), Dollars.Where(entry => currencies.Contains(entry.Key)).ToDictionary()));
}

/// <summary>From the feed to the database and back.</summary>
public sealed class MarketTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Monday = new(2026, 12, 14);

    private sealed class Answers(Dictionary<string, string> bodies) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://example.test/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) => Task.FromResult(
            bodies.TryGetValue(request.RequestUri!.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    [Theory]
    [InlineData("2026-12-23T21:37:04Z", "2026-12-23")]
    [InlineData("2026-12-23T21:10:00Z", "2026-12-22")] // collected before the close of the day was sure
    [InlineData("2026-12-24T03:00:00Z", "2026-12-23")]
    public void ADayIsReady_OnceItsDataWasCollectedAfterTheLastClose(string loadedAt, string expected) => Assert.Equal(
        DateOnly.Parse(expected), MarketData.LastReadyDay(DateTimeOffset.Parse(loadedAt).UtcDateTime, new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc)));

    [Fact]
    public async Task Feed_ReadsPricesAsTraded_AndPenceAsPounds()
    {
        var feed = new RandataFeed(new Answers(new()
        {
            ["/health/data"] = """{"status":"ok","newest_date":"2026-12-23","loaded_at":"2026-12-23T21:37:04.962867+00:00","assets":262,"outdated_assets":[]}""",
            ["/finance/overview"] = """
                {"as_of":"2026-12-23","assets":[{"symbol":"SHEL.L","name":"Shell","type":"stock","currency":"GBp"},{"symbol":"^GSPC","name":"S&P 500","type":"index","currency":"USD"},
                {"symbol":"EURUSD=X","name":"Euro","type":"fx","currency":"USD"}]}
                """,
            ["/finance/history/range"] = """
                {"count":3,"data":[{"symbol":"SHEL.L","date":"2026-12-22","open":1980.0,"high":2020.0,"low":1960.0,"close":2000.0,"real_close":3000.0,"volume":1},
                {"symbol":"EURUSD=X","date":"2026-12-22","open":1.17,"high":1.18,"low":1.16,"close":1.175,"real_close":null,"volume":0},
                {"symbol":"AAPL","date":"2026-12-22","open":null,"high":null,"low":null,"close":null,"real_close":null,"volume":0}]}
                """,
            ["/finance/dividends"] = """{"count":1,"symbols":{"SHEL.L":{"date":["2026-08-13","2026-11-12"],"amount":[28.92,30.07]}}}""",
        }));

        Assert.Equal(new DateTime(2026, 12, 23, 21, 37, 4), await feed.LoadedAtAsync(default), TimeSpan.FromSeconds(1));
        var symbols = await feed.SymbolsAsync(default);
        Assert.Equal(["SHEL.L", "EURUSD=X"], symbols.Select(symbol => symbol.Symbol));
        Assert.Equal("GBP", symbols[0].Currency);
        var prices = await feed.PricesAsync(Monday, Monday, default);
        Assert.Equal(2, prices.Count);
        Assert.Equal((29.70m, 30.30m, 29.40m, 30m), (prices[0].OpenPrice, prices[0].HighPrice, prices[0].LowPrice, prices[0].ClosePrice));
        Assert.Equal(1.175m, prices[1].ClosePrice);
        Assert.Equal(0.3007m, Assert.Single(await feed.DividendsAsync(new DateOnly(2026, 10, 1), default)).Amount);
    }

    [Fact]
    public void LiveAnswer_IsReadWithItsTime_AndSkipsWhatIsMissing()
    {
        using var answer = JsonDocument.Parse("""
            {"AAPL":{"timestamp":[1798059500,1798059601],"close":[341.2,342.43]},"BAD":{"timestamp":null,"close":null},"EMPTY":{"timestamp":[1798059601],"close":[null]},"NEW":{"timestamp":[1,1798059601],"close":[5.5,null]}}
            """);
        var quotes = YahooQuotes.Parse(answer.RootElement).ToDictionary(entry => entry.Ticker, entry => entry.Quote);
        Assert.Equal(["AAPL", "NEW"], quotes.Keys.Order());
        Assert.Equal(new Quote(342.43m, DateTimeOffset.FromUnixTimeSeconds(1798059601).UtcDateTime), quotes["AAPL"]);
        Assert.Equal(5.5m, quotes["NEW"].Price);
    }

    [Fact]
    public async Task NewDays_AreStoredOnce_WithSplitsAndLateDividends()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:LibertyFinance"] = factory.ConnectionString }).Build();
        var clock = new TestClock(new DateTime(2026, 12, 18, 21, 40, 0, DateTimeKind.Utc));
        var feed = new TestFeed();
        feed.AddDays(Monday.AddDays(-30), Monday.AddDays(4));
        feed.Dividends.Add(new DividendRow("AAPL", new DateTime(2026, 12, 15), 0.25m, new DateTime(2026, 12, 15)));
        MarketData NewData() => new(feed, new MarketStore(new GameDatabase(configuration), clock), clock, NullLogger<MarketData>.Instance);
        var data = NewData();

        Assert.True(await data.UpdateAsync(default));
        Assert.False(await data.UpdateAsync(default));
        var history = await data.GetAsync();
        Assert.Equal(new DateOnly(2026, 12, 18), history.Latest!.Day);
        Assert.Single(history.Find(new DateOnly(2026, 12, 15))!.Dividends);
        Assert.Equal(200, history.Latest.Prices["AAPL"]);
        Assert.Equal(1 / 3.6725m, history.Latest.Dollars["AED"]);

        // Over the weekend the share is split 4 for 1: the feed rewrites all old prices. A dividend shows up late.
        feed.Prices = feed.Prices.Select(row => row.Symbol == "AAPL" ? row with { OpenPrice = 50, HighPrice = 50, LowPrice = 50, ClosePrice = 50 } : row).ToList();
        for (var day = 19; day <= 21; day++) feed.AddDay(new DateOnly(2026, 12, day), 52);
        feed.Dividends.Add(new DividendRow("VT", new DateTime(2026, 12, 17), 0.4m, new DateTime(2026, 12, 17)));
        feed.LoadedAt = new DateTime(2026, 12, 21, 21, 30, 0, DateTimeKind.Utc);
        clock.Now = feed.LoadedAt.AddMinutes(5);
        // Two servers at the same time: the second one finds the days there already.
        var other = NewData();
        await other.GetAsync();
        Assert.All(await Task.WhenAll(data.UpdateAsync(default), other.UpdateAsync(default)), Assert.True);

        foreach (var updated in new[] { await data.GetAsync(), await other.GetAsync() })
        {
            Assert.Equal(new DateOnly(2026, 12, 21), updated.Latest!.Day);
            Assert.Equal(4, updated.Latest.Splits["AAPL"]);
            Assert.Equal((52m, 50m), (updated.Latest.Prices["AAPL"], updated.Latest.PreviousPrices["AAPL"]));
            // The old day stays as it was traded.
            Assert.Equal(200, updated.Find(new DateOnly(2026, 12, 18))!.Prices["AAPL"]);
            Assert.Equal("VT", updated.Find(new DateOnly(2026, 12, 19))!.Dividends.Single().Symbol);
            Assert.InRange(updated.Latest.Volatilities["AAPL"], 0.05m, 0.2m);
        }
        await using var connection = new SqlConnection(factory.ConnectionString);
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteScalarAsync<int>(connection, "SELECT COUNT(*) FROM game.Splits"));
    }
}
