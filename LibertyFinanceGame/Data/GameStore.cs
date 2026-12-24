using System.Text.Json;
using Dapper;
using LibertyFinanceGame.Engine;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceGame.Data;

/// <summary>A row of game.Games. State is the JSON of a GameState.</summary>
public sealed record GameRow(int Id, int UserId, string City, string Level, string Currency, string Status, DateTime StartedOn, DateTime LastDay, string State, int Revision, DateTime CreatedAt, DateTime EndedAt);

public sealed record GameSummary(int Id, string City, string Level, string Currency, string Status, DateTime StartedOn, DateTime LastDay, decimal NetWorth, decimal ReturnIndex, decimal Freedom);
public sealed record DayRow(DateTime Day, decimal NetWorth, decimal Invested, decimal Cash, decimal ReturnIndex, decimal Freedom);
public sealed record ActivityRow(long Id, DateTime Day, DateTime HappenedAt, string Kind, string? Symbol, string Text, decimal? Amount, string? Currency);

/// <summary>A game on the scoreboard. First: the values at the start of the ranked period.</summary>
public sealed record ScoreRow(
    int GameId, int UserId, string Nickname, string City, DateTime StartedOn, DateTime LastDay, int GamesStarted,
    decimal ReturnIndex, decimal Freedom, decimal NetWorth, decimal FirstReturnIndex, decimal FirstFreedom, DateTime FirstDay);

/// <summary>The tables Games, Days and Activity.</summary>
public sealed class GameStore(GameDatabase database, TimeProvider clock)
{
    /// <summary>EndedAt of a running game: SQL Server's unique constraint then allows one per user and level.</summary>
    private static readonly DateTime NotEnded = new(9999, 12, 31);
    private const string Columns = "Id, UserId, City, Level, Currency, Status, StartedOn, LastDay, State, Revision, CreatedAt, EndedAt";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static DateTime Date(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    public static string Serialize(GameState state) => JsonSerializer.Serialize(state);
    public static GameState Deserialize(string state) => JsonSerializer.Deserialize<GameState>(state) ?? throw new InvalidOperationException("The game is empty.");

    public async Task<IReadOnlyList<GameSummary>> ListAsync(int userId)
    {
        await using var connection = await database.OpenAsync();
        return (await connection.QueryAsync<GameSummary>(
            """
            SELECT g.Id, g.City, g.Level, g.Currency, g.Status, g.StartedOn, g.LastDay, d.NetWorth, d.ReturnIndex, d.Freedom
            FROM game.Games g JOIN game.Days d ON d.GameId = g.Id AND d.Day = g.LastDay
            WHERE g.UserId = @UserId ORDER BY g.Id DESC
            """, new { UserId = userId })).ToList();
    }

    public async Task<GameRow?> FindAsync(int userId, int gameId)
    {
        await using var connection = await database.OpenAsync();
        return await connection.QuerySingleOrDefaultAsync<GameRow>($"SELECT {Columns} FROM game.Games WHERE Id = @GameId AND UserId = @UserId", new { GameId = gameId, UserId = userId });
    }

    /// <summary>Running games that have not settled this day yet, or that have orders waiting.</summary>
    public async Task<IReadOnlyList<(int UserId, int GameId)>> ListToSettleAsync(DateOnly day, bool withOrders, CancellationToken cancellation)
    {
        await using var connection = await database.OpenAsync(cancellation);
        return (await connection.QueryAsync<(int, int)>(new CommandDefinition(
            """
            SELECT UserId, Id FROM game.Games
            WHERE Status = 'active' AND (LastDay < @Day OR (@WithOrders = 1 AND JSON_QUERY(State, '$.Orders') <> '[]')) ORDER BY Id
            """, new { Day = Date(day), WithOrders = withOrders }, cancellationToken: cancellation))).ToList();
    }

    public async Task<int> CountStartedSinceAsync(int userId, string level, DateTime since)
    {
        await using var connection = await database.OpenAsync();
        return await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM game.Games WHERE UserId = @UserId AND Level = @Level AND CreatedAt >= @Since",
            new { UserId = userId, Level = level, Since = since });
    }

    /// <summary>Null when the user already has a running game on this level.</summary>
    public async Task<GameRow?> CreateAsync(int userId, Game game)
    {
        const int uniqueConstraintViolation = 2627;
        await using var connection = await database.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        try
        {
            var row = await connection.QuerySingleAsync<GameRow>(
                $"""
                INSERT INTO game.Games (UserId, City, Level, Currency, Status, StartedOn, LastDay, State, Revision, CreatedAt, UpdatedAt, EndedAt)
                OUTPUT {string.Join(", ", Columns.Split(", ").Select(column => "INSERTED." + column))}
                VALUES (@UserId, @City, @Level, @Currency, 'active', @StartedOn, @LastDay, @State, 1, @Now, @Now, @NotEnded)
                """,
                new
                {
                    UserId = userId, game.State.City, game.State.Level, game.State.Currency, StartedOn = Date(game.State.FirstDay), LastDay = Date(game.State.LastDay),
                    State = Serialize(game.State), Now, NotEnded,
                }, transaction);
            await AddHistoryAsync(connection, transaction, row.Id, game);
            await transaction.CommitAsync();
            return row;
        }
        catch (SqlException exception) when (exception.Number == uniqueConstraintViolation)
        {
            return null;
        }
    }

    /// <summary>Writes the game and what happened in it. False when somebody else wrote it since it was read: then nothing is written.</summary>
    public async Task<bool> SaveAsync(GameRow row, Game game)
    {
        await using var connection = await database.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var saved = await connection.ExecuteAsync(
            """
            UPDATE game.Games SET State = @State, LastDay = @LastDay, Status = @Status, EndedAt = @EndedAt, UpdatedAt = @Now, Revision = Revision + 1
            WHERE Id = @Id AND Revision = @Revision AND Status = 'active'
            """,
            new
            {
                row.Id, row.Revision, State = Serialize(game.State), LastDay = Date(game.State.LastDay), Now,
                Status = game.State.Bankrupt ? "bankrupt" : "active", EndedAt = game.State.Bankrupt ? Now : NotEnded,
            }, transaction);
        if (saved == 0) return false;
        await AddHistoryAsync(connection, transaction, row.Id, game);
        await transaction.CommitAsync();
        return true;
    }

    private static async Task AddHistoryAsync(SqlConnection connection, SqlTransaction transaction, int gameId, Game game)
    {
        await connection.ExecuteAsync(
            "INSERT INTO game.Days (GameId, Day, NetWorth, Invested, Cash, ReturnIndex, Freedom) VALUES (@GameId, @Day, @NetWorth, @Invested, @Cash, @ReturnIndex, @Freedom)",
            game.Snapshots.Select(day => new { GameId = gameId, Day = Date(day.Day), day.NetWorth, day.Invested, day.Cash, day.ReturnIndex, day.Freedom }), transaction);
        await connection.ExecuteAsync(
            """
            INSERT INTO game.Activity (GameId, Day, HappenedAt, Kind, Symbol, Text, Amount, Currency)
            VALUES (@GameId, @Day, @HappenedAt, @Kind, @Symbol, LEFT(@Text, 300), @Amount, @Currency)
            """,
            game.Entries.Select(entry => new { GameId = gameId, Day = Date(entry.Day), entry.HappenedAt, entry.Kind, entry.Symbol, entry.Text, entry.Amount, entry.Currency }), transaction);
    }

    /// <summary>The player gives up. The game stays in the count of started games.</summary>
    public async Task<bool> EndAsync(int userId, int gameId)
    {
        await using var connection = await database.OpenAsync();
        return await connection.ExecuteAsync(
            "UPDATE game.Games SET Status = 'ended', EndedAt = @Now, UpdatedAt = @Now, Revision = Revision + 1 WHERE Id = @GameId AND UserId = @UserId AND Status = 'active'",
            new { GameId = gameId, UserId = userId, Now }) > 0;
    }

    public async Task<IReadOnlyList<DayRow>> DaysAsync(int gameId)
    {
        await using var connection = await database.OpenAsync();
        return (await connection.QueryAsync<DayRow>("SELECT Day, NetWorth, Invested, Cash, ReturnIndex, Freedom FROM game.Days WHERE GameId = @GameId ORDER BY Day", new { GameId = gameId })).ToList();
    }

    /// <summary>The newest first. Before: the last id already shown.</summary>
    public async Task<IReadOnlyList<ActivityRow>> ActivityAsync(int gameId, long? before, int count)
    {
        await using var connection = await database.OpenAsync();
        return (await connection.QueryAsync<ActivityRow>(
            """
            SELECT TOP (@Count) Id, Day, HappenedAt, Kind, Symbol, Text, Amount, Currency FROM game.Activity
            WHERE GameId = @GameId AND (@Before IS NULL OR Id < @Before) ORDER BY Id DESC
            """, new { GameId = gameId, Before = before, Count = count })).ToList();
    }

    /// <summary>
    /// All running games of a level whose player has a nickname. From: the start of the period, or null for the whole
    /// game; games younger than the period are left out.
    /// </summary>
    public async Task<IReadOnlyList<ScoreRow>> ScoresAsync(string level, DateOnly? from)
    {
        await using var connection = await database.OpenAsync();
        return (await connection.QueryAsync<ScoreRow>(
            """
            SELECT g.Id AS GameId, g.UserId, p.Nickname, g.City, g.StartedOn, g.LastDay,
                   (SELECT COUNT(*) FROM game.Games o WHERE o.UserId = g.UserId AND o.Level = g.Level) AS GamesStarted,
                   l.ReturnIndex, l.Freedom, l.NetWorth, f.ReturnIndex AS FirstReturnIndex, f.Freedom AS FirstFreedom, f.Day AS FirstDay
            FROM game.Games g
            JOIN game.Players p ON p.UserId = g.UserId
            JOIN game.Days l ON l.GameId = g.Id AND l.Day = g.LastDay
            CROSS APPLY (SELECT MIN(Day) AS Day FROM game.Days WHERE GameId = g.Id) o
            JOIN game.Days f ON f.GameId = g.Id AND f.Day = ISNULL(@From, o.Day)
            WHERE g.Level = @Level AND g.Status = 'active'
            """, new { Level = level, From = from is null ? (DateTime?)null : Date(from.Value) })).ToList();
    }

    public async Task<IReadOnlyDictionary<int, GameState>> StatesAsync(IReadOnlyCollection<int> gameIds)
    {
        if (gameIds.Count == 0) return new Dictionary<int, GameState>();
        await using var connection = await database.OpenAsync();
        return (await connection.QueryAsync<(int Id, string State)>("SELECT Id, State FROM game.Games WHERE Id IN @GameIds", new { GameIds = gameIds }))
            .ToDictionary(row => row.Id, row => Deserialize(row.State));
    }
}
