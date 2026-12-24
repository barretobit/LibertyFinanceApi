using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using LibertyFinanceApi.Dtos;
using LibertyFinanceGame;
using LibertyFinanceGame.Controllers;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>The game through its endpoints, with a clock, closing prices and live prices set by the test.</summary>
public sealed class GameApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    /// <summary>A Friday evening after the close of the day.</summary>
    private static readonly DateTime Start = new(2027, 1, 1, 22, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MondayAfternoon = new(2027, 1, 4, 15, 0, 0, DateTimeKind.Utc);

    private readonly TestClock clock = new(Start);
    private readonly TestFeed feed = new();
    private readonly TestQuotes quotes = new();
    private WebApplicationFactory<Program> server = null!;

    public async Task InitializeAsync()
    {
        // Each test has its own days: they share the database.
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.ExecuteAsync("DELETE FROM game.Games; DELETE FROM game.Prices; DELETE FROM game.MarketDays; DELETE FROM game.Splits; DELETE FROM game.Dividends;");
        server = ServerWith([]);
        await CloseDaysAsync(new DateOnly(2026, 12, 1), DateOnly.FromDateTime(Start));
    }

    public async Task DisposeAsync() => await server.DisposeAsync();

    private WebApplicationFactory<Program> ServerWith(Dictionary<string, string> settings) => factory.WithWebHostBuilder(builder =>
    {
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IMarketFeed>(feed);
            services.AddSingleton<ILiveQuotes>(quotes);
        });
    });

    private async Task CloseDaysAsync(DateOnly from, DateOnly to, decimal apple = 200)
    {
        feed.AddDays(from, to, apple);
        if (clock.Now < feed.LoadedAt) clock.Now = feed.LoadedAt.AddMinutes(5);
        Assert.True(await server.Services.GetRequiredService<MarketData>().UpdateAsync(default));
    }

    private async Task<HttpClient> SignInAsync(WebApplicationFactory<Program>? on = null)
    {
        var client = (on ?? server).CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var answer = await client.PostAsJsonAsync("/auth/register", new RegisterRequest("Test User", "user" + suffix + "@example.com", "user" + suffix, "correct horse battery"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await answer.Content.ReadFromJsonAsync<AuthResponse>())!.Token);
        return client;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, (int)response.StatusCode + " " + body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static async Task<string> RefusedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    private static async Task<string> StartGameAsync(HttpClient client, string level = "normal", string city = "berlin") =>
        "/game/games/" + (await ReadAsync(await client.PostAsJsonAsync("/game/games", new { city, level, currency = "USD" }))).GetProperty("id").GetInt32();

    private static object Order(string side, string symbol, decimal units, Guid? requestId = null) => new { requestId = requestId ?? Guid.NewGuid(), order = new { side, symbol, units } };

    [Fact]
    public async Task EveryEndpoint_NeedsASession()
    {
        var client = server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        foreach (var path in new[] { "/game/rules", "/game/player", "/game/games", "/game/games/1", "/game/market", "/game/market/quotes?symbols=AAPL", "/game/scoreboard", "/game/style" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        var controllers = typeof(GameSetup).Assembly.GetTypes().Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract).ToList();
        Assert.Equal(6, controllers.Count);
        Assert.All(controllers, type => Assert.True(typeof(GameControllerBase).IsAssignableFrom(type)));
    }

    [Fact]
    public async Task Rules_ComeWithEveryCityAndLevel()
    {
        var rules = await ReadAsync(await (await SignInAsync()).GetAsync("/game/rules"));
        var cities = rules.GetProperty("cities").EnumerateArray().ToList();
        Assert.Equal(20, cities.Count);
        Assert.Equal(20, cities.Select(city => city.GetProperty("country").GetString()).Distinct().Count());
        Assert.Equal(5, rules.GetProperty("levels").GetArrayLength());
        Assert.All(cities, city =>
        {
            Assert.True(city.GetProperty("left").GetDecimal() > 0, city.ToString());
            Assert.True(city.GetProperty("dollarsPerUnit").GetDecimal() > 0, city.ToString());
        });
    }

    [Fact]
    public async Task AnOrder_IsFilledByTheNextLivePrice_AndSettledAtTheClose()
    {
        var client = await SignInAsync();
        var game = await StartGameAsync(client);
        await CloseDaysAsync(new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 3));
        clock.Now = MondayAfternoon;
        quotes.Quotes["AAPL"] = new Quote(204, MondayAfternoon.AddMinutes(-1));

        var preview = await ReadAsync(await client.PostAsJsonAsync(game + "/orders/preview", new { side = "Buy", symbol = "AAPL", amount = 2_040 }));
        Assert.Equal(204 * 1.0002m, preview.GetProperty("price").GetDecimal());
        Assert.InRange(preview.GetProperty("total").GetDecimal(), 2_039, 2_040);
        Assert.Equal("At the next price", preview.GetProperty("when").GetString());

        // A price sent along changes nothing.
        var view = await ReadAsync(await client.PostAsJsonAsync(game + "/orders", new
        {
            requestId = Guid.NewGuid(), price = 1, order = new { side = "Buy", symbol = "AAPL", units = 10, price = 1, placedAt = "2020-01-01T00:00:00Z" },
        }));
        Assert.Equal(1, view.GetProperty("orders").GetArrayLength());
        Assert.Equal(0, view.GetProperty("positions").GetArrayLength());
        view = await ReadAsync(await client.GetAsync(game));
        Assert.Equal(1, view.GetProperty("orders").GetArrayLength());

        clock.Now = MondayAfternoon.AddMinutes(2);
        quotes.Quotes["AAPL"] = new Quote(205, clock.Now.AddSeconds(-30));
        view = await ReadAsync(await client.GetAsync(game));
        var position = Assert.Single(view.GetProperty("positions").EnumerateArray());
        Assert.Equal(10, position.GetProperty("units").GetDecimal());
        Assert.Equal(0, position.GetProperty("sellable").GetDecimal());
        Assert.InRange(position.GetProperty("averagePrice").GetDecimal(), 205.04m, 205.2m);

        await CloseDaysAsync(new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 4), 210);
        quotes.Quotes.Clear();
        view = await ReadAsync(await client.GetAsync(game));
        Assert.Equal("2027-01-04", view.GetProperty("lastDay").GetString());
        Assert.Equal(2_100, view.GetProperty("positions")[0].GetProperty("value").GetDecimal());
        Assert.Equal(10, view.GetProperty("positions")[0].GetProperty("sellable").GetDecimal());

        var days = await ReadAsync(await client.GetAsync(game + "/days"));
        Assert.Equal(4, days.GetArrayLength());
        var activity = await ReadAsync(await client.GetAsync(game + "/activity"));
        Assert.Contains(activity.EnumerateArray(), entry => entry.GetProperty("kind").GetString() == "buy");
        Assert.EndsWith("Z", activity[0].GetProperty("happenedAt").GetString());
    }

    [Fact]
    public async Task ALivePriceThatCannotBeTrue_IsIgnored()
    {
        var client = await SignInAsync();
        var game = await StartGameAsync(client);
        await CloseDaysAsync(new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 3));
        clock.Now = MondayAfternoon;
        await ReadAsync(await client.PostAsJsonAsync(game + "/orders", Order("Buy", "AAPL", 10)));
        clock.Now = MondayAfternoon.AddMinutes(5);
        foreach (var price in new[] { 20m, 2_000m })
        {
            quotes.Quotes["AAPL"] = new Quote(price, clock.Now);
            Assert.Equal(0, (await ReadAsync(await client.GetAsync(game))).GetProperty("positions").GetArrayLength());
        }
    }

    [Fact]
    public async Task ARequestSentTwice_CountsOnce_AndParallelOnesLoseNothing()
    {
        var client = await SignInAsync();
        var game = await StartGameAsync(client);
        var requestId = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => client.PostAsJsonAsync(game + "/orders", Order("Buy", "AAPL", 1, requestId))));
        Assert.Equal(1, (await ReadAsync(await client.GetAsync(game))).GetProperty("orders").GetArrayLength());

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.PostAsJsonAsync(game + "/orders", Order("Buy", "VT", 1))));
        var accepted = answers.Count(answer => answer.IsSuccessStatusCode);
        Assert.All(answers, answer => Assert.True(answer.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest));
        Assert.True(accepted >= 1);
        Assert.Equal(1 + accepted, (await ReadAsync(await client.GetAsync(game))).GetProperty("orders").GetArrayLength());

        // Twenty thousand twice is more than there is: only one of them goes through.
        answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync(game + "/orders", Order("Buy", "VT", 200))));
        Assert.Equal(1, answers.Count(answer => answer.IsSuccessStatusCode));
    }

    [Fact]
    public async Task OtherPlayersGames_DoNotExist()
    {
        var game = await StartGameAsync(await SignInAsync());
        var stranger = await SignInAsync();
        foreach (var path in new[] { "", "/days", "/activity", "/options/AAPL" }) Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(game + path)).StatusCode);
        var requestId = Guid.NewGuid();
        foreach (var (path, body) in new (string, object)[]
                 {
                     ("/orders", Order("Buy", "AAPL", 1)), ("/orders/preview", new { side = "Buy", symbol = "AAPL", units = 1 }), ("/orders/1/cancel", new { requestId }), ("/end", new { }),
                     ("/plans", new { requestId, symbol = "VT", amount = 100, weekly = true }), ("/homes", new { requestId, type = "starter", mortgage = 0 }), ("/cars", new { requestId, model = "renault-5" }),
                     ("/watches", new { requestId, model = "seiko-5" }), ("/loan/repay", new { requestId, amount = 1 }), ("/homes/1/sell", new { requestId }),
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(game + path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync(game + "/settings", new { requestId, margin = true, reinvestDividends = true })).StatusCode);
    }

    [Fact]
    public async Task ALevel_HasOneRunningGame_AndAFewTriesAMonth()
    {
        var client = await SignInAsync();
        var first = await StartGameAsync(client);
        Assert.Contains("already", await RefusedAsync(await client.PostAsJsonAsync("/game/games", new { city = "tokyo", level = "normal", currency = "JPY" })));
        await StartGameAsync(client, "hard");
        for (var start = 0; start < 2; start++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(first + "/end", null)).StatusCode);
            clock.Now = clock.Now.AddMinutes(1);
            first = await StartGameAsync(client);
        }
        await client.PostAsync(first + "/end", null);
        Assert.Contains("3 times", await RefusedAsync(await client.PostAsJsonAsync("/game/games", new { city = "tokyo", level = "normal", currency = "JPY" })));
        // An ended game can be looked at, not played.
        await ReadAsync(await client.GetAsync(first));
        Assert.Contains("over", await RefusedAsync(await client.PostAsJsonAsync(first + "/orders", Order("Buy", "AAPL", 1))));
        Assert.Equal(4, (await ReadAsync(await client.GetAsync("/game/games"))).GetArrayLength());
    }

    [Fact]
    public async Task BrokenRules_AreRefusedWithAReason()
    {
        var client = await SignInAsync();
        foreach (var request in new[] { new { city = "atlantis", level = "normal", currency = "USD" }, new { city = "berlin", level = "god", currency = "USD" }, new { city = "berlin", level = "normal", currency = "BTC" } })
            await RefusedAsync(await client.PostAsJsonAsync("/game/games", request));
        var game = await StartGameAsync(client);
        Assert.StartsWith("Not enough money", await RefusedAsync(await client.PostAsJsonAsync(game + "/orders", Order("Buy", "AAPL", 1_000_000))));
        await RefusedAsync(await client.PostAsJsonAsync(game + "/orders", Order("Sell", "AAPL", 1)));
        await RefusedAsync(await client.PostAsJsonAsync(game + "/homes", new { requestId = Guid.NewGuid(), type = "starter", mortgage = -1_000_000 }));
        await RefusedAsync(await client.PostAsJsonAsync(game + "/loan/repay", new { requestId = Guid.NewGuid(), amount = -5 }));
        foreach (var body in new object[] { new { requestId = Guid.NewGuid() }, new { requestId = "x", order = new { side = "Steal", symbol = "AAPL" } } })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(game + "/orders", body)).StatusCode);
        var preview = await ReadAsync(await client.PostAsJsonAsync(game + "/orders/preview", new { side = "Buy", symbol = "AAPL", units = 1_000_000 }));
        Assert.StartsWith("Not enough money", preview.GetProperty("problem").GetString());
        Assert.Equal(0, (await ReadAsync(await client.GetAsync(game))).GetProperty("orders").GetArrayLength());
    }

    [Fact]
    public async Task Scoreboard_RanksEachLevelOnItsOwn_ByNickname()
    {
        var winner = await SignInAsync();
        var idler = await SignInAsync();
        var hard = await SignInAsync();
        var nameless = await SignInAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        foreach (var (client, name) in new[] { (winner, "Winner " + suffix), (idler, "Idler " + suffix), (hard, "Hard " + suffix) })
            await ReadAsync(await client.PutAsJsonAsync("/game/player", new { nickname = name }));
        Assert.Contains("Another", await RefusedAsync(await idler.PutAsJsonAsync("/game/player", new { nickname = "winner " + suffix })));
        foreach (var bad in new[] { "ab", "<b>bold</b>", " ", new string('x', 21) }) await RefusedAsync(await idler.PutAsJsonAsync("/game/player", new { nickname = bad }));

        var game = await StartGameAsync(winner);
        await StartGameAsync(idler);
        await StartGameAsync(hard, "hard");
        await StartGameAsync(nameless);
        await ReadAsync(await winner.PostAsJsonAsync(game + "/orders", Order("Buy", "AAPL", 100)));
        await CloseDaysAsync(new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 6));
        await CloseDaysAsync(new DateOnly(2027, 1, 7), new DateOnly(2027, 1, 20), 240);
        await server.Services.CreateScope().ServiceProvider.GetRequiredService<GameService>().SettleAllAsync((_, exception) => throw exception, default);

        async Task<List<JsonElement>> Board(HttpClient client, string query) =>
            (await ReadAsync(await client.GetAsync("/game/scoreboard" + query))).GetProperty("entries").EnumerateArray().ToList();
        var board = await Board(idler, "?level=normal");
        Assert.Equal(["Winner " + suffix, "Idler " + suffix], board.Select(entry => entry.GetProperty("nickname").GetString()));
        Assert.Equal([false, true], board.Select(entry => entry.GetProperty("isYou").GetBoolean()));
        // Nobody has played for 30 days.
        Assert.All(board, entry => Assert.Equal(JsonValueKind.Null, entry.GetProperty("rank").ValueKind));
        Assert.InRange(board[0].GetProperty("returnShare").GetDecimal(), 0.10m, 0.20m);
        Assert.Single(await Board(idler, "?level=hard"));
        // Keeps the session of the winner alive.
        Assert.Equal([true, false], (await Board(winner, "?level=normal")).Select(entry => entry.GetProperty("isYou").GetBoolean()));

        await CloseDaysAsync(new DateOnly(2027, 1, 21), new DateOnly(2027, 2, 10), 240);
        await server.Services.CreateScope().ServiceProvider.GetRequiredService<GameService>().SettleAllAsync((_, exception) => throw exception, default);
        board = await Board(winner, "?level=normal&by=freedom");
        Assert.Equal([1, 2], board.Select(entry => entry.GetProperty("rank").GetInt32()));
        // The last 30 days: the jump of 7 January is older, so both stand still.
        board = await Board(winner, "?level=normal&period=month");
        Assert.All(board, entry => Assert.InRange(entry.GetProperty("returnShare").GetDecimal(), -0.01m, 0.01m));

        var text = await (await idler.GetAsync("/game/scoreboard")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("userId", text);
        Assert.DoesNotContain("@example.com", text);
        await RefusedAsync(await idler.GetAsync("/game/scoreboard?period=forever"));
    }

    [Fact]
    public async Task Market_HasPricesBarsAndQuotes()
    {
        var client = await SignInAsync();
        var market = await ReadAsync(await client.GetAsync("/game/market"));
        Assert.Equal("2027-01-01", market.GetProperty("day").GetString());
        Assert.Equal(4, market.GetProperty("assets").GetArrayLength());
        Assert.True((await ReadAsync(await client.GetAsync("/game/market/AAPL/bars"))).GetArrayLength() > 20);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/game/market/NOPE/bars")).StatusCode);
        clock.Now = MondayAfternoon;
        quotes.Quotes["AAPL"] = new Quote(204, clock.Now);
        var live = Assert.Single((await ReadAsync(await client.GetAsync("/game/market/quotes?symbols=AAPL,NOPE,VT"))).EnumerateArray());
        Assert.Equal(204, live.GetProperty("price").GetDecimal());
        Assert.True(live.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task TooManyRequests_AreStopped_PerPlayer()
    {
        await using var strict = ServerWith(new() { ["RateLimiting:GameRequestsPerMinute"] = "3" });
        var greedy = await SignInAsync(strict);
        var other = await SignInAsync(strict);
        for (var request = 0; request < 3; request++) Assert.Equal(HttpStatusCode.OK, (await greedy.GetAsync("/game/player")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await greedy.GetAsync("/game/player")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/game/player")).StatusCode);
    }

    [Fact]
    public async Task DeletedUser_TakesTheirGamesAlong_AndTheAppsDataNeverMixes()
    {
        var client = await SignInAsync();
        await StartGameAsync(client);
        await using var connection = new SqlConnection(factory.ConnectionString);
        var userId = await connection.QuerySingleAsync<int>("SELECT UserId FROM game.Games");
        Assert.Equal(0, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM dbo.Profiles WHERE UserId = @userId", new { userId }));
        await connection.ExecuteAsync("DELETE FROM dbo.Sessions WHERE UserId = @userId; DELETE FROM dbo.Users WHERE Id = @userId", new { userId });
        Assert.Equal(0, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM game.Games"));
        Assert.Equal(0, await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM game.Days"));
    }
}
