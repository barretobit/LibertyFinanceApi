using LibertyFinanceGame.Data;
using LibertyFinanceGame.Engine;
using LibertyFinanceGame.Markets;
using LibertyFinanceGame.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace LibertyFinanceGame.Controllers;

/// <summary>
/// A game on the scoreboard. ReturnShare: the result of the investments in the period. Freedom: the net worth in years of
/// the city's living costs, FreedomChange its change in the period. Rank: null for games that are still too young.
/// </summary>
public sealed record ScoreEntry(
    int? Rank, string Nickname, bool IsYou, string City, DateOnly StartedOn, int DaysPlayed, int GamesStarted, decimal ReturnShare, decimal Freedom, decimal FreedomChange,
    string? Home, string? Car, string? Watch);

public sealed record ScoreboardResponse(string Level, string Period, string By, DateOnly? From, int Players, int RankedAfterDays, IReadOnlyList<ScoreEntry> Entries);

/// <summary>
/// GET /game/scoreboard: one ranking per level, as only games of the same level compare. Shows nicknames, never
/// usernames, and how often a player started the level: who tries ten times and shows the best one is seen doing it.
/// </summary>
[Route("game/scoreboard")]
public sealed class ScoreboardController(GameStore store, MarketData marketData, IMemoryCache cache) : GameControllerBase
{
    /// <summary>A few lucky days are no strategy: younger games are listed without a rank.</summary>
    public const int RankedAfterDays = 30;
    private const int Shown = 100;
    private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(2);

    private sealed record Row(int GameId, int UserId, ScoreEntry Entry);

    [HttpGet]
    public async Task<ActionResult<ScoreboardResponse>> Get(CancellationToken cancellation, string level = "normal", string period = "start", string by = "return")
    {
        if (Levels.Find(level) is null) throw new GameRuleException("Unknown level.");
        if (by is not ("return" or "freedom")) throw new GameRuleException("Unknown ranking.");
        if ((await marketData.GetAsync(cancellation)).Latest?.Day is not { } today) return new ScoreboardResponse(level, period, by, null, 0, RankedAfterDays, []);
        DateOnly? from = period switch
        {
            "start" => null,
            "month" => today.AddDays(-30),
            "quarter" => today.AddDays(-91),
            "year" => today.AddDays(-365),
            _ => throw new GameRuleException("Unknown period."),
        };

        var rows = await cache.GetOrCreateAsync((nameof(ScoreboardController), level, period, by, today), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Freshness;
            return await RankAsync(level, from, by);
        }) ?? [];
        var entries = rows.Take(Shown).Concat(rows.Skip(Shown).Where(row => row.UserId == UserId)).Select(row => row.Entry with { IsYou = row.UserId == UserId }).ToList();
        return new ScoreboardResponse(level, period, by, from, rows.Count, RankedAfterDays, entries);
    }

    private async Task<List<Row>> RankAsync(string level, DateOnly? from, string by)
    {
        var scores = (await store.ScoresAsync(level, from)).Select(score => (Score: score, Days: (score.LastDay - score.StartedOn).Days + 1,
            Return: score.ReturnIndex / score.FirstReturnIndex - 1, Change: score.Freedom - score.FirstFreedom)).ToList();
        var ordered = scores.OrderBy(entry => entry.Days < RankedAfterDays).ThenByDescending(entry => by == "return" ? entry.Return : entry.Change)
            .ThenBy(entry => entry.Score.GameId).ToList();
        var states = await store.StatesAsync(ordered.Take(Shown).Select(entry => entry.Score.GameId).ToList());
        return ordered.Select((entry, index) =>
        {
            var state = states.GetValueOrDefault(entry.Score.GameId);
            return new Row(entry.Score.GameId, entry.Score.UserId, new ScoreEntry(
                entry.Days < RankedAfterDays ? null : index + 1, entry.Score.Nickname, false, entry.Score.City, DateOnly.FromDateTime(entry.Score.StartedOn), entry.Days, entry.Score.GamesStarted,
                Math.Round(entry.Return, 4), entry.Score.Freedom, Math.Round(entry.Change, 4),
                state?.Homes.OrderByDescending(home => home.Paid).FirstOrDefault()?.Type,
                state?.Cars.Select(car => Array.Find(Catalog.Cars, model => model.Id == car.Model)).MaxBy(model => model?.Price)?.Id,
                state?.Watches.Select(watch => Array.Find(Catalog.Watches, model => model.Id == watch.Model)).MaxBy(model => model?.Price)?.Id));
        }).ToList();
    }
}
