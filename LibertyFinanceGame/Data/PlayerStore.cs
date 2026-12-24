using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceGame.Data;

/// <summary>The nicknames of the scoreboard.</summary>
public sealed class PlayerStore(GameDatabase database, TimeProvider clock)
{
    public async Task<string?> NicknameAsync(int userId)
    {
        await using var connection = await database.OpenAsync();
        return await connection.ExecuteScalarAsync<string?>("SELECT Nickname FROM game.Players WHERE UserId = @UserId", new { UserId = userId });
    }

    /// <summary>False when another player has the nickname.</summary>
    public async Task<bool> SaveAsync(int userId, string nickname)
    {
        const int uniqueConstraintViolation = 2627;
        await using var connection = await database.OpenAsync();
        try
        {
            await connection.ExecuteAsync(
                """
                UPDATE game.Players SET Nickname = @Nickname, UpdatedAt = @Now WHERE UserId = @UserId;
                IF @@ROWCOUNT = 0 INSERT INTO game.Players (UserId, Nickname, CreatedAt, UpdatedAt) VALUES (@UserId, @Nickname, @Now, @Now);
                """, new { UserId = userId, Nickname = nickname, Now = clock.GetUtcNow().UtcDateTime });
            return true;
        }
        catch (SqlException exception) when (exception.Number == uniqueConstraintViolation)
        {
            return false;
        }
    }
}
