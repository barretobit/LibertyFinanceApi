using Dapper;

namespace LibertyFinanceGame.Data;

/// <summary>The settings each player picked for the game (look, numbers, layout), as one JSON object.</summary>
public sealed class StyleStore(GameDatabase database, TimeProvider clock)
{
    /// <summary>Null when the player never saved one.</summary>
    public async Task<string?> FindAsync(int userId)
    {
        await using var connection = await database.OpenAsync();
        return await connection.QuerySingleOrDefaultAsync<string?>("SELECT Choices FROM game.Styles WHERE UserId = @UserId", new { UserId = userId });
    }

    /// <summary>Replaces the player's style. The lock lets two devices save their first one at the same time.</summary>
    public async Task SaveAsync(int userId, string choices)
    {
        await using var connection = await database.OpenAsync();
        await connection.ExecuteAsync(
            """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE game.Styles WITH (UPDLOCK, SERIALIZABLE) SET Choices = @Choices, UpdatedAt = @Now WHERE UserId = @UserId;
            IF @@ROWCOUNT = 0 INSERT INTO game.Styles (UserId, Choices, CreatedAt, UpdatedAt) VALUES (@UserId, @Choices, @Now, @Now);
            COMMIT TRANSACTION;
            """, new { UserId = userId, Choices = choices, Now = clock.GetUtcNow().UtcDateTime });
    }
}
